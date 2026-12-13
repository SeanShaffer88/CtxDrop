using System.Text.Json;
using System.Text.Json.Serialization;

namespace CtxDrop.Core;

/// <summary>Basic file stamp for change detection: size and last-write time. It does not prove identity.</summary>
public sealed record FileFingerprint(long Size, long LastWriteUtcTicks, long? ChangeTime = null)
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
    public FileIdentity? ResultIdentity { get; set; }
    public FileFingerprint? ResultFingerprint { get; set; }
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
    public FileIdentity? Identity { get; set; }
    public List<BackupDirectoryEntry> Directories { get; set; } = [];
}

/// <summary>One file inside a folder output, recorded so undo can remove the run's own files
/// without ever touching a file the user added or edited later.</summary>
public sealed class BackupFileEntry
{
    public required string RelativePath { get; set; }
    public FileFingerprint? Fingerprint { get; set; }
    public string? Sha256 { get; set; }
    public FileIdentity? Identity { get; set; }
}

public sealed record BackupDirectoryEntry(string RelativePath, FileIdentity Identity);

/// <summary>A checked file moved aside until its backed-up original is in place.</summary>
public sealed record BackupRestoreHold(string InputPath, string HeldPath);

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
    public List<BackupRestoreHold> RestoreHolds { get; set; } = [];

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

        public RestoreBlockedException(string path, string backup, string heldPath, Exception cause) : base(
            Loc.F("backups.restoreHold", "Cannot restore the original: {0}\nThe backup is here: {1}\nCtxDrop kept the file it moved aside here: {2}\nCtxDrop did not remove any output files.", path, backup, heldPath), cause) { }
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
            var evidence = CaptureFile(input.Path);
            input.ResultSha256 = evidence.Sha256;
            input.ResultIdentity = evidence.Identity;
            input.ResultFingerprint = evidence.Fingerprint;
        }
    }

    static (string? Sha256, FileIdentity? Identity, FileFingerprint? Fingerprint) CaptureFile(string path)
    {
        if (!File.Exists(path)) return default;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var opened = WindowsRestoreHandle.Open(Path.GetFullPath(path), forRemoval: false);
                return (opened.ContentSha256(), opened.Identity(), opened.Fingerprint());
            }
            return (Hash(path), null, FileFingerprint.Of(path));
        }
        catch (Exception ex) when (IsRestoreFileError(ex))
        {
            Log.Error($"Cannot record the content of {path}", ex);
            return default;
        }
    }

    static FileIdentity? CaptureDirectory(string path)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var opened = WindowsRestoreHandle.Open(Path.GetFullPath(path), directory: true, forRemoval: false);
            return opened.Identity();
        }
        catch (Exception ex) when (IsRestoreFileError(ex))
        {
            Log.Error($"Cannot record the folder {path}", ex);
            return null;
        }
    }

    static bool IsRestoreFileError(Exception ex)
        => ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
            or System.Security.SecurityException;

    static bool TryRemoveOutput(string path, FileFingerprint? fingerprint, string? sha256, FileIdentity? identity)
    {
        // A size and time alone do not establish that a legacy output is safe to remove.
        if (!OperatingSystem.IsWindows() || fingerprint is null || sha256 is null || identity is null)
            return false;
        try
        {
            using var opened = WindowsRestoreHandle.Open(Path.GetFullPath(path));
            if (opened.Identity() != identity || opened.Fingerprint() != fingerprint ||
                opened.ContentSha256() != sha256) return false;
            opened.Remove();
            return true;
        }
        catch (Exception ex) when (IsRestoreFileError(ex))
        {
            Log.Error($"Cannot remove the checked output {path}; Restore keeps it", ex);
            return false;
        }
    }

    static bool TryRemoveDirectory(string path, FileIdentity identity)
    {
        try
        {
            using var opened = WindowsRestoreHandle.Open(Path.GetFullPath(path), directory: true);
            if (opened.Identity() != identity) return false;
            opened.Remove(); // Windows checks emptiness on this handle.
            return true;
        }
        catch (Exception ex) when (IsRestoreFileError(ex))
        {
            return false; // A changed, busy or non-empty folder stays in place.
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
        bool backupOpened = false;
        try
        {
            using var saved = File.OpenRead(input.BackupFile!);
            backupOpened = true;
            if (!Path.Exists(input.Path)) return RestoreInputAction.PublishNew;
            var current = Hash(input.Path);
            if (current == Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(saved))) return RestoreInputAction.AlreadyOriginal;
            if (current == input.ResultSha256) return RestoreInputAction.ReplaceExisting;
        }
        catch (Exception ex) when (IsRestoreFileError(ex))
        {
            // A missing or unreadable backup must leave the original, outputs, and journal alone.
            if (backupOpened) Hold(batch);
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
            var evidence = t.IsFolder ? default : CaptureFile(t.FinalPath);
            var output = new BackupOutput
            {
                Path = t.FinalPath,
                IsFolder = t.IsFolder,
                Fingerprint = evidence.Fingerprint,
                Sha256 = evidence.Sha256,
                Identity = t.IsFolder ? CaptureDirectory(t.FinalPath) : evidence.Identity,
            };
            if (t.IsFolder && Directory.Exists(t.FinalPath))
            {
                var walk = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
                foreach (var f in Directory.EnumerateFiles(t.FinalPath, "*", walk).OrderBy(x => x, StringComparer.Ordinal))
                {
                    var child = CaptureFile(f);
                    output.Files.Add(new BackupFileEntry
                    {
                        RelativePath = Path.GetRelativePath(t.FinalPath, f),
                        Fingerprint = child.Fingerprint,
                        Sha256 = child.Sha256,
                        Identity = child.Identity,
                    });
                }
                foreach (var folder in Directory.EnumerateDirectories(t.FinalPath, "*", walk))
                    if (CaptureDirectory(folder) is { } identity)
                        output.Directories.Add(new BackupDirectoryEntry(Path.GetRelativePath(t.FinalPath, folder), identity));
            }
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
        var journal = Path.Combine(batch.Dir, "batch.json");
        var stage = Path.Combine(batch.Dir, $".batch-{Guid.NewGuid():N}.partial");
        bool staged = false;
        try
        {
            using (var stream = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                staged = true;
                JsonSerializer.Serialize(stream, batch, SettingsStore.Options);
                stream.Flush(flushToDisk: true);
            }
            File.Move(stage, journal, overwrite: true); // App-owned journal, never a work file.
            staged = false;
        }
        finally
        {
            if (staged)
            {
                try { File.Delete(stage); }
                catch (Exception ex) when (IsRestoreFileError(ex)) { Log.Error("Cannot remove the unfinished backup journal", ex); }
            }
        }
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

    // Observers let tests coordinate ordinary file changes at exact operation boundaries.
    internal static List<string> Restore(BackupBatch batch, Action<string>? beforePublishingInput,
        Action<string>? beforeCheckingExistingInput = null, Action<string>? beforeCheckingOutput = null)
    {
        var lines = new List<string>();
        // Check every required backup before any change. Refusals never trigger output cleanup.
        var inputsWithCopies = batch.Inputs.Where(input => input.BackupFile is not null).ToArray();
        foreach (var input in inputsWithCopies) CheckRestoreInput(batch, input);

        foreach (var input in inputsWithCopies)
        {
            var action = CheckRestoreInput(batch, input);
            if (action == RestoreInputAction.AlreadyOriginal) { lines.Add($"already original: {input.Path}"); continue; }
            try
            {
                var target = Path.GetFullPath(input.Path);
                var dir = Path.GetDirectoryName(target) ?? throw new IOException("A destination folder is required.");
                if (action == RestoreInputAction.PublishNew)
                {
                    Directory.CreateDirectory(dir);
                    var parents = OperatingSystem.IsWindows() ? WindowsRestoreHandle.PinParent(target) : null;
                    try
                    {
                        var result = BackupCopy.SaveToNewPath(target, stage =>
                        {
                            File.Copy(input.BackupFile!, stage, overwrite: true); // The app-owned stage only.
                            beforePublishingInput?.Invoke(input.Path);
                        });
                        if (result != BackupCopy.Result.Saved)
                        {
                            Hold(batch);
                            throw new RestoreBlockedException(input.Path, input.BackupFile!);
                        }
                    }
                    finally
                    {
                        if (parents is not null) WindowsRestoreHandle.DisposeParents(parents);
                    }
                }
                else
                {
                    beforeCheckingExistingInput?.Invoke(input.Path);
                    if (!OperatingSystem.IsWindows())
                    {
                        Hold(batch);
                        throw new RestoreBlockedException(input.Path, input.BackupFile!);
                    }
                    ReplaceCheckedInput(batch, input, target, dir, lines, beforePublishingInput);
                }
            }
            catch (Exception ex) when (ex is not RestoreBlockedException && IsRestoreFileError(ex))
            {
                Hold(batch);
                throw new RestoreBlockedException(input.Path, ex);
            }
            lines.Add($"restored {input.Path}");
        }

        var inputNames = batch.Inputs.Select(input => Path.GetFullPath(input.Path)).ToHashSet(PathIdentity.Comparer);
        foreach (var output in batch.Outputs)
        {
            if (inputNames.Contains(Path.GetFullPath(output.Path)))
            {
                lines.Add($"left in place (also a batch input): {output.Path}");
                continue;
            }
            if (output.IsFolder)
            {
                if (!Directory.Exists(output.Path))
                {
                    lines.Add($"already gone: {output.Path}");
                    continue;
                }
                if (!OperatingSystem.IsWindows() || output.Identity is null)
                {
                    lines.Add($"left in place (cannot safely check this folder): {output.Path}");
                    continue;
                }
                // The folder we inspect must be the one the run recorded. Keep its handle from
                // that check through file cleanup; release it before requesting folder deletion.
                bool useFolder = false;
                int removed = 0;
                string root = Path.GetFullPath(output.Path);
                try
                {
                    using var folder = WindowsRestoreHandle.Open(root, directory: true, forRemoval: false);
                    useFolder = folder.Identity() == output.Identity;
                    if (useFolder)
                    {
                        foreach (var entry in output.Files)
                        {
                            if (ContainedPath(root, entry.RelativePath) is not { } full || inputNames.Contains(full) ||
                                !File.Exists(full)) continue;
                            beforeCheckingOutput?.Invoke(full);
                            if (TryRemoveOutput(full, entry.Fingerprint, entry.Sha256, entry.Identity)) removed++;
                        }
                        foreach (var child in output.Directories.OrderByDescending(d => d.RelativePath.Length))
                            if (ContainedPath(root, child.RelativePath) is { } full)
                                TryRemoveDirectory(full, child.Identity);
                    }
                }
                catch (Exception ex) when (IsRestoreFileError(ex))
                {
                    Log.Error($"Cannot check the folder output {output.Path}; Restore keeps it", ex);
                    useFolder = false;
                }
                if (useFolder && TryRemoveDirectory(root, output.Identity))
                    lines.Add($"removed folder {output.Path}");
                else
                    lines.Add($"removed {removed} file(s) the run made; folder left in place: {output.Path}");
            }
            else if (!File.Exists(output.Path)) lines.Add($"already gone: {output.Path}");
            else
            {
                beforeCheckingOutput?.Invoke(output.Path);
                if (TryRemoveOutput(output.Path, output.Fingerprint, output.Sha256, output.Identity))
                    lines.Add($"removed {output.Path}");
                else
                    lines.Add($"left in place (changed or cannot safely check): {output.Path}");
            }
        }
        batch.Status = "undone";
        batch.Held = batch.RestoreHolds.Count != 0;
        batch.UndoneUtc = DateTime.UtcNow;
        Save(batch);
        return lines;
    }

    static string? ContainedPath(string root, string relative)
    {
        if (Path.IsPathRooted(relative) ||
            relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(p => p is "." or ".."))
            return null;
        var full = Path.GetFullPath(Path.Combine(root, relative));
        var prefix = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    static void ReplaceCheckedInput(BackupBatch batch, BackupInput input, string target, string parent,
        List<string> lines, Action<string>? beforePublishingInput)
    {
        using var existing = WindowsRestoreHandle.Open(target);
        if (existing.ContentSha256() != input.ResultSha256 ||
            (input.ResultIdentity is not null && existing.Identity() != input.ResultIdentity) ||
            (input.ResultFingerprint is not null && existing.Fingerprint() != input.ResultFingerprint))
        {
            Hold(batch);
            throw new RestoreBlockedException(input.Path, input.BackupFile!);
        }

        // The name holds a verified, locked result. Stage first so a copy failure cannot remove it.
        // Move it aside by its verified handle; publish by the staged handle with no replacement.
        string readyPath = Path.Combine(parent, $".ctxdrop-restore-{Guid.NewGuid():N}.partial");
        string heldPath = Path.Combine(parent, $"CtxDrop recovery {Guid.NewGuid():N}{Path.GetExtension(target)}");
        if (BackupCopy.SaveToNewPath(readyPath, temp => File.Copy(input.BackupFile!, temp, overwrite: true)) != BackupCopy.Result.Saved)
            throw new IOException("Cannot stage the saved original for Restore.");
        using var staged = WindowsRestoreHandle.Open(readyPath);
        var hold = new BackupRestoreHold(target, heldPath);
        bool moved = false, published = false;
        try
        {
            // Permanent evidence before the former name can disappear. Pruning must keep a
            // batch with a hold, including after an interruption between the two renames.
            batch.RestoreHolds.Add(hold);
            batch.Held = true;
            Save(batch);
            existing.Rename(heldPath);
            moved = true;
            beforePublishingInput?.Invoke(input.Path);
            staged.Rename(target);
            published = true;

            try
            {
                existing.Remove();
                batch.RestoreHolds.Remove(hold);
            }
            catch (IOException)
            {
                lines.Add($"left the former output for recovery: {heldPath}");
            }
        }
        catch (Exception ex) when (IsRestoreFileError(ex))
        {
            if (moved && !published)
            {
                // A file may have arrived at the original name. Roll back only if it is free.
                try { existing.Rename(target); moved = false; }
                catch (IOException rollback)
                {
                    Log.Error($"Restore kept the former output at {heldPath}", rollback);
                    throw new RestoreBlockedException(input.Path, input.BackupFile!, heldPath, ex);
                }
            }
            if (!moved) batch.RestoreHolds.Remove(hold);
            throw;
        }
        finally
        {
            if (!published)
            {
                try { staged.Remove(); }
                catch (IOException ex) { Log.Error("Cannot remove the unused Restore stage", ex); }
            }
        }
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
