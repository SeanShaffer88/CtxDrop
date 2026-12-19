using CtxDrop.Core;
using CtxDrop.Platform;
using Microsoft.Win32.SafeHandles;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

internal static class CrossVolumeProof
{
    internal static async Task<int> Run(string destinationParent)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("This proof needs Windows.");
        string temp = ValidateParent(Path.GetTempPath()), other = ValidateParent(destinationParent);
        if (Path.GetPathRoot(temp) == Path.GetPathRoot(other)) throw new ArgumentException("Choose an owned folder on a second Windows volume.");
        string token = "ctxdrop-cross-volume-" + Guid.NewGuid().ToString("N");
        string sourceRoot = Path.Combine(temp, token), destinationRoot = Path.Combine(other, token);
        if (Path.Exists(sourceRoot) || Path.Exists(destinationRoot)) throw new IOException("The fixture directory already exists.");
        Directory.CreateDirectory(sourceRoot);
        Directory.CreateDirectory(destinationRoot);
        bool passed = false;
        try
        {
            var native = new WindowsFileManagementPlatform();
            string source = Path.Combine(sourceRoot, "move.txt"), otherPath = Path.Combine(destinationRoot, "move.txt");
            byte[] sample = Enumerable.Range(0, 140_000).Select(i => (byte)(i % 251)).ToArray();
            await File.WriteAllBytesAsync(source, sample);
            await File.WriteAllTextAsync(otherPath, "owned collision sentinel");
            var capture = FileManagement.Capture([source], native);
            Require(capture.Problems.Count == 0 && capture.Files.Count == 1, "source capture failed");
            var existing = FileManagement.Capture([otherPath], native);
            Require(existing.Files.Single().Identity.Volume != capture.Files.Single().Identity.Volume,
                "the fixtures do not have different native volume identities");

            bool refused = false;
            try { await FileManagement.MoveAsync(capture, destinationRoot, native); }
            catch (IOException) { refused = true; }
            Require(refused && File.Exists(source) && File.ReadAllText(otherPath) == "owned collision sentinel",
                "collision was not refused before touching either file");
            File.Delete(otherPath);

            var injected = new RefuseDestinationCommit(native, otherPath);
            var rollback = (await FileManagement.MoveAsync(capture, destinationRoot, injected)).Results.Single();
            Require(injected.Faults == 1 && rollback.Status == FileManagementStatus.Failed
                && rollback.Destination is null && rollback.PreservedStage is null && Matches(source, sample)
                && !Path.Exists(otherPath) && NoPartials(sourceRoot, destinationRoot), "destination commit failure did not roll back the staged source");
            Console.WriteLine("PASS native second-volume Move: injected destination commit refusal restored the original and removed owned partials.");

            var moved = (await FileManagement.MoveAsync(FileManagement.Capture([source], native), destinationRoot, native)).Results.Single();
            Require(moved.Status == FileManagementStatus.Moved && !Path.Exists(source) && Matches(otherPath, sample)
                && NoPartials(sourceRoot, destinationRoot), "second-volume Move failed: " + moved.Message);
            Console.WriteLine("PASS native second-volume Move: different volume identities; source removed only after matching copy; no partials.");

            // This is deliberately a new reviewed Move in the opposite direction, not application Undo.
            var returned = (await FileManagement.MoveAsync(FileManagement.Capture([otherPath], native), sourceRoot, native)).Results.Single();
            Require(returned.Status == FileManagementStatus.Moved && Matches(source, sample) && !Path.Exists(otherPath),
                "new reviewed reverse Move failed: " + returned.Message);
            Console.WriteLine("PASS separate reverse Move. Native Move does not create an Undo backup.");

            string original = Path.Combine(sourceRoot, "rename-before.txt"), renamed = Path.Combine(sourceRoot, "rename-after.txt");
            await File.WriteAllBytesAsync(original, sample);
            var settings = new Settings { BackupDirectory = Path.Combine(destinationRoot, "backups"), LoadFailed = true };
            JsonObject run = await Automation.RunAsync(new("file.rename", [original],
                new Dictionary<string, string> { ["find"] = "before", ["replace"] = "after" }, null), settings, null, default);
            Require((bool?)run["ok"] == true && Matches(renamed, sample) && !Path.Exists(original), "fixture Rename did not commit");
            var batch = BackupStore.Find(settings, "latest") ?? throw new IOException("fixture action did not produce its backup");
            Require(batch.Inputs.Count == 1 && Matches(batch.Inputs[0].BackupFile!, sample)
                && Path.GetPathRoot(batch.Dir) == Path.GetPathRoot(destinationRoot), "backup is not on the other volume");
            await File.WriteAllTextAsync(original, "owned newer-work sentinel");
            refused = false;
            try { BackupStore.Restore(batch); } catch (IOException) { refused = true; }
            Require(refused && File.ReadAllText(original) == "owned newer-work sentinel" && Matches(renamed, sample),
                "undo did not preserve the newer original and renamed output");
            File.Delete(original);
            BackupStore.Restore(BackupStore.Load(batch.Dir)!);
            Require(Matches(original, sample) && !Path.Exists(renamed)
                && BackupStore.Load(batch.Dir)?.Status == "undone" && NoPartials(sourceRoot, destinationRoot), "second-volume backup restore failed");
            Console.WriteLine("PASS action backup Undo: Rename backup stored on different volume; preserved newer work; explicit retry restored original name and SHA-256.");

            passed = true;
            return 0;
        }
        finally
        {
            if (passed)
            {
                DeleteOwned(sourceRoot, temp, token);
                DeleteOwned(destinationRoot, other, token);
            }
            else Console.Error.WriteLine($"Exact fixture directories retained: {sourceRoot} and {destinationRoot}");
        }
    }

    static string ValidateParent(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
            throw new ArgumentException("Choose an absolute local fixture parent.");
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        string root = Path.GetPathRoot(full) ?? throw new ArgumentException("Choose a local volume.");
        if (Path.GetPathRoot(root) != root || new DriveInfo(root).DriveType != DriveType.Fixed
            || full == root || !Directory.Exists(full)) throw new ArgumentException("Choose an existing owned folder on a fixed local drive.");
        string current = root;
        foreach (string component in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, component);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new ArgumentException("Fixture parents may not cross a reparse point.");
        }
        return full;
    }

    static void DeleteOwned(string path, string parent, string token)
    {
        string exact = Path.GetFullPath(path);
        if (Path.GetDirectoryName(exact) != parent || Path.GetFileName(exact) != token
            || !token.StartsWith("ctxdrop-cross-volume-", StringComparison.Ordinal)
            || (File.GetAttributes(exact) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Refusing cleanup outside the exact fixture directory.");
        Directory.Delete(exact, recursive: true);
    }

    static bool NoPartials(string first, string second) => new[] { first, second }
        .All(folder => !Directory.EnumerateFiles(folder, "*.partial", SearchOption.TopDirectoryOnly).Any());
    static bool Matches(string file, byte[] expected) => File.Exists(file)
        && SHA256.HashData(File.ReadAllBytes(file)).AsSpan().SequenceEqual(SHA256.HashData(expected));
    static void Require(bool condition, string reason) { if (!condition) throw new IOException(reason); }

    sealed class RefuseDestinationCommit(WindowsFileManagementPlatform native, string destination) : IFileManagementPlatform
    {
        internal int Faults;
        public bool CanTrash => false;
        public FileIdentity Identity(SafeFileHandle handle) => native.Identity(handle);
        public void RenameNoOverwrite(string source, string target) => native.RenameNoOverwrite(source, target);
        public void RenameVerified(string source, string target, FileIdentity expected)
        {
            // Cross-device source rename is the real Windows call. Only the staged copy commit is injected.
            if (target == destination && Path.GetPathRoot(source) == Path.GetPathRoot(target))
            { Faults++; throw new IOException("Injected refusal before commit of the checked destination partial."); }
            native.RenameVerified(source, target, expected);
        }
        public Task TrashAsync(ManagedFileSnapshot file, CancellationToken cancellationToken) => throw new NotSupportedException();
        public void RemoveMovedSource(string stagePath, FileIdentity expected) => native.RemoveMovedSource(stagePath, expected);
    }
}
