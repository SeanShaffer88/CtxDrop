using System.Collections.Concurrent;

namespace CtxDrop.Core;

internal sealed class ExistingOutputException : Exception
{
    public const string Reason = "Skipped: the preferred output name already exists or is in use.";
}

public sealed class OutputTarget
{
    public required string FinalPath { get; init; }
    /// <summary>Where the work is written; renamed to FinalPath only after it succeeds.</summary>
    public required string TempPath { get; init; }
    public bool IsFolder { get; init; }
    public bool Fallback { get; init; }
    public bool Committed { get; set; }
    internal bool SkipExisting { get; init; }
    internal WindowsRestoreHandle? ReviewedParent { get; init; }
    internal FileIdentity? ReviewedStagingIdentity { get; init; }
    internal Func<CancellationToken, Task>? ReviewedPreCommit { get; set; }
}

/// <summary>
/// Picks output names. Rules: never overwrite anything (sources included), add _2, _3… on
/// collision, write to a temp name first, and fall back to Documents\CtxDrop Output when
/// the source folder is read-only.
/// </summary>
public sealed class OutputPlanner(Settings settings, bool allowFallback)
{
    public OutputPlanner(Settings settings) : this(settings, true) { }

    static readonly ConcurrentDictionary<string, byte> Reserved = new(StringComparer.OrdinalIgnoreCase);
    internal bool SkipExisting { get; init; }
    readonly Dictionary<string, bool> _writable = new(StringComparer.OrdinalIgnoreCase);

    public static string FallbackDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "CtxDrop Output");

    public const long MinFreeBytes = 64L * 1024 * 1024;

    /// <summary>The requested directory, without creating it or checking write access.</summary>
    internal string ConfiguredDir(string sourceDir) => settings.OutputLocation switch
    {
        "subfolder" => Path.Combine(sourceDir, settings.SubfolderName),
        "folder" when !string.IsNullOrWhiteSpace(settings.OutputFolder) =>
            Environment.ExpandEnvironmentVariables(settings.OutputFolder),
        _ => sourceDir,
    };

    /// <summary>A sample path using the run's naming rules. It reserves and writes nothing.</summary>
    internal string PreviewPath(string dir,PlannedName name)=>PreviewPath(dir,name,CancellationToken.None)??throw new ToolException("No bounded output example is available.");
    internal string? PreviewPath(string dir,PlannedName name,CancellationToken ct,int maximumCandidates=32, Func<string, bool>? additionallyTaken = null)
    {
        if(maximumCandidates is <1 or >64)throw new ArgumentOutOfRangeException(nameof(maximumCandidates));
        CheckOutputPath(dir);
        string stem=SafeStem(name.Stem);
        for(int i=1;i<=maximumCandidates;i++)
        {
            ct.ThrowIfCancellationRequested();string candidate=Path.Combine(dir,(i==1?stem:$"{stem}_{i}")+name.Ext);
            CheckOutputPath(candidate);
            if(!File.Exists(candidate)&&!Directory.Exists(candidate)&&!IsReserved(candidate)&&additionallyTaken?.Invoke(candidate)!=true)return candidate;
        }
        return null;
    }
    public (string Dir, bool Fallback) ResolveDir(string sourceDir)
    {
        var dir = ConfiguredDir(sourceDir);
        var refusal = MutationPathPolicy.System.Check(dir);
        // A missing local drive may use the existing fallback, but never attempt to write to it.
        // Protected, mapped, linked or ambiguous paths are refused, not redirected silently.
        if (refusal is not null && (refusal != MutationPathPolicy.MissingDrive || !allowFallback))
            throw new ToolException(refusal);
        if (refusal is null && IsWritable(dir)) return (dir, false);
        if (!allowFallback) throw new ToolException($"CtxDrop cannot write in the original output folder: {dir}");
        CheckOutputPath(FallbackDir);
        if (IsWritable(FallbackDir)) return (FallbackDir, true);
        throw new ToolException($"No writable output folder (tried {dir} and {FallbackDir}).");
    }

    /// <summary>
    /// The one no-overwrite walk: the first name for (stem, ext) in <paramref name="dir"/>
    /// that <paramref name="isTaken"/> does not claim — stem.ext itself, then stem_2.ext,
    /// stem_3.ext, and so on. The run picks its names through it (see
    /// <see cref="Reserve"/>) and a plan of a run picks through it too (see
    /// <see cref="OutputNamePlan"/>), so a planned name is the name a run would pick.
    /// </summary>
    public static string PickFreeName(string dir, string stem, string ext, Func<string, bool> isTaken)
    {
        stem = SafeStem(stem);
        for (int i = 1; i < 100_000; i++)
        {
            var candidate = Path.Combine(dir, (i == 1 ? stem : $"{stem}_{i}") + ext);
            if (!isTaken(candidate)) return candidate;
        }
        throw new ToolException("CtxDrop cannot find a free output name.");
    }

    /// <summary>True while a running (or not yet released) job holds this output path.</summary>
    public static bool IsReserved(string path) => Reserved.ContainsKey(path);

    internal static bool DestinationExists(string path) => File.Exists(path) || Directory.Exists(path);

    internal static string PreferredPath(string dir, PlannedName name)
    {
        string path = Path.Combine(dir, SafeStem(name.Stem) + name.Ext);
        CheckOutputPath(path);
        return path;
    }

    public OutputTarget Reserve(string sourceDir, string stem, string ext, bool folder = false)
    {
        if (SkipExisting && folder) throw new ToolException("Skip-existing only supports a single file output.");
        var (dir, fallback) = ResolveDir(sourceDir);
        EnsureSpace(dir);
        stem = SafeStem(stem);
        // Taken: on disk already, or held by another job — whose reservation this call
        // then takes for itself, so two jobs running side by side never share a name.
        var final = SkipExisting
            ? PreferredPath(dir, new PlannedName(stem, ext, false))
            : PickFreeName(dir, stem, ext,
            p =>
            {
                CheckOutputPath(p);
                return File.Exists(p) || Directory.Exists(p) || !Reserved.TryAdd(p, 0);
            });

        if (SkipExisting && (DestinationExists(final) || !Reserved.TryAdd(final, 0)))
            throw new ExistingOutputException();

        var tag = Guid.NewGuid().ToString("N")[..6];
        var temp = Path.Combine(dir, $"{stem}.ctxdrop-{tag}.partial{ext}");
        try
        {
            CheckOutputPath(temp);
            if (folder) Directory.CreateDirectory(temp);
            return new OutputTarget { FinalPath = final, TempPath = temp, IsFolder = folder, Fallback = fallback, SkipExisting = SkipExisting };
        }
        catch { Reserved.TryRemove(final, out _); throw; }
    }

    // Selection preview promised a specific existing destination and name. Do not invoke
    // ResolveDir here (it can create missing ancestors or pick another directory/name).
    internal OutputTarget ReserveReviewedFolder(string directory, string final, FileIdentity directoryIdentity)
    {
        CheckOutputPath(directory); CheckOutputPath(final);
        if (!Directory.Exists(directory) || !string.Equals(Path.GetDirectoryName(final), directory, StringComparison.OrdinalIgnoreCase) ||
            DestinationExists(final) || !Reserved.TryAdd(final, 0))
            throw new ToolException("The reviewed output location changed. Review again.");
        string temp = Path.Combine(directory, $".ctxdrop-{Guid.NewGuid():N}.partial");
        WindowsRestoreHandle? pinned = null;
        try
        {
            pinned = WindowsRestoreHandle.Open(directory, directory: true, forRemoval: false, requireLocalContent: true);
            if (pinned.Identity() != directoryIdentity) throw new ToolException("The reviewed output folder was replaced.");
            CheckOutputPath(temp);
            if (!CreateDirectoryLeaf(temp, IntPtr.Zero))
                throw new IOException("Cannot create the reviewed staging folder.", new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error()));
            using var staged = WindowsRestoreHandle.Open(temp, directory: true, forRemoval: false, requireLocalContent: true);
            return new OutputTarget { FinalPath = final, TempPath = temp, IsFolder = true, ReviewedParent = pinned, ReviewedStagingIdentity = staged.Identity() };
        }
        catch { pinned?.Dispose(); Reserved.TryRemove(final, out _); throw; }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    static extern bool CreateDirectoryLeaf(string path, IntPtr securityAttributes);

    public static void Commit(OutputTarget t)
    {
        CheckOutputPath(t.TempPath);
        CheckOutputPath(t.FinalPath);
        if (t.ReviewedStagingIdentity is { } reviewed)
        {
            using var stage = WindowsRestoreHandle.Open(t.TempPath, directory: true, requireLocalContent: true);
            if (stage.Identity() != reviewed || !Directory.EnumerateFileSystemEntries(t.TempPath).Any())
                throw new IOException("The reviewed staging folder changed or is empty.");
            stage.Rename(t.FinalPath); // Exact checked object, no-replace rename, pinned destination.
        }
        else if (t.IsFolder)
        {
            if (!Directory.Exists(t.TempPath) || !Directory.EnumerateFileSystemEntries(t.TempPath).Any())
                throw new ToolException("The tool wrote nothing to the output folder.");
            Directory.Move(t.TempPath, t.FinalPath);
        }
        else
        {
            var fi = new FileInfo(t.TempPath);
            if (!fi.Exists || fi.Length == 0) throw new ToolException("The output file is missing or empty.");
            // Directories can surface as access-denied on Windows. File collisions are
            // classified by the no-replace move itself, not by a racy File.Exists check.
            if (t.SkipExisting && Directory.Exists(t.FinalPath)) throw new ExistingOutputException();
            try { File.Move(t.TempPath, t.FinalPath, overwrite: false); }
            catch (IOException ex) when (t.SkipExisting && ex.HResult is unchecked((int)0x80070050) or unchecked((int)0x800700B7))
            {
                // Windows ERROR_FILE_EXISTS / ERROR_ALREADY_EXISTS: the atomic move lost a race.
                throw new ExistingOutputException();
            }
        }
        t.Committed = true;
    }

    public static void Discard(OutputTarget t)
    {
        try
        {
            MutationPathPolicy.System.Demand(t.TempPath);
            DemandReviewedStaging(t);
            if (t.IsFolder) { if (Directory.Exists(t.TempPath)) Directory.Delete(t.TempPath, recursive: true); }
            else if (File.Exists(t.TempPath)) File.Delete(t.TempPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException || t.ReviewedParent is not null && ex is ToolException)
        {
            Log.Error($"Couldn't remove partial output {t.TempPath}", ex);
        }
    }

    internal static void DemandReviewedStaging(OutputTarget target)
    {
        if (target.ReviewedStagingIdentity is not { } identity) return;
        using var current = WindowsRestoreHandle.Open(target.TempPath, directory: true, forRemoval: false, requireLocalContent: true);
        if (current.Identity() != identity) throw new IOException("The reviewed staging folder was replaced. It was left untouched.");
    }

    public static void Release(OutputTarget t)
    {
        t.ReviewedParent?.Dispose(); Reserved.TryRemove(t.FinalPath, out _);
    }

    public static string SafeStem(string stem)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(stem.Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c).ToArray()).Trim().TrimEnd('.');
        return clean.Length == 0 ? "output" : clean;
    }

    static void CheckOutputPath(string path)
    {
        if (MutationPathPolicy.System.Check(path) is { } reason) throw new ToolException(reason);
    }

    bool IsWritable(string dir)
    {
        if (_writable.TryGetValue(dir, out var ok)) return ok;
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, $".ctxdrop-probe-{Guid.NewGuid():N}");
            using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
            ok = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ok = false;
        }
        _writable[dir] = ok;
        return ok;
    }

    /// <summary>
    /// How many bytes extracting into <paramref name="dir"/> may write: the free space minus a reserve of 5% of the
    /// drive (at least 64 MB, at most 1 GB), so a bad or oversized archive can't fill the disk. Unlimited for
    /// network paths and drives that can't be measured.
    /// </summary>
    public static long ExtractBudget(string dir)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(dir));
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return long.MaxValue;
            var drive = new DriveInfo(root);
            if (!drive.IsReady) return long.MaxValue;
            long reserve = Math.Clamp(drive.TotalSize / 20, MinFreeBytes, 1L << 30);
            return Math.Max(0, drive.AvailableFreeSpace - reserve);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { return long.MaxValue; }
    }

    public static ToolException NoRoomToExtract(string dir) => new(string.Format(CultureInfo.InvariantCulture,
        "Not enough free space on {0} to extract this; stopped before the drive filled up.",
        (Path.GetPathRoot(Path.GetFullPath(dir)) ?? dir).TrimEnd('\\')));

    static void EnsureSpace(string dir)
    {
        try
        {
            var root = Path.GetPathRoot(dir);
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return;
            var drive = new DriveInfo(root);
            if (drive.IsReady && drive.AvailableFreeSpace < MinFreeBytes)
                throw new ToolException($"Not enough free space on {root.TrimEnd('\\')} (less than 64 MB left).");
        }
        catch (ArgumentException) { }
    }
}

/// <summary>
/// A planning pass over the same output folders and the same no-overwrite rule a run
/// uses, that reserves and writes nothing: each name it picks is the name a run would
/// pick for the same request, judged against what is on disk now, what running jobs
/// hold, and what this pass has already picked — so two files in one batch that ask
/// for the same name plan the plain name and then the _2 name, in request order,
/// exactly as two runs in that order would land them.
/// </summary>
public sealed class OutputNamePlan(OutputPlanner planner)
{
    readonly HashSet<string> _picked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The full path a run would give this output, planned against the
    /// planner's folder for <paramref name="sourceDir"/>.</summary>
    public string Plan(string sourceDir, PlannedName name) => Plan(sourceDir, name.Stem, name.Ext, name.Folder);

    /// <summary>The full path a run would give the output (stem, ext) beside
    /// <paramref name="sourceDir"/>, under the planner's folder rules.</summary>
    public string Plan(string sourceDir, string stem, string ext, bool folder = false)
    {
        var (dir, _) = planner.ResolveDir(sourceDir);
        var final = OutputPlanner.PickFreeName(dir, stem, ext,
            p => File.Exists(p) || Directory.Exists(p)
                || OutputPlanner.IsReserved(p) || _picked.Contains(p));
        _picked.Add(final);
        return final;
    }
}
