namespace CtxDrop.Tests;

public sealed class GapMenuTests
{
    static List<DropAction> Registry() => ActionRegistry.Create(Make.Settings());
    static IReadOnlyList<ActionMenuNode> Tree(InputItem[] items, IReadOnlyDictionary<string, string>? unavailable = null) =>
        ActionMenuTree.Build(Registry(), items, MenuContentEvidence.Inspect(items), unavailable);
    static ActionMenuBranch Branch(IEnumerable<ActionMenuNode> nodes, string id) =>
        Assert.Single(nodes.OfType<ActionMenuBranch>(), b => b.Id == id);
    static ActionMenuLeaf Leaf(ActionMenuBranch node, string id) =>
        Assert.Single(node.Children.OfType<ActionMenuLeaf>(), l => l.Action.Id == id);

    [Theory]
    [InlineData(".srt", "1\n00:00:01,000 --> 00:00:02,000\nHello\n", "text.vtt")]
    [InlineData(".vtt", "WEBVTT\n\n00:01.000 --> 00:02.000\nHello\n", "text.srt")]
    public void Subtitle_convert_and_shift_are_one_category_and_are_suggested(string extension, string data, string convert)
    {
        using var dir = new TestDir();
        var item = Make.Item(dir.File("clip" + extension, data), dir.Path);
        var subtitle = Branch(Tree([item]), "subtitles");
        Assert.True(Leaf(subtitle, "sub.shift").Enabled);
        Assert.True(Leaf(subtitle, convert).Enabled);
        var suggestions = SuggestedActions.Pick(Registry(), [item], [], (a, _) => a.Id != "sub.convert");
        Assert.Equal(new[] { "sub.shift", convert }, suggestions.Take(2).Select(a => a.Id));
    }

    [Fact]
    public void Open_with_is_a_single_input_desktop_action()
    {
        using var dir = new TestDir();
        var first = Make.Item(dir.File("first.txt", "fixture"), dir.Path);
        var second = Make.Item(dir.File("second.txt", "fixture"), dir.Path);
        var open = Branch(Branch(Tree([first]), "file").Children, "open");
        var action = Leaf(open, "file.openwith").Action;
        Assert.NotNull(action.Instant);
        Assert.Null(action.Run);
        Assert.Empty(action.Targets([first, second]));
        var cloud = new InputItem { Path = first.Path, BaseDir = dir.Path, CloudOnly = true };
        Assert.Empty(action.Targets([cloud]));
    }

    [Fact]
    public void Seven_zip_is_under_file_compress_and_has_dependency_feedback()
    {
        using var dir = new TestDir();
        var file = Make.Item(dir.File("a.txt", "hello"), dir.Path);
        var tree = Tree([file], new Dictionary<string, string> { ["archive.7z"] = "Needs 7-Zip" });
        var compress = Branch(Branch(tree, "file").Children, "compress");
        var leaf = Leaf(compress, "archive.7z");
        Assert.False(leaf.Enabled);
        Assert.Equal("Needs 7-Zip", leaf.UnavailableReason);
        Assert.Same(file, Assert.Single(leaf.Targets));
    }
}
