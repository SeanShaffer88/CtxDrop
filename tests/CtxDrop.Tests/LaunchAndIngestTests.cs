namespace CtxDrop.Tests;

public class LaunchPlanTests
{
    [Fact]
    public void NoArguments_OpensDropTarget()
    {
        var plan = LaunchPlan.From([]);
        Assert.Equal(LaunchMode.DropTarget, plan.Mode);
        Assert.Empty(plan.Paths);
    }

    [Fact]
    public void FilePaths_GoStraightToMenu_InOrder()
    {
        var plan = LaunchPlan.From([@"C:\a b\one.mp4", @"\\server\share\two.png", @"D:\x\ümlaut 🎉.jpg"]);
        Assert.Equal(LaunchMode.Menu, plan.Mode);
        Assert.Equal([@"C:\a b\one.mp4", @"\\server\share\two.png", @"D:\x\ümlaut 🎉.jpg"], plan.Paths);
    }

    [Fact]
    public void SwitchesAndBlanks_AreNotPaths()
    {
        Assert.Equal(LaunchMode.DropTarget, LaunchPlan.From(["--verbose", "  ", "/x"]).Mode);
        var plan = LaunchPlan.From(["--verbose", @"C:\f.txt"]);
        Assert.Equal([@"C:\f.txt"], plan.Paths);
    }

    [Fact]
    public void LongPathPrefix_IsAPath()
    {
        var plan = LaunchPlan.From([@"\\?\C:\very\long\path.mp4"]);
        Assert.Equal(LaunchMode.Menu, plan.Mode);
    }
}

public class PathIngestTests
{
    [Fact]
    public void Files_FoldersAndMissing_AreHandled()
    {
        using var d = new TestDir();
        var a = d.File("a.txt", "hello");
        d.File(@"folder\b.txt", "b");
        d.File(@"folder\sub\c.txt", "c");
        var folder = Path.Combine(d.Path, "folder");

        var r = PathIngest.Ingest([a, folder, Path.Combine(d.Path, "missing.mp4")], 100);

        Assert.Equal(3, r.Items.Count);
        Assert.Single(r.Problems);
        Assert.Contains("Not found", r.Problems[0]);
        var c = r.Items.Single(i => i.Name == "c.txt");
        Assert.Equal(d.Path, c.BaseDir);                       // folder contents keep the folder in their relative path
        Assert.Equal(Path.Combine("folder", "sub", "c.txt"), c.RelativePath);
        Assert.False(r.Truncated);
    }

    [Fact]
    public void Duplicates_AreRemoved_CaseInsensitively()
    {
        using var d = new TestDir();
        var a = d.File("a.txt", "x");
        var r = PathIngest.Ingest([a, a.ToUpperInvariant(), $"\"{a}\"", d.Path], 100);
        Assert.Single(r.Items);
    }

    [Fact]
    public void HiddenFiles_InFolders_AreSkipped()
    {
        using var d = new TestDir();
        d.File(@"f\visible.txt", "v");
        var hidden = d.File(@"f\hidden.txt", "h");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        var r = PathIngest.Ingest([Path.Combine(d.Path, "f")], 100);
        Assert.Equal(["visible.txt"], r.Items.Select(i => i.Name));
    }

    [Fact]
    public void Cap_TruncatesAndSaysSo()
    {
        using var d = new TestDir();
        for (int i = 0; i < 10; i++) d.File($@"f\{i}.txt", "x");
        var r = PathIngest.Ingest([Path.Combine(d.Path, "f")], 4);
        Assert.Equal(4, r.Items.Count);
        Assert.True(r.Truncated);
    }

    [Fact]
    public void UnicodeAndLongPaths_Work()
    {
        using var d = new TestDir();
        var deep = string.Join('\\', Enumerable.Repeat("very-long-folder-name-segment", 10));
        var p = d.File(Path.Combine(deep, "ünïcødé 😀 file.txt"), "x");
        Assert.True(p.Length > 260);
        var r = PathIngest.Ingest([p], 10);
        Assert.Single(r.Items);
        Assert.Equal(FileKind.Text, Make.Item(r.Items[0].Path, d.Path).Kind);
    }

    [Fact]
    public void DropTargetAndExe_ShareOnePipeline()
    {
        // The floating target hands its dropped string[] to the same LaunchPlan/PathIngest/Detector chain as argv.
        using var d = new TestDir();
        var png = d.Png("pic.png", 4, 4);
        var txt = d.File("notes.md", "# hi");
        string[] dropped = [png, txt];

        var viaArgv = PathIngest.Ingest(LaunchPlan.From(dropped).Paths, 100).Items;
        var viaWindow = PathIngest.Ingest(dropped, 100).Items;
        foreach (var i in viaArgv.Concat(viaWindow)) Detector.Classify(i);

        Assert.Equal(viaArgv.Select(i => (i.Path, i.Kind, i.Format)), viaWindow.Select(i => (i.Path, i.Kind, i.Format)));
        Assert.Equal([FileKind.Image, FileKind.Text], viaArgv.Select(i => i.Kind));
    }
}
