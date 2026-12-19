using System.Diagnostics;
using System.Text.Json.Nodes;

namespace CtxDrop.Tests;

public class FolderInventoryTests
{
    static string Child(TestDir fixture, string name) => Path.Combine(fixture.Path, name);

    [Fact]
    public void Lists_only_relative_names_and_does_not_open_file_data()
    {
        using var d = new TestDir();
        var path = d.File(@"tree\sub\example.tmp", "original");
        d.File(@"tree\keep.txt", "keep");
        Directory.CreateDirectory(Child(d, @"tree\empty"));
        using var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var report = FolderInventory.Scan(Child(d, "tree"), default);
        Assert.False(report.Truncated);
        Assert.False(report.Skipped);
        Assert.False(report.RootEmpty);
        Assert.True(report.Entries.Single(e => e.Path == "empty").Empty);
        Assert.False(report.Entries.Single(e => e.Path == "sub").Empty);
        Assert.True(report.Entries.Single(e => e.Path == "sub/example.tmp").LikelyTemporary);
        Assert.False(report.Entries.Single(e => e.Path == "keep.txt").LikelyTemporary);
        Assert.All(report.Entries, e => Assert.False(Path.IsPathRooted(e.Path)));
        locked.Dispose();
        Assert.Equal("original", File.ReadAllText(path));
    }

    [Fact]
    public void Marks_partial_scans_and_does_not_claim_unknown_folders_empty()
    {
        using var d = new TestDir();
        d.File(@"a\b\c\deep.txt", "x");
        d.File("top.txt", "x");
        var capped = FolderInventory.Scan(d.Path, default, maxEntries: 1);
        Assert.Single(capped.Entries);
        Assert.Contains("entries", capped.Limits);
        Assert.True(capped.Truncated);
        var shallow = FolderInventory.Scan(d.Path, default, maxDepth: 1);
        Assert.Contains("depth", shallow.Limits);
        Assert.Null(shallow.Entries.Single(e => e.Path == "a").Empty);
        Assert.DoesNotContain(shallow.Entries, e => e.Path.Contains('/'));
        var timed = FolderInventory.Scan(d.Path, default, timeLimit: TimeSpan.Zero);
        Assert.Contains("time", timed.Limits);
        Assert.Null(timed.RootEmpty);
        Assert.Empty(timed.Entries);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => FolderInventory.Scan(d.Path, cancel.Token));
    }

    [Fact]
    public void Refuses_junction_roots_and_does_not_follow_child_junctions()
    {
        using var d = new TestDir();
        var external = Path.GetDirectoryName(d.File(@"external\unrelated.txt", "unrelated"))!;
        var root = Directory.CreateDirectory(Child(d, "tree")).FullName;
        var alias = Path.Combine(root, "alias");
        using (var process = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", alias, external])
               { UseShellExecute = false, CreateNoWindow = true })!)
        {
            Assert.True(process.WaitForExit(10_000));
            Assert.Equal(0, process.ExitCode);
        }
        try
        {
            var report = FolderInventory.Scan(root, default);
            var entry = Assert.Single(report.Entries);
            Assert.Equal("reparse", entry.Kind);
            Assert.Equal("target-not-checked", entry.SkipReason);
            Assert.True(report.Skipped);
            Assert.Throws<ToolException>(() => FolderInventory.Scan(alias, default));
            Assert.Throws<ToolException>(() => FolderInventory.Scan(Path.Combine(alias, "missing"), default));
        }
        finally { Directory.Delete(alias); }
    }

    [Fact]
    public void Publishes_an_atomic_no_overwrite_report_only_outside_source()
    {
        using var d = new TestDir();
        var file = d.File(@"tree\file.txt", "unchanged");
        var tree = Path.GetDirectoryName(file)!;
        var nested = Directory.CreateDirectory(Path.Combine(tree, "empty")).FullName;
        var target = Directory.CreateDirectory(Child(d, "output")).FullName;
        var final = Path.Combine(target, FolderInventory.ReportName);
        Assert.Throws<ToolException>(() => FolderInventory.Scan(tree, default, reportFolder: nested));
        Assert.Empty(Directory.EnumerateFileSystemEntries(nested));
        FolderInventory.Scan(tree, default, reportFolder: target);
        var initial = File.ReadAllText(final);
        Assert.Contains("file.txt", initial);
        Assert.DoesNotContain("unchanged", initial);
        File.WriteAllText(final, "do not replace");
        Assert.Throws<ToolException>(() => FolderInventory.Scan(tree, default, reportFolder: target));
        Assert.Equal("do not replace", File.ReadAllText(final));
        Assert.Single(Directory.EnumerateFileSystemEntries(target));
        Assert.Equal("unchanged", File.ReadAllText(file));
    }

    [Fact]
    public async Task Cli_requires_explicit_directory_and_does_not_load_settings()
    {
        using var d = new TestDir();
        var file = d.File("only.txt", "x");
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        Assert.True(Cli.IsCommand(["folder-inventory", d.Path]));
        Assert.Equal(0, await Cli.RunAsync(["folder-inventory", d.Path, "--json"], stdout, stderr,
            () => throw new InvalidOperationException("Must not load settings.")));
        var result = JsonNode.Parse(stdout.ToString())!;
        Assert.Equal("only.txt", (string?)result["entries"]![0]!["path"]);
        Assert.Empty(stderr.ToString());
        Assert.NotEqual(0, await Cli.RunAsync(["folder-inventory", file], TextWriter.Null, TextWriter.Null,
            () => throw new InvalidOperationException("Must not load settings.")));
        Assert.Throws<ToolException>(() => FolderInventory.Scan(Path.GetPathRoot(d.Path)!, default));
        Assert.Throws<ToolException>(() => FolderInventory.Scan(@"\\test-invalid-host\share\folder", default));
    }

    [Theory]
    [InlineData(0x1000)]
    [InlineData(0x40000)]
    [InlineData(0x400000)]
    public void Recognizes_windows_offline_and_recall_attribute_bits(int mask) =>
        Assert.True(WindowsRestoreHandle.IsOfflinePlaceholder((FileAttributes)mask));
}
