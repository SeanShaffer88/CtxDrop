using Microsoft.Win32.SafeHandles;
using System.Security.Cryptography;

namespace CtxDrop.Core;

/// <summary>Opaque identity from an opened native file handle, rather than a pathname.</summary>
public sealed record FileIdentity(string Volume, string FileId);
public sealed record ManagedFileSnapshot(string Path, FileIdentity Identity, long Length, DateTime LastWriteUtc);
public sealed record FileSelectionSnapshot(IReadOnlyList<ManagedFileSnapshot> Files, IReadOnlyList<string> Problems);
public enum FileManagementStatus { Moved, Trashed, Skipped, Failed, Cancelled, Partial }
public sealed record FileManagementResult(string Source, string? Destination, FileManagementStatus Status, string Message, string? PreservedStage = null);
public sealed record FileManagementLedger(IReadOnlyList<FileManagementResult> Results);

/// <summary>Only identity and reversible OS trash are platform-specific. No permanent-delete trash fallback is allowed.</summary>
public interface IFileManagementPlatform
{
    bool CanTrash { get; }
    FileIdentity Identity(SafeFileHandle handle);
    /// <summary>Atomic same-volume rename without replacement or implicit cross-volume copy/delete.</summary>
    void RenameNoOverwrite(string source, string destination);
    /// <summary>Renames the verified source identity; Windows uses its opened handle rather than rebinding a path.</summary>
    void RenameVerified(string source, string destination, FileIdentity expected)
    {
        using var held = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (Identity(held.SafeFileHandle) != expected) throw new IOException("The rename source changed.");
        RenameNoOverwrite(source, destination);
    }
    Task TrashAsync(ManagedFileSnapshot file, CancellationToken cancellationToken);
    /// <summary>Removes a verified unique move stage after its destination is committed. Unix path removal retains a concurrent-rename race.</summary>
    void RemoveMovedSource(string stagePath, FileIdentity expected)
    {
        using var stream = new FileStream(stagePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (Identity(stream.SafeFileHandle) != expected) throw new IOException("The move stage changed; source removal was refused.");
        File.Delete(stagePath);
    }
}

/// <summary>Exact-file selection operations. Hosts own confirmation, clipboard, dialogs, scheduling and close/cancellation gates.</summary>
public static class FileManagement
{
    public const int MaximumFiles = 5000;
    public static FileSelectionSnapshot Capture(IReadOnlyList<string> paths, IFileManagementPlatform platform, CancellationToken ct = default)
    {
        if (paths.Count > MaximumFiles) throw new ArgumentException("The file selection exceeds 5000 files.");
        var files = new List<ManagedFileSnapshot>(); var problems = new List<string>();
        var seen = new HashSet<string>(PathIdentity.Comparer);
        var identities = new HashSet<FileIdentity>();
        foreach (var raw in paths)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (!Path.IsPathFullyQualified(raw)) throw new IOException("The file path is not absolute.");
                string path = Path.GetFullPath(raw);
                if (!seen.Add(path)) throw new IOException("The same source path appears more than once.");
                RejectUnavailable(path);
                using var stream = Open(path, allowWriters: true);
                var identity = platform.Identity(stream.SafeFileHandle);
                if (!identities.Add(identity)) throw new IOException("Several selected paths refer to the same native file identity.");
                files.Add(new(path, identity, stream.Length, File.GetLastWriteTimeUtc(stream.SafeFileHandle)));
            }
            catch (Exception ex) when (IsFileError(ex)) { problems.Add(Path.GetFileName(raw) + ": " + ex.Message); }
        }
        return new(Array.AsReadOnly(files.ToArray()), Array.AsReadOnly(problems.ToArray()));
    }

    public static IReadOnlyList<string> Validate(FileSelectionSnapshot selection, IFileManagementPlatform platform, CancellationToken ct = default)
    {
        var problems = selection.Problems.ToList();
        foreach (var file in selection.Files)
        {
            ct.ThrowIfCancellationRequested();
            try { using var stream = OpenVerified(file.Path, file, platform); }
            catch (Exception ex) when (IsFileError(ex)) { problems.Add(Path.GetFileName(file.Path) + ": " + ex.Message); }
        }
        return Array.AsReadOnly(problems.ToArray());
    }

    public static string MoveDestination(ManagedFileSnapshot file, string directory) => Path.Combine(Path.GetFullPath(directory), Path.GetFileName(file.Path));

    /// <summary>Hashes the active properties file only, with identity/metadata checks surrounding a single bounded pass.</summary>
    public static async Task<IReadOnlyDictionary<string, string>> HashesAsync(ManagedFileSnapshot file, IFileManagementPlatform platform, CancellationToken ct = default)
    {
        using var stream = OpenVerified(file.Path, file, platform);
        var values = await FileTools.HashStreamAsync(stream, FileTools.HashAlgorithms, null, ct, file.Length).ConfigureAwait(false);
        if (platform.Identity(stream.SafeFileHandle) != file.Identity || stream.Length != file.Length || File.GetLastWriteTimeUtc(stream.SafeFileHandle) != file.LastWriteUtc)
            throw new IOException("The source changed; checksum results were discarded.");
        using var current = OpenVerified(file.Path, file, platform);
        return values;
    }

    public static Task<FileManagementLedger> MoveAsync(FileSelectionSnapshot selection, string destinationDirectory,
        IFileManagementPlatform platform, CancellationToken ct = default)
        => MoveAsync(selection, destinationDirectory, platform, MutationPathPolicy.System, ct);

    internal static async Task<FileManagementLedger> MoveAsync(FileSelectionSnapshot selection, string destinationDirectory,
        IFileManagementPlatform platform, MutationPathPolicy pathPolicy, CancellationToken ct = default)
    {
        RequireComplete(selection);
        pathPolicy.Demand(destinationDirectory);
        foreach (var file in selection.Files) pathPolicy.Demand(file.Path);
        if (!Path.IsPathFullyQualified(destinationDirectory) || !Directory.Exists(destinationDirectory)) throw new ArgumentException("Choose an existing absolute destination folder.");
        string directory = Path.GetFullPath(destinationDirectory);
        var destinations = selection.Files.Select(file => MoveDestination(file, directory)).ToArray();
        if (destinations.Distinct(PathIdentity.Comparer).Count() != destinations.Length) throw new ArgumentException("Several selected files have the same destination name. Choose separate folders or rename them first.");
        for (int i = 0; i < destinations.Length; i++)
        {
            pathPolicy.Demand(destinations[i]);
            if (PathIdentity.Comparer.Equals(destinations[i], selection.Files[i].Path))
                throw new ArgumentException("The destination is already a selected file's current folder. Choose another folder.");
            else if (File.Exists(destinations[i]) || Directory.Exists(destinations[i]))
                throw new IOException("A destination already exists. No file was moved; choose another folder or resolve the collision first.");
        }
        var initialProblems = Validate(selection, platform, ct);
        if (initialProblems.Count > 0) throw new IOException("The selection changed or became unavailable. Select the files again.");
        var results = new List<FileManagementResult>();
        foreach (var file in selection.Files)
        {
            if (ct.IsCancellationRequested) { results.Add(new(file.Path, null, FileManagementStatus.Cancelled, "Not started.")); continue; }
            results.Add(await MoveOne(file, MoveDestination(file, directory), platform, pathPolicy, ct).ConfigureAwait(false));
        }
        return new(Array.AsReadOnly(results.ToArray()));
    }

    static async Task<FileManagementResult> MoveOne(ManagedFileSnapshot file, string destination, IFileManagementPlatform platform, MutationPathPolicy pathPolicy, CancellationToken ct)
    {
        if (PathIdentity.Comparer.Equals(file.Path, destination)) return new(file.Path, destination, FileManagementStatus.Skipped, "Already in this folder.");
        if (File.Exists(destination) || Directory.Exists(destination)) return new(file.Path, destination, FileManagementStatus.Failed, "The destination already exists; nothing was overwritten.");
        string stage = Path.Combine(Path.GetDirectoryName(file.Path)!, ".ctxdrop-" + Guid.NewGuid().ToString("N") + ".partial");
        string partial = Path.Combine(Path.GetDirectoryName(destination)!, ".ctxdrop-" + Guid.NewGuid().ToString("N") + ".partial");
        bool staged = false, committed = false, destinationCreated = false, sourceRemoved = false;
        FileIdentity? partialIdentity = null;
        string? error = null; bool cancelled = false;
        try
        {
            pathPolicy.Demand(file.Path);
            pathPolicy.Demand(destination);
            pathPolicy.Demand(stage);
            using var source = OpenVerified(file.Path, file, platform);
            ct.ThrowIfCancellationRequested();
            platform.RenameVerified(file.Path, stage, file.Identity); staged = true;
            using (var check = OpenVerified(stage, file, platform)) { }
            ct.ThrowIfCancellationRequested();
            try
            {
                pathPolicy.Demand(stage);
                pathPolicy.Demand(destination);
                platform.RenameVerified(stage, destination, file.Identity);
                destinationCreated = true; staged = false;
                using var final = OpenVerified(destination, file, platform);
                committed = true; sourceRemoved = true; staged = false;
            }
            catch (IOException ex) when (WindowsCrossVolumeStreams.IsCrossDeviceRename(ex)
                && File.Exists(stage) && !File.Exists(destination) && !Directory.Exists(destination))
            {
                // Cross-volume moves cannot rename. Copy to a private destination partial and verify before committing.
                pathPolicy.Demand(destination);
                pathPolicy.Demand(partial);
                WindowsCrossVolumeStreams.RequireOnlyDefaultDataStream(source.SafeFileHandle);
                using var output = new FileStream(partial, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
                partialIdentity = platform.Identity(output.SafeFileHandle);
                using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[65536]; long copied = 0;
                source.Position = 0;
                while (true)
                {
                    int read = await source.ReadAsync(buffer, ct).ConfigureAwait(false);
                    if (read == 0) break;
                    if (read > file.Length - copied) throw new IOException("The source grew beyond its captured length.");
                    await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false); digest.AppendData(buffer, 0, read); copied += read;
                }
                if (copied != file.Length || File.GetLastWriteTimeUtc(source.SafeFileHandle) != file.LastWriteUtc)
                    throw new IOException("The source changed while it was copied.");
                await output.FlushAsync(ct).ConfigureAwait(false); output.Flush(flushToDisk: true);
                output.Position = 0;
                byte[] expected = digest.GetHashAndReset(); byte[] actual = await SHA256.HashDataAsync(output, ct).ConfigureAwait(false);
                if (!CryptographicOperations.FixedTimeEquals(expected, actual)) throw new IOException("The destination copy did not verify.");
                // Preserve the recorded timestamp on our private file, never adjust a committed destination.
                File.SetLastWriteTimeUtc(output.SafeFileHandle, file.LastWriteUtc);
                output.Flush(flushToDisk: true);
                output.Dispose();
                ct.ThrowIfCancellationRequested();
                using (var check = new FileStream(partial, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                    if (platform.Identity(check.SafeFileHandle) != partialIdentity
                        || File.GetLastWriteTimeUtc(check.SafeFileHandle) != file.LastWriteUtc)
                        throw new IOException("The destination partial changed or cannot preserve the source write time; the source is retained.");
                pathPolicy.Demand(partial);
                pathPolicy.Demand(destination);
                platform.RenameVerified(partial, destination, partialIdentity);
                destinationCreated = true;
                using var verifiedDestination = new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 65536, true);
                byte[] finalHash = await SHA256.HashDataAsync(verifiedDestination, ct).ConfigureAwait(false);
                if (platform.Identity(verifiedDestination.SafeFileHandle) != partialIdentity
                    || File.GetLastWriteTimeUtc(verifiedDestination.SafeFileHandle) != file.LastWriteUtc
                    || !CryptographicOperations.FixedTimeEquals(expected, finalHash))
                    throw new IOException("The committed destination did not verify; the source is retained.");
                committed = true;
                pathPolicy.Demand(stage);
                WindowsCrossVolumeStreams.RequireOnlyDefaultDataStream(source.SafeFileHandle);
                platform.RemoveMovedSource(stage, file.Identity); sourceRemoved = true; staged = false;
            }
        }
        catch (OperationCanceledException) { cancelled = true; error = "Canceled; uncommitted source work is restored where possible."; }
        catch (Exception ex) when (IsFileError(ex)) { error = ex.Message; }
        finally
        {
            if (partialIdentity is not null && File.Exists(partial))
            {
                try
                {
                    pathPolicy.Demand(partial);
                    platform.RemoveMovedSource(partial, partialIdentity);
                }
                catch (Exception ex) when (IsFileError(ex)) { error = (error is null ? "" : error + " ") + "Preserved destination partial: " + partial; }
            }
            if (staged && File.Exists(stage) && !File.Exists(file.Path) && !Directory.Exists(file.Path))
            {
                try
                {
                    pathPolicy.Demand(stage);
                    pathPolicy.Demand(file.Path);
                    using var held = new FileStream(stage, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                    if (platform.Identity(held.SafeFileHandle) != file.Identity) throw new IOException("The stage changed; it was preserved without restoring a foreign file.");
                    platform.RenameVerified(stage, file.Path, file.Identity); staged = false;
                }
                catch (Exception ex) when (IsFileError(ex)) { error ??= "The original path could not be restored."; }
            }
        }
        if (sourceRemoved && committed) return new(file.Path, destination, FileManagementStatus.Moved, "Moved.");
        return new(file.Path, destinationCreated ? destination : null, destinationCreated ? FileManagementStatus.Partial : cancelled ? FileManagementStatus.Cancelled : FileManagementStatus.Failed,
            error ?? "The file was not moved.", staged && File.Exists(stage) ? stage : null);
    }

    public static Task<FileManagementLedger> TrashAsync(FileSelectionSnapshot selection, IFileManagementPlatform platform, CancellationToken ct = default)
        => TrashAsync(selection, platform, MutationPathPolicy.System, ct);

    internal static async Task<FileManagementLedger> TrashAsync(FileSelectionSnapshot selection, IFileManagementPlatform platform,
        MutationPathPolicy pathPolicy, CancellationToken ct = default)
    {
        RequireComplete(selection);
        foreach (var file in selection.Files) pathPolicy.Demand(file.Path);
        if (!platform.CanTrash) throw new PlatformNotSupportedException("No reversible OS trash service is available.");
        if (Validate(selection, platform, ct).Count > 0) throw new IOException("The selection changed. Select the files again.");
        var results = new List<FileManagementResult>();
        foreach (var file in selection.Files)
        {
            if (ct.IsCancellationRequested) { results.Add(new(file.Path, null, FileManagementStatus.Cancelled, "Not started.")); continue; }
            try
            {
                // OS trash must receive the original name so ordinary restore preserves its original path.
                using (var guard = OpenVerified(file.Path, file, platform)) { }
                pathPolicy.Demand(file.Path);
                await platform.TrashAsync(file, ct).ConfigureAwait(false);
                results.Add(new(file.Path, null, FileManagementStatus.Trashed, "Sent to OS trash."));
            }
            catch (OperationCanceledException) { results.Add(new(file.Path, null, FileManagementStatus.Cancelled, "Canceled.")); }
            catch (Exception ex) when (IsFileError(ex) || ex is PlatformNotSupportedException)
            { results.Add(new(file.Path, null, FileManagementStatus.Failed, ex.Message)); }
        }
        return new(Array.AsReadOnly(results.ToArray()));
    }

    static void RequireComplete(FileSelectionSnapshot selection)
    {
        if (selection.Problems.Count > 0 || selection.Files.Count is < 1 or > MaximumFiles) throw new ArgumentException("Select a complete, available file snapshot first.");
    }
    static FileStream Open(string path, bool allowWriters = false) => new(path, FileMode.Open, FileAccess.Read,
        FileShare.Read | FileShare.Delete | (allowWriters ? FileShare.Write : FileShare.None), 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
    static FileStream OpenVerified(string path, ManagedFileSnapshot expected, IFileManagementPlatform platform)
    {
        RejectUnavailable(path);
        var stream = Open(path);
        try
        {
            if (platform.Identity(stream.SafeFileHandle) == expected.Identity && stream.Length == expected.Length && File.GetLastWriteTimeUtc(stream.SafeFileHandle) == expected.LastWriteUtc) return stream;
            throw new IOException("The selected file identity or metadata changed.");
        }
        catch { stream.Dispose(); throw; }
    }
    static void RejectUnavailable(string path)
    {
        var attributes = File.GetAttributes(path);
        if (Detector.IsCloudOnly(attributes) || (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new IOException("Folders, links and offline placeholders are not file-management targets.");
    }
    static bool IsFileError(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or System.ComponentModel.Win32Exception or NotSupportedException or System.Runtime.InteropServices.COMException;
}
