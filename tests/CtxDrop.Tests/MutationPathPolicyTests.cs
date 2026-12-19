using System.Diagnostics;

namespace CtxDrop.Tests;

public sealed class MutationPathPolicyTests
{
    [Fact]
    public void Synthetic_protected_roots_are_case_insensitive_but_not_prefixes()
    {
        using var dir = new TestDir();
        string root = Directory.CreateDirectory(Path.Combine(dir.Path, "Guarded")).FullName;
        string sibling = Directory.CreateDirectory(Path.Combine(dir.Path, "Guarded work")).FullName;
        var guard = new MutationPathPolicy([root]);
        Assert.Contains("protected", guard.Check(root));
        Assert.Contains("protected", guard.Check(Path.Combine(dir.Path, "unused", "..", "gUaRdEd", "new.txt")));
        Assert.Null(guard.Check(Path.Combine(sibling, "example.txt")));
    }

    [Theory]
    [InlineData(@"\\?\C:\sample.txt")]
    [InlineData(@"\\.\C:\sample.txt")]
    [InlineData(@"\\server\share\sample.txt")]
    [InlineData(@"C:\test\sample.txt:stream")]
    [InlineData(@"C:\test\CON.txt")]
    [InlineData(@"C:\test\ProgramData.\sample.txt")]
    [InlineData(@"C:relative.txt")]
    public void Ambiguous_device_stream_or_network_paths_are_not_mutation_targets(string path)
        => Assert.NotNull(new MutationPathPolicy([]).Check(path));

    [Fact]
    public async Task Refuses_junction_output_and_rename_but_a_read_only_hash_still_works()
    {
        using var dir = new TestDir();
        string targetFile = dir.File(@"target\keep.txt", "do not change");
        string target = Path.GetDirectoryName(targetFile)!;
        string input = dir.File("normal.txt", "plain text");
        string link = Path.Combine(dir.Path, "alias");
        using var create = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target])
        { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        Assert.True(create.WaitForExit(5000));
        Assert.Equal(0, create.ExitCode);
        try
        {
            var s = new Settings();
            var outputDirectory = Path.Combine(link, "not-created");
            var convert = new Automation.RunRequest("text.txt.html", [input], new Dictionary<string, string>(), outputDirectory);
            var plan = Automation.Plan(convert, s, CancellationToken.None);
            var group = plan["groups"]![0]!;
            Assert.Equal("blocked", (string?)group["estimate"]);
            string refusal = (string)group["refusal"]!;
            Assert.Contains("junction", refusal);
            Assert.Null(group["example_output"]);
            var run = await Automation.RunAsync(convert, s, null, CancellationToken.None);
            Assert.False((bool?)run["ok"]);
            Assert.Equal(refusal, (string?)run["results"]![0]!["message"]);
            Assert.False(Directory.Exists(Path.Combine(target, "not-created")));

            string fileViaLink = Path.Combine(link, "keep.txt");
            var rename = new Automation.RunRequest("file.rename", [fileViaLink],
                new Dictionary<string, string> { ["find"] = "keep", ["replace"] = "bad" }, null);
            var renamePlan = Automation.Plan(rename, s, CancellationToken.None);
            Assert.Equal(refusal, (string?)renamePlan["groups"]![0]!["refusal"]);
            var renameRun = await Automation.RunAsync(rename, s, null, CancellationToken.None);
            Assert.False((bool?)renameRun["ok"]);
            Assert.Equal(refusal, (string?)renameRun["results"]![0]!["message"]);
            Assert.Equal("do not change", File.ReadAllText(targetFile));

            var read = new Automation.RunRequest("file.hash", [fileViaLink], new Dictionary<string, string>(), null);
            var hash = await Automation.RunAsync(read, s, null, CancellationToken.None);
            Assert.True((bool?)hash["ok"]);
            Assert.False(string.IsNullOrWhiteSpace((string?)hash["results"]![0]!["text"]));
            Assert.Single(Directory.EnumerateFileSystemEntries(target));
        }
        finally { if (Directory.Exists(link)) Directory.Delete(link); }
    }
}
