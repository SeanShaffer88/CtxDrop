using System.Text;
using System.Text.Json;

internal static class CleanupSelfTests
{
    internal static int Run(string parent)
    {
        var receipt = Fixtures.Prepare(parent, desktop: false);
        var checks = new List<string>(); Exception? failure = null;
        try
        {
            var clean = receipt.Entries.First(entry => entry.Kind == "file" && entry.Path.EndsWith(".txt", StringComparison.Ordinal));
            Fixtures.AssertHeldRenameDeniedAndDelete(clean, clean.Path + ".rename-denied");
            Fixtures.Require(!File.Exists(clean.Path), "Unchanged held-handle deletion failed."); checks.Add("Unchanged file deleted; rename while verified DELETE handle held was denied.");

            var changed = receipt.Entries.Last(entry => entry.Kind == "file" && entry.Path.EndsWith(".txt", StringComparison.Ordinal));
            byte[] changedBytes = Encoding.ASCII.GetBytes(new string('x', (int)changed.Length));
            File.WriteAllBytes(changed.Path, changedBytes); Refused(() => Fixtures.DeleteVerified(changed));
            Fixtures.Require(File.ReadAllBytes(changed.Path).SequenceEqual(changedBytes), "Changed file was not preserved."); checks.Add("Changed hash refused and bytes preserved.");

            var replaced = receipt.Entries.Single(entry => entry.Path.EndsWith(".pdf", StringComparison.Ordinal));
            byte[] original = File.ReadAllBytes(replaced.Path); File.Move(replaced.Path, replaced.Path + ".original");
            var replacement = Fixtures.NewTestFile(replaced.Path, original);
            Fixtures.Require(replacement.FileId != replaced.FileId || replacement.Volume != replaced.Volume, "Replacement fixture did not change native identity.");
            Refused(() => Fixtures.DeleteVerified(replaced)); Fixtures.Verify(replacement); checks.Add("Replaced native identity refused; identical replacement bytes preserved.");

            var nonempty = receipt.Entries.Single(entry => entry.Kind == "directory");
            var child = Fixtures.NewTestFile(Path.Combine(nonempty.Path, "owned-child.txt"), [1, 2, 3]);
            Refused(() => Fixtures.DeleteVerified(nonempty)); Fixtures.Verify(child); checks.Add("Nonempty owned directory and child preserved.");

            var busy = Fixtures.NewTestFile(Path.Combine(receipt.ExplorerRoot, "CtxDrop-busy-" + receipt.Id + ".txt"), [4, 5, 6]);
            using (var writer = new FileStream(busy.Path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) Refused(() => Fixtures.DeleteVerified(busy));
            Fixtures.Verify(busy); checks.Add("Busy writer refused; original file preserved.");

            var hardlink = Fixtures.NewTestHardlink(receipt); Refused(() => Fixtures.DeleteVerified(hardlink.Alias));
            Fixtures.Require(File.Exists(hardlink.Original) && File.Exists(hardlink.Alias.Path) && Fixtures.Hash(hardlink.Original) == hardlink.Alias.Sha256 && Fixtures.Hash(hardlink.Alias.Path) == hardlink.Alias.Sha256,
                "Owned hardlink refusal did not preserve both names and bytes.");
            checks.Add("Multiple hardlinks refused; both names and original bytes preserved.");

            var reparse = Fixtures.NewTestReparse(receipt); Refused(() => Fixtures.DeleteVerified(reparse));
            Fixtures.Require((File.GetAttributes(reparse.Path) & FileAttributes.ReparsePoint) != 0, "Reparse fixture was not preserved."); checks.Add("Opened reparse entry refused and preserved.");

            string emptyPath = Path.Combine(receipt.ExplorerRoot, "CtxDrop-empty-" + receipt.Id); Fixtures.NewDirectory(emptyPath);
            var id = Fixtures.Identity(emptyPath, true); Fixtures.DeleteVerified(new(emptyPath, "directory", null, 0, id.Volume, id.FileId));
            Fixtures.Require(!Directory.Exists(emptyPath), "Unchanged empty directory native deletion failed."); checks.Add("Unchanged empty directory deleted by its held handle.");
        }
        catch (Exception error) { failure = error; }
        var evidence = new { schema = "ctxdrop.live-file-click-cleanup-selftest/1", status = failure is null ? "Passed" : "Failed", root = receipt.Root, checks, error = failure?.Message, desktopFixturesCreated = false, inputInjected = false, retainedOwnedWorkEvidence = true };
        using (var file = new FileStream(Path.Combine(receipt.Root, "cleanup-selftest.json"), FileMode.CreateNew, FileAccess.Write, FileShare.Read)) JsonSerializer.Serialize(file, evidence, Fixtures.Json);
        Console.WriteLine(JsonSerializer.Serialize(evidence, Fixtures.Json)); return failure is null ? 0 : 1;
    }
    static void Refused(Action action)
    {
        bool refused = false;
        try { action(); } catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException) { refused = true; }
        Fixtures.Require(refused, "Expected owned cleanup refusal did not occur.");
    }
}
