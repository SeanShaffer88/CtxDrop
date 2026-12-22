using System.Text.Json;
using System.Text.Json.Serialization;

namespace CtxDrop.Core;

/// <summary>The recorded end state of one file in a run. Done means the job's own
/// verify-after-write pipeline proved the result; Failed means the job ended with a
/// failure; Uncertain means the job started but no final verified result was ever
/// recorded — the app closed, or the run was canceled, before the answer landed.</summary>
public enum RunFileState { Uncertain, Done, Failed }

/// <summary>A cheap identity for an input file: its size and last-write time, taken
/// when a job starts. A later read that differs means the file changed since.</summary>
public readonly record struct InputFingerprint(long Size, DateTime WriteUtc)
{
    /// <summary>The fingerprint of the file as it stands now; a missing or unreadable
    /// file gets a sentinel that matches nothing recorded from a real file.</summary>
    public static InputFingerprint Take(string path)
    {
        try
        {
            var f = new FileInfo(path);
            return f.Exists ? new InputFingerprint(f.Length, f.LastWriteTimeUtc) : new InputFingerprint(-1, DateTime.MinValue);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new InputFingerprint(-1, DateTime.MinValue);
        }
    }

    public bool Matches(InputFingerprint other) => Size == other.Size && WriteUtc == other.WriteUtc;
}

/// <summary>Compact metadata from the committed regular-file undo receipt.</summary>
public sealed record RunOutputStamp(string Path, FileIdentity Identity, FileFingerprint Fingerprint);

/// <summary>One input file's starting fingerprint and final recorded result.</summary>
public sealed class RunFileRecord
{
    public string InputPath { get; set; } = "";
    public long InputSize { get; set; }
    public DateTime InputWriteUtc { get; set; }
    public List<string> Outputs { get; set; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<RunOutputStamp>? OutputStamps { get; set; }
    public RunFileState State { get; set; } = RunFileState.Uncertain;

    public InputFingerprint Fingerprint => new(InputSize, InputWriteUtc);
}

/// <summary>One run through the job pipeline: the action and parameters it ran
/// with, where its outputs went, and one record per input file. A run groups the
/// jobs started by one caller (one menu run, one Automation call); the menu's
/// runs carry the pending run's id, so a later resume finds its own record.</summary>
public sealed class RunRecord
{
    public string Id { get; set; } = "";
    public string ActionId { get; set; } = "";
    public string ActionTitle { get; set; } = "";
    public Dictionary<string, string> Parameters { get; set; } = [];
    /// <summary>Private inputs were deliberately omitted; this run must be started again with explicit private input.</summary>
    public bool RequiresPrivateInput { get; set; }
    public string? OutputDir { get; set; }
    // Null means the original output policy is unknown (or a resumed run used more than one).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RunOutputRoute? OutputRoute { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool MixedOutputRoute { get; set; }
    public DateTime StartedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? FinishedUtc { get; set; }
    public List<RunFileRecord> Files { get; set; } = [];
}

/// <summary>
/// The run journal: an atomic JSON file in the PendingRuns pattern, capped at the
/// newest <see cref="MaxRuns"/> runs. The job pipeline writes to it as jobs start
/// and as each job's verified result lands, so a crash mid-run leaves an accurate
/// record behind. Recording never fails a run — every write logs and moves on.
/// </summary>
public static class RunHistory
{
    public const int MaxRuns = 20;

    static readonly object Gate = new();
    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>All recorded runs, newest first. The file holds runs in the order
    /// they started, so newest is last in the file; start times can tie, the
    /// file order cannot.</summary>
    public static IReadOnlyList<RunRecord> Load(string? path = null)
    {
        path ??= AppPaths.HistoryFile;
        lock (Gate)
        {
            try { return Read(path).AsEnumerable().Reverse().ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Log.Error("Reading the run history failed", ex);
                return [];
            }
        }
    }

    /// <summary>
    /// A job starts: its run record exists from here on, and each input enters as
    /// Uncertain with the fingerprint it has right now. An input the run already
    /// recorded keeps nothing from the earlier attempt — a fresh start clears its
    /// outputs and its verdict until the new result lands.
    /// </summary>
    public static void JobStarted(string runId, DropAction action, IReadOnlyDictionary<string, string> parameters,
        string? outputDir, IReadOnlyList<InputItem> items, string? path = null) =>
        JobStarted(runId, action, parameters, outputDir, items, outputRoute: null, path);

    internal static bool JobStarted(string runId, DropAction action, IReadOnlyDictionary<string, string> parameters,
        string? outputDir, IReadOnlyList<InputItem> items, RunOutputRoute? outputRoute, string? path = null)
    {
        path ??= AppPaths.HistoryFile;
        lock (Gate)
        {
            try
            {
                var runs = Read(path);
                var run = runs.FirstOrDefault(r => r.Id == runId);
                if (run is null)
                {
                    run = new RunRecord
                    {
                        Id = runId,
                        ActionId = action.Id,
                        ActionTitle = action.Title,
                        Parameters = SensitiveParameters.ForPersistence(action, parameters),
                        RequiresPrivateInput = SensitiveParameters.HasSensitiveParameters(action),
                        OutputDir = outputDir,
                        OutputRoute = outputRoute,
                        StartedUtc = DateTime.UtcNow,
                    };
                    runs.Add(run);
                }
                else if (run.OutputRoute != outputRoute)
                {
                    run.OutputRoute = null;
                    run.MixedOutputRoute = true;
                }
                foreach (var item in items)
                {
                    var fp = InputFingerprint.Take(item.Path);
                    var entry = run.Files.FirstOrDefault(
                        f => PathIdentity.Comparer.Equals(f.InputPath, item.Path));
                    if (entry is null)
                    {
                        entry = new RunFileRecord { InputPath = item.Path };
                        run.Files.Add(entry);
                    }
                    entry.InputSize = fp.Size;
                    entry.InputWriteUtc = fp.WriteUtc;
                    entry.State = RunFileState.Uncertain;
                    entry.Outputs = [];
                    entry.OutputStamps = null;
                }
                Write(runs, path);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Log.Error("Recording a started job failed", ex);
                return false;
            }
        }
    }

    /// <summary>
    /// A job ends: its inputs take the state its verified result proves. Done and
    /// Skipped are final answers and settle as Done, with the outputs the job
    /// produced; Failed without known publication settles as Failed; a partial publication or cancel
    /// leaves the entries Uncertain — started, with no verified result recorded.
    /// </summary>
    public static void JobFinished(string runId, IReadOnlyList<InputItem> items, JobResult result, string? path = null) =>
        JobFinished(runId, items, result, null, false, path);

    internal static void JobFinished(string runId, IReadOnlyList<InputItem> items, JobResult result,
        IReadOnlyList<BackupOutput>? evidence, bool uncertainEffects, string? path = null)
    {
        path ??= AppPaths.HistoryFile;
        lock (Gate)
        {
            try
            {
                var runs = Read(path);
                var run = runs.FirstOrDefault(r => r.Id == runId);
                if (run is null) return;
                var state = result.Status switch
                {
                    JobStatus.Done or JobStatus.Skipped => RunFileState.Done,
                    JobStatus.Failed when !uncertainEffects => RunFileState.Failed,
                    _ => (RunFileState?)null,
                };
                if (state is { } settled)
                {
                    foreach (var item in items)
                    {
                        var entry = run.Files.FirstOrDefault(
                            f => PathIdentity.Comparer.Equals(f.InputPath, item.Path));
                        if (entry is null) continue;
                        entry.State = settled;
                        entry.Outputs = settled == RunFileState.Done ? [.. result.Outputs] : [];
                        // Capture only bounded regular-file evidence already measured by the commit's undo receipt.
                        entry.OutputStamps = settled == RunFileState.Done && evidence is { Count: > 0 and <= 32 }
                            ? evidence.Where(e => !e.IsFolder && e.Identity is not null && e.Fingerprint?.ChangeTime is not null)
                                .Select(e => new RunOutputStamp(e.Path, e.Identity!, e.Fingerprint!)).ToList()
                            : null;
                    }
                }
                run.FinishedUtc = DateTime.UtcNow;
                Write(runs, path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Log.Error("Recording a finished job failed", ex);
            }
        }
    }

    static List<RunRecord> Read(string path)
    {
        if (!File.Exists(path)) return [];
        var runs = JsonSerializer.Deserialize<List<RunRecord>>(File.ReadAllText(path), Json) ?? [];
        return runs.Where(r => r is not null && !string.IsNullOrWhiteSpace(r.Id)
            && !string.IsNullOrWhiteSpace(r.ActionId) && r.Parameters is not null && r.Files is { Count: > 0 }
            && r.Files.All(f => f is not null && !string.IsNullOrWhiteSpace(f.InputPath)
                && f.Outputs is not null && Enum.IsDefined(f.State))).ToList();
    }

    static void Write(List<RunRecord> runs, string path)
    {
        foreach (var run in runs) run.Parameters = SensitiveParameters.ForPersistence(run.ActionId, run.Parameters);
        // The cap prunes the oldest runs first (the list is in start order);
        // the journal stays a short history.
        if (runs.Count > MaxRuns) runs = runs.TakeLast(MaxRuns).ToList();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        bool owned = false;
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                owned = true;
                JsonSerializer.Serialize(stream, runs, Json);
            }
            File.Move(tmp, path, overwrite: true);
            owned = false;
        }
        finally
        {
            // A locked destination must not leave an obsolete second journal.
            if (owned)
            {
                try { File.Delete(tmp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { Log.Error("Removing an abandoned run-history stage failed", ex); }
            }
        }
    }
}

/// <summary>What a resume should do with each file of an interrupted run, decided
/// from the run's journal record. Pure logic: the caller supplies the fingerprint
/// probe, so tests decide what "changed" means without touching a disk.</summary>
public sealed record ResumePlan(
    IReadOnlyList<string> ToRun, IReadOnlyList<string> Skipped,
    IReadOnlyList<string> Changed, IReadOnlyList<string> Uncertain);

public static class ResumePlanner
{
    static bool OutputsStillMatch(RunFileRecord entry, ref int budget)
    {
        if (entry.Outputs.Count == 0) return true;
        if (entry.OutputStamps is not { Count: > 0 and <= 32 } stamps
            || stamps.Count != entry.Outputs.Count || stamps.Count > budget) return false;
        budget -= stamps.Count;
        var expected = new HashSet<string>(entry.Outputs, PathIdentity.Comparer);
        if (expected.Count != entry.Outputs.Count) return false;
        foreach (var stamp in stamps)
        {
            if (stamp is null || stamp.Identity is null || stamp.Fingerprint?.ChangeTime is null
                || string.IsNullOrWhiteSpace(stamp.Path) || !expected.Remove(stamp.Path) || !Path.IsPathFullyQualified(stamp.Path)) return false;
            try
            {
                using var file = WindowsRestoreHandle.Open(Path.GetFullPath(stamp.Path), forRemoval: false, requireLocalContent: true);
                if (file.Identity() != stamp.Identity || file.Fingerprint() != stamp.Fingerprint) return false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { return false; }
        }
        return expected.Count == 0;
    }

    public static ResumePlan Plan(IEnumerable<string> paths, RunRecord? record) =>
        Plan(paths, record, InputFingerprint.Take);

    /// <summary>
    /// Done with the same fingerprint is skipped — never re-run. Done with a
    /// changed fingerprint runs again only if its recorded outputs still match. Legacy, changed, missing, inaccessible or folder outputs require review. Failed runs
    /// again. Uncertain is held back for the user to decide, changed or not:
    /// the job never finished, so a plain resume never re-runs it — the change
    /// is still flagged, so the prompt names both facts. A file with no journal
    /// entry is uncertain: a missing or damaged record cannot prove it never ran.
    /// </summary>
    public static ResumePlan Plan(IEnumerable<string> paths, RunRecord? record, Func<string, InputFingerprint> probe)
    {
        var toRun = new List<string>();
        var skipped = new List<string>();
        var changed = new List<string>();
        var uncertain = new List<string>();
        int remainingOutputChecks = 512;
        foreach (var path in paths)
        {
            var entry = record?.Files.FirstOrDefault(
                f => PathIdentity.Comparer.Equals(f.InputPath, path));
            if (entry is null) { uncertain.Add(path); continue; }
            bool differs = !probe(path).Matches(entry.Fingerprint);
            if (differs) changed.Add(path);
            switch (entry.State)
            {
                case RunFileState.Done when !OutputsStillMatch(entry, ref remainingOutputChecks):
                    uncertain.Add(path);
                    break;
                case RunFileState.Done when !differs:
                    skipped.Add(path);
                    break;
                case RunFileState.Uncertain:
                    uncertain.Add(path);
                    break;
                default:
                    toRun.Add(path);
                    break;
            }
        }
        return new ResumePlan(toRun, skipped, changed, uncertain);
    }

    /// <summary>
    /// The files of a saved run that stay pending after a resume decision:
    /// everything except the files the user chose to run and the files the
    /// plan skips as done. Uncertain files the user did not choose, and files
    /// the plan never saw (the action no longer takes them), stay on the list,
    /// in the saved run's own order. A null plan (a run saved before the
    /// journal existed) skips nothing.
    /// </summary>
    public static IReadOnlyList<string> Remainder(
        IEnumerable<string> pendingFiles, ResumePlan? plan, IEnumerable<string> chosen)
    {
        var leaving = chosen.ToHashSet(PathIdentity.Comparer);
        if (plan is not null) leaving.UnionWith(plan.Skipped);
        return pendingFiles.Where(p => !leaving.Contains(p)).ToList();
    }
}
