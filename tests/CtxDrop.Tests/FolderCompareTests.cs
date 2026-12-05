using System.Text.Json.Nodes;

namespace CtxDrop.Tests;

/// <summary>Comparing two dropped folders: which files were added, removed or changed.</summary>
public class FolderCompareTests
{
    static readonly List<DropAction> Actions = ActionRegistry.Create(Make.Settings());
    static DropAction Folder => Actions.Single(a => a.Id == "folder.compare");

    static Task<JsonObject> Run(IReadOnlyList<string> paths, bool content = true) =>
        Automation.RunAsync(new Automation.RunRequest("folder.compare", paths,
            new Dictionary<string, string> { ["content"] = content ? "true" : "false" }, null), Make.Settings(), null, CancellationToken.None);

    static (string A, string B) Trees(TestDir d)
    {
        d.File(@"old\same.txt", "same\n");
        d.File(@"new\same.txt", "same\n");
        d.File(@"old\notes.txt", "one\ntwo\nthree\n");
        d.File(@"new\notes.txt", "one\nTWO\nthree\n");          // same size, different content
        d.File(@"old\sub\gone.bin", new byte[] { 1, 2, 3 });
        d.File(@"new\sub\added & more.txt", "x\n");
        d.File(@"old\photo.png", new byte[] { 0x89, 0x50, 0, 0 });
        d.File(@"new\photo.png", new byte[] { 0x89, 0x50, 0, 0, 1 }); // size changed, binary: no line diff
        var hidden = d.File(@"new\secret.txt", "hidden\n");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        var t = DateTime.UtcNow.AddHours(-1);
        foreach (var f in Directory.EnumerateFiles(d.Path, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(f, t);
        return (Path.Combine(d.Path, "old"), Path.Combine(d.Path, "new"));
    }

    [Fact]
    public void Ingest_remembers_the_dropped_folder()
    {
        using var d = new TestDir();
        var (a, b) = Trees(d);
        var loose = d.File("loose.txt", "x");
        var r = PathIngest.Ingest([a, loose], 100);
        Assert.All(r.Items.Where(i => i.Path != loose), i => Assert.Equal(a, i.Root));
        Assert.Null(r.Items.Single(i => i.Path == loose).Root);

        Assert.Equal(2, Folder.Targets(PathIngest.Ingest([a, b], 100).Items).Select(i => i.Root).Distinct().Count());
        Assert.Empty(Folder.Targets(PathIngest.Ingest([a], 100).Items));
        var c = Path.Combine(d.Path, "third"); d.File(@"third\x.txt", "x");
        Assert.Empty(Folder.Targets(PathIngest.Ingest([a, b, c], 100).Items));
        Assert.Empty(Folder.Targets(PathIngest.Ingest([loose, d.File("other.txt", "y")], 100).Items));
    }

    [Fact]
    public async Task Report_lists_differences_and_changed_lines()
    {
        using var d = new TestDir();
        var (a, b) = Trees(d);
        var json = await Run([a, b]);
        var res = json["results"]![0]!;
        Assert.Equal("done", (string?)res["status"]);
        Assert.Equal("2 changed, 1 only in old, 1 only in new", (string?)res["message"]);
        var html = File.ReadAllText((string)res["outputs"]![0]!);
        Assert.Equal(Path.Combine(d.Path, "old vs new.html"), (string?)res["outputs"]![0]);
        Assert.Contains(@"sub\gone.bin", html);
        Assert.Contains(@"sub\added &amp; more.txt", html);
        Assert.DoesNotContain("added & more", html);
        Assert.DoesNotContain("secret.txt", html);                       // hidden
        Assert.Contains("<span class=\"i\">+TWO</span>", html);          // notes.txt line change
        Assert.Contains("1 the same", html);
        Assert.Single(html.Split("<details>").Skip(1));                  // photo.png is binary: no line diff
    }

    [Fact]
    public async Task Quick_mode_trusts_size_and_time()
    {
        using var d = new TestDir();
        var (a, b) = Trees(d);
        var res = (await Run([a, b], content: false))["results"]![0]!;
        Assert.Equal("1 changed, 1 only in old, 1 only in new", (string?)res["message"]); // notes.txt looks unchanged
    }

    [Fact]
    public async Task Identical_folders_are_skipped()
    {
        using var d = new TestDir();
        d.File(@"x\a.txt", "1"); d.File(@"x\b\c.txt", "2");
        d.File(@"y\a.txt", "1"); d.File(@"y\b\c.txt", "2");
        var res = (await Run([Path.Combine(d.Path, "x"), Path.Combine(d.Path, "y")]))["results"]![0]!;
        Assert.Equal("skipped", (string?)res["status"]);
        Assert.Equal("No differences (2 files)", (string?)res["message"]);
    }

    [Fact]
    public async Task Byte_compare_and_names()
    {
        using var d = new TestDir();
        var p = d.File("p.bin", new byte[3_000_000]);
        var bytes = new byte[3_000_000]; bytes[2_999_999] = 1;
        var q = d.File("q.bin", bytes);
        Assert.False(await FolderDiff.SameContentAsync(p, q, CancellationToken.None));
        Assert.True(await FolderDiff.SameContentAsync(p, p, CancellationToken.None));
        Assert.Equal("D drive", FolderDiff.DisplayName(@"D:\"));
        Assert.Equal("Photos", FolderDiff.DisplayName(@"D:\Photos\"));
    }
}
