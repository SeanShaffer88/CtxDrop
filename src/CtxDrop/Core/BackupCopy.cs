namespace CtxDrop.Core;

/// <summary>Copies a saved original without doing any part of Undo.</summary>
internal static class BackupCopy
{
    internal enum Result { Saved, NameTaken, Unavailable }

    internal static BackupInput? SingleOriginal(BackupBatch? batch)
    {
        BackupInput? saved = null;
        if (batch is null) return null;
        foreach (var input in batch.Inputs)
        {
            if (string.IsNullOrWhiteSpace(input.BackupFile)) continue;
            if (saved is not null) return null;
            saved = input;
        }
        return saved;
    }

    internal static Result Save(BackupBatch batch, string destination)
    {
        if (SingleOriginal(batch) is not { BackupFile: { } saved } ||
            !IsOrdinaryPath(saved) || !IsOrdinaryPath(destination)) return Result.Unavailable;

        try
        {
            string batchDir = Path.GetFullPath(batch.Dir);
            string filesDir = Path.Combine(batchDir, "files");
            string source = Path.GetFullPath(saved);
            string target = Path.GetFullPath(destination);
            string? storeRoot = Path.GetDirectoryName(batchDir);

            // RecordInput stores each saved original directly in the batch's files folder.
            // Do not open paths elsewhere or follow a link inside a batch.
            if (!string.Equals(Path.GetDirectoryName(source), filesDir, StringComparison.OrdinalIgnoreCase) ||
                storeRoot is null || IsInsideOrEqual(storeRoot, target) ||
                !HasPlainAttributes(batchDir, expectDirectory: true) ||
                !HasPlainAttributes(filesDir, expectDirectory: true) ||
                !HasPlainAttributes(source, expectDirectory: false))
                return Result.Unavailable;

            const string zone = ":Zone.Identifier";
            bool preserveZone = File.Exists(source + zone);
            return SaveToNewPath(target, temp =>
            {
                // File.Copy on Windows carries file metadata, including the download mark on NTFS.
                File.Copy(source, temp, overwrite: true); // Only our exclusively created stage.
                if (preserveZone && !File.Exists(temp + zone))
                    throw new IOException("The destination does not preserve the download mark.");
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Log.Error("Cannot save an original from Backups", ex);
            return Result.Unavailable;
        }
    }

    internal static Result SaveToNewPath(string target, Action<string> writeCopy)
    {
        if (Path.Exists(target)) return Result.NameTaken;
        var directory = Path.GetDirectoryName(target) ?? throw new IOException("A destination folder is required.");
        string temp = Path.Combine(directory, $".ctxdrop-backup-{Guid.NewGuid():N}.partial");
        bool ownTemp = false;
        try
        {
            using (new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                ownTemp = true;
            writeCopy(temp);
            // The name can be taken after the check. Never use a replace operation here.
            try { File.Move(temp, target, overwrite: false); }
            catch (IOException) when (Path.Exists(target)) { return Result.NameTaken; }
            ownTemp = false;
            return Result.Saved;
        }
        finally
        {
            if (ownTemp)
            {
                try
                {
                    // The staged file can inherit ReadOnly. Clear it only on our failed stage.
                    var a = File.GetAttributes(temp);
                    if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(temp, a & ~FileAttributes.ReadOnly);
                    File.Delete(temp);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { Log.Error("Cannot remove an unfinished backup copy", ex); }
            }
        }
    }

    static bool HasPlainAttributes(string path, bool expectDirectory)
    {
        var a = File.GetAttributes(path);
        return (a & FileAttributes.ReparsePoint) == 0 &&
            ((a & FileAttributes.Directory) != 0) == expectDirectory;
    }

    static bool IsInsideOrEqual(string directory, string path) =>
        string.Equals(directory, path, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(Path.EndsInDirectorySeparator(directory) ? directory : directory + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    static bool IsOrdinaryPath(string path) =>
        Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\?\", StringComparison.Ordinal) &&
        !path.StartsWith(@"\\.\", StringComparison.Ordinal) &&
        Path.GetPathRoot(path) is { } root && !path.AsSpan(root.Length).Contains(':');
}
