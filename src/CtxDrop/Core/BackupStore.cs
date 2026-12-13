using System.Text.Json;
using System.Text.Json.Serialization;

namespace CtxDrop.Core;

/// <summary>A file's identity for change detection: size + last-write time. Cheap (no hashing),
/// and enough to tell "the run's output, untouched since" from "the user edited it".</summary>
public sealed record FileFingerprint(long Size, long LastWriteUtcTicks)
{
    public static FileFingerprint? Of(string path)
    {
        var fi = new FileInfo(path);
        return fi.Exists ? new FileFingerprint(fi.Length, fi.LastWriteTimeUtc.Ticks) : null;
    }

    public bool Matches(string path) => Of(path) is { } f && f == this;
}

/// <summary>One original file in a batch journal. <see cref="BackupFile"/> is set only when the
/// action could touch its inputs (custom actions run an outside program), so a copy was taken
/// before the run; built-in actions never write to their inputs, so no copy is kept for them.</summary>
public sealed class BackupInput
{
    public required string Path { get; set; }
    public FileFingerprint? Fingerprint { get; set; }
    public string? BackupFile { get; set; }
    /// <summary>SHA-256 of what the run left at <see cref="Path"/>. Undo replaces a different file
    /// only while it still has this content. Null when the run left no file there, and in
    /// journals written before this was recorded.</summary>
    public string? ResultSha256 { get; set; }
}

/// <summary>One output a run produced. Undo removes it only while its fingerprint still matches —
/// a file the user has edited since is theirs now and is left in place.</summary>
public sealed class BackupOutput
{
    public required string Path { get; set; }
    public bool IsFolder { get; set; }
    public FileFingerprint? Fingerprint { get; set; }
    /// <summary>SHA-256 of a file output. Null for folders and in journals written before this.</summary>
    public string? Sha256 { get; set; }

    /// <summary>For a folder output, the files the run put in it — path relative to the folder,
    /// with the fingerprint each had when the run finished. Undo removes exactly these, and only
    /// while they still match; anything the user added or changed afterwards keeps the folder
    /// alive. Empty for journals written before folder contents were tracked: undo leaves
    /// those folders in place and says so, because their contents can't be told apart.</summary>
    public List<BackupFileEntry> Files { get; set; } = [];
}

/// <summary>One file inside a folder output, recorded so undo can remove the run's own files
/// without ever touching a file the user added or edited later.</summary>
public sealed class BackupFileEntry
{
    public required string RelativePath { get; set; }
    public FileFingerprint? Fingerprint { get; set; }
    public string? Sha256 { get; set; }
}

/// <summary>The journal of one run: what it read, what it made, and (where a copy exists) how to
/// put the originals back. One folder per batch under the backup root, with batch.json inside.</summary>
public sealed class BackupBatch
{
    public required string Id { get; set; }
    public required DateTime CreatedUtc { get; set; }
    public required string ActionId { get; set; }
    public required string ActionTitle { get; set; }
    /// <summary>completed | failed | undone</summary>
    public string Status { get; set; } = "completed";
    public DateTime? UndoneUtc { get; set; }
    public string? Note { get; set; }
    /// <summary>Restore kept a newer file, so this backup may be the only copy of the original.
    /// Retention leaves it until a restore succeeds or the user deletes it.</summary>
    public bool Held { get; set; }
    public List<BackupInput> Inputs { get; set; } = [];
    public List<BackupOutput> Outputs { get; set; } = [];

    [JsonIgnore] public string Dir { get; set; } = "";
}

/// <summary>
/// The user-managed backup store behind undo. It is a plain folder of batch folders the user can
/// open, inspect, restore from, and delete — never a hidden database. Default location is
/// "Backups" under the app's local data folder; <see cref="Settings.BackupDirectory"/> overrides it.
/// Retention (age, then total size, oldest first) is applied after each completed run.
/// </summary>
public static class BackupStore
{
    internal sealed class RestoreBlockedException : IOException
    {
        public RestoreBlockedException(string path, Exception cause) : base(
            Loc.F("backups.restoreBlocked", "Cannot restore the original from its backup: {0}\nCtxDrop did not remove any output files.", path), cause) { }

        /// <summary>The file at <paramref name="path"/> may hold newer work than the backup.</summary>
        public RestoreBlockedException(string path, string backup) : base(
            Loc.F("backups.restoreNewer", "CtxDrop kept the current file: {0}\nIt changed after the run, or this backup cannot show that it did not change.\nThe backup is here: {1}\nCtxDrop did not remove any output files. To restore the original, move or rename the current file. Then try again.", path, backup)) { }
    }

    public static string Root(Settings settings) =>
        !string.IsNullOrWhiteSpace(settings.BackupDirectory)
            ? Environment.ExpandEnvironmentVariables(settings.BackupDirectory)
            : Path.Combine(AppPaths.LocalDir, "Backups");

    /// <summary>Starts a batch in memory. Nothing touches disk until <see cref="Save"/>.</summary>
    public static BackupBatch Begin(Settings settings, DropAction action)
    {
        var now = DateTime.UtcNow;
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var id = $"{now:yyyyMMdd-HHmmss}-{action.Id}-{suffix}";
        return new BackupBatch
        {
            Id = id,
            CreatedUtc = now,
            ActionId = action.Id,
            ActionTitle = action.Title,
            Dir = Path.Combine(Root(settings), id),
        };
    }

    /// <summary>Records one input. With <paramref name="copy"/>, the file is copied into the batch
    /// folder first — the caller does this before the run for actions that may touch inputs.</summary>
    public static void RecordInput(BackupBatch batch, string path, bool copy)
    {
        var entry = new BackupInput { Path = path, Fingerprint = FileFingerprint.Of(path) };
        if (copy && File.Exists(path))
        {
            var files = Path.Combine(batch.Dir, "files");
            Directory.CreateDirectory(files);
            var dest = Path.Combine(files, $"{batch.Inputs.Count:D3}-{Path.GetFileName(path)}");
            File.Copy(path, dest, overwrite: false);
            entry.BackupFile = dest;
        }
        batch.Inputs.Add(entry);
    }

    /// <summary>Records what the run left at each backed-up input's path. Call when the run ends,
    /// whether it completed or failed. An unreadable file stays unrecorded, so undo keeps it.</summary>
    public static void RecordInputResults(BackupBatch batch)
    {
        foreach (var input in batch.Inputs.Where(input => input.BackupFile is not null))
        {
            try { input.ResultSha256 = File.Exists(input.Path) ? Hash(input.Path) : null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error($"Cannot record the result of {input.Path}", ex);
            }
        }
    }

    static string? TryHash(string path)
    {
        try { return File.Exists(path) ? Hash(path) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Cannot record the content of {path}", ex);
            return null;
        }
    }

    /// <summary>True only when undo can show that a file is still the one the run made. Journals
    /// without a hash rely on size and time.</summary>
    static bool Untouched(string path, FileFingerprint? fingerprint, string? sha256)
    {
        if (fingerprint is null || !fingerprint.Matches(path)) return false;
        if (sha256 is null) return true;
        try { return Hash(path) == sha256; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Cannot check {path}; undo keeps it", ex);
            return false;
        }
    }

    static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
    }

    enum RestoreInputAction { AlreadyOriginal, PublishNew, ReplaceExisting }

    /// <summary>Checks the saved copy and decides whether Restore needs to create a file
    /// or replace the unchanged result. Throws rather than let a newer file be replaced.</summary>
    static RestoreInputAction CheckRestoreInput(BackupBatch batch, BackupInput input)
    {
        try
        {
            using var saved = File.OpenRead(input.BackupFile!);
            if (!Path.Exists(input.Path)) return RestoreInputAction.PublishNew;
            var current = Hash(input.Path);
            if (current == Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(saved))) return RestoreInputAction.AlreadyOriginal;
            if (current == input.ResultSha256) return RestoreInputAction.ReplaceExisting;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new RestoreBlockedException(input.Path, ex);
        }
        Hold(batch);
        throw new RestoreBlockedException(input.Path, input.BackupFile!);
    }

    static void Hold(BackupBatch batch)
    {
        batch.Held = true;
        try { Save(batch); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Cannot mark backup {batch.Id} as kept", ex);
        }
    }

    public static void RecordOutputs(BackupBatch batch, IEnumerable<OutputTarget> targets)
    {
        RecordInputResults(batch);
        foreach (var t in targets)
        {
            var output = new BackupOutput
            {
                Path = t.FinalPath,
                IsFolder = t.IsFolder,
                Fingerprint = t.IsFolder ? null : FileFingerprint.Of(t.FinalPath),
                Sha256 = t.IsFolder ? null : TryHash(t.FinalPath),
            };
            if (t.IsFolder && Directory.Exists(t.FinalPath))
                foreach (var f in Directory.EnumerateFiles(t.FinalPath, "*", SearchOption.AllDirectories)
                             .OrderBy(x => x, StringComparer.Ordinal))
                    output.Files.Add(new BackupFileEntry
                    {
                        RelativePath = Path.GetRelativePath(t.FinalPath, f),
                        Fingerprint = FileFingerprint.Of(f),
                        Sha256 = TryHash(f),
                    });
            batch.Outputs.Add(output);
        }
    }

    /// <summary>Moves a rejected output into the batch's quarantine folder instead of deleting it:
    /// a failed verification is evidence, and the user may want to look at the file.</summary>
    public static string Quarantine(BackupBatch batch, OutputTarget target)
    {
        var dir = Path.Combine(batch.Dir, "quarantine");
        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, Path.GetFileName(target.FinalPath));
        if (target.IsFolder) Directory.Move(target.TempPath, dest);
        else File.Move(target.TempPath, dest);
        return dest;
    }

    public static void Save(BackupBatch batch)
    {
        if (batch.Note is not null) batch.Note = SensitiveParameters.Redact(batch.Note);
        Directory.CreateDirectory(batch.Dir);
        var json = JsonSerializer.Serialize(batch, SettingsStore.Options);
        File.WriteAllText(Path.Combine(batch.Dir, "batch.json"), json);
    }

    public static BackupBatch? Load(string dir)
    {
        var file = Path.Combine(dir, "batch.json");
        if (!File.Exists(file)) return null;
        try
        {
            var batch = JsonSerializer.Deserialize<BackupBatch>(File.ReadAllText(file), SettingsStore.Options);
            if (batch is not null) batch.Dir = dir;
            return batch;
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            Log.Error($"Unreadable backup journal {file}", ex);
            return null;
        }
    }

    /// <summary>All batches, newest first. Broken folders are skipped, never fatal.</summary>
    public static List<BackupBatch> List(Settings settings)
    {
        var root = Root(settings);
        if (!Directory.Exists(root)) return [];
        var batches = new List<BackupBatch>();
        foreach (var dir in Directory.GetDirectories(root))
            if (Load(dir) is { } b) batches.Add(b);
        batches.Sort((a, b) => b.CreatedUtc.CompareTo(a.CreatedUtc));
        return batches;
    }

    public static BackupBatch? Find(Settings settings, string idOrLatest)
    {
        var all = List(settings);
        if (idOrLatest.Equals("latest", StringComparison.OrdinalIgnoreCase))
            return all.FirstOrDefault(b => b.Status == "completed");
        return all.FirstOrDefault(b => b.Id.Equals(idOrLatest, StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(b => b.Id.StartsWith(idOrLatest, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Undoes one batch: an original with a backup copy is restored only if its path is empty or
    /// still holds what the run left there, and outputs the run created are removed only while they
    /// still match the fingerprint recorded when the run finished. A newer or unprovable original
    /// blocks the whole undo; a newer or unprovable output is left in place and reported.
    /// Returns one plain line per thing done or deliberately left alone.
    /// Throws if a recorded original cannot be restored, before deleting any outputs.
    /// </summary>
    public static List<string> Restore(BackupBatch batch) => Restore(batch, null);

    // The observer is used only by tests to place a new file just before publication.
    internal static List<string> Restore(BackupBatch batch, Action<string>? beforePublishingNewInput)
    {
        var lines = new List<string>();
        // Check every input before changing any of them. A failed or refused restore must
        // not delete the only remaining copy of a file renamed by the run.
        var inputsWithCopies = batch.Inputs.Where(input => input.BackupFile is not null).ToArray();
        foreach (var input in inputsWithCopies) CheckRestoreInput(batch, input);

        foreach (var input in inputsWithCopies)
        {
            // Check again: the file can change after the first pass.
            var action = CheckRestoreInput(batch, input);
            if (action == RestoreInputAction.AlreadyOriginal) { lines.Add($"already original: {input.Path}"); continue; }
            bool nameTaken = false;
            try
            {
                var dir = Path.GetDirectoryName(input.Path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                if (action == RestoreInputAction.PublishNew)
                {
                    // A file that appears at a name we saw as free is never approved for replacement.
                    nameTaken = BackupCopy.SaveToNewPath(Path.GetFullPath(input.Path), stage =>
                    {
                        File.Copy(input.BackupFile!, stage, overwrite: true); // Only the owned stage.
                        beforePublishingNewInput?.Invoke(input.Path);
                    }) == BackupCopy.Result.NameTaken;
                }
                else
                {
                    File.Copy(input.BackupFile!, input.Path, overwrite: File.Exists(input.Path));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A copy or its destination can become unavailable after the check above.
                // Do not reach output cleanup or mark the journal as undone.
                throw new RestoreBlockedException(input.Path, ex);
            }
            if (nameTaken)
            {
                Hold(batch);
                throw new RestoreBlockedException(input.Path, input.BackupFile!);
            }
            lines.Add($"restored {input.Path}");
        }
        foreach (var output in batch.Outputs)
        {
            if (output.IsFolder)
            {
                if (!Directory.Exists(output.Path)) { lines.Add($"already gone: {output.Path}"); continue; }
                if (output.Files.Count == 0)
                {
                    // Recorded before folder contents were tracked: the run's files can't be
                    // told apart from the user's, so the folder stays. Never delete blind.
                    lines.Add($"left in place (recorded before folder contents were tracked): {output.Path}");
                    continue;
                }
                int removed = 0;
                foreach (var entry in output.Files)
                {
                    var full = Path.Combine(output.Path, entry.RelativePath);
                    if (!File.Exists(full)) continue;
                    if (!Untouched(full, entry.Fingerprint, entry.Sha256)) continue; // changed or unprovable: keep
                    File.Delete(full);
                    removed++;
                }
                foreach (var sub in Directory.EnumerateDirectories(output.Path, "*", SearchOption.AllDirectories)
                             .OrderByDescending(p => p.Length))
                    if (!Directory.EnumerateFileSystemEntries(sub).Any()) Directory.Delete(sub);
                if (!Directory.EnumerateFileSystemEntries(output.Path).Any())
                {
                    Directory.Delete(output.Path);
                    lines.Add($"removed folder {output.Path}");
                }
                else
                {
                    var left = Directory.EnumerateFiles(output.Path, "*", SearchOption.AllDirectories).Count();
                    lines.Add($"removed {removed} file(s) the run made in {output.Path}; folder left in place — it holds {left} file(s) added or changed since the run");
                }
            }
            else if (!File.Exists(output.Path)) lines.Add($"already gone: {output.Path}");
            else if (output.Fingerprint is null)
                lines.Add($"left in place (cannot show it is unchanged): {output.Path}");
            else if (!Untouched(output.Path, output.Fingerprint, output.Sha256))
                lines.Add($"left in place (changed since the run): {output.Path}");
            else { File.Delete(output.Path); lines.Add($"removed {output.Path}"); }
        }
        batch.Status = "undone";
        batch.Held = false;
        batch.UndoneUtc = DateTime.UtcNow;
        Save(batch);
        return lines;
    }

    public static void Delete(BackupBatch batch)
    {
        if (Directory.Exists(batch.Dir)) Directory.Delete(batch.Dir, recursive: true);
    }

    /// <summary>Total size of one batch folder, journal and copies included.</summary>
    public static long SizeOf(BackupBatch batch) =>
        Directory.Exists(batch.Dir)
            ? new DirectoryInfo(batch.Dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length)
            : 0;

    /// <summary>Applies retention: batches older than the retention window go first, then the
    /// oldest remaining batches until the store fits the size cap. Best-effort — a locked folder
    /// is logged and left for next time, never a run failure.</summary>
    public static void Prune(Settings settings)
    {
        try
        {
            var all = List(settings);
            var cutoff = DateTime.UtcNow.AddDays(-Math.Max(1, settings.BackupRetentionDays));
            var kept = new List<BackupBatch>();
            foreach (var b in all.Where(b => !b.Held))
            {
                if (b.CreatedUtc < cutoff) Delete(b);
                else kept.Add(b);
            }
            var cap = Math.Max(16L, settings.BackupMaxSizeMb) * 1024 * 1024;
            var total = kept.Sum(SizeOf);
            foreach (var b in kept.OrderBy(b => b.CreatedUtc))
            {
                if (total <= cap) break;
                total -= SizeOf(b);
                Delete(b);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Backup retention prune failed", ex);
        }
    }
}
