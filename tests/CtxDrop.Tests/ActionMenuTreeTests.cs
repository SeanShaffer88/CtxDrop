using PdfSharp.Pdf;
namespace CtxDrop.Tests;

public class ActionMenuTreeTests
{
    static InputItem Item(string path) { var item = new InputItem { Path=path, BaseDir=Path.GetDirectoryName(path)!, Size=new FileInfo(path).Length }; Detector.Classify(item); return item; }
    static InputItem Pdf(TestDir dir, string name)
    { string path=Path.Combine(dir.Path,name); using(var doc=new PdfDocument()){doc.AddPage();doc.Save(path);} return Item(path); }
    static IReadOnlyList<ActionMenuNode> Tree(InputItem[] items, string? search=null, IReadOnlyDictionary<string,string>? missing=null, IReadOnlySet<string>? hidden=null) =>
        ActionMenuTree.Build(ActionRegistry.Create(Make.Settings()),items,MenuContentEvidence.Inspect(items),missing,hidden,search);
    static IEnumerable<ActionMenuLeaf> Leaves(IEnumerable<ActionMenuNode> nodes) => nodes.SelectMany(node=>node is ActionMenuLeaf leaf ? [leaf] : node is ActionMenuBranch branch ? Leaves(branch.Children) : []);
    static ActionMenuBranch Branch(IReadOnlyList<ActionMenuNode> tree,string id)=>Assert.Single(tree.OfType<ActionMenuBranch>(),b=>b.Id==id);

    [Fact]
    public void Favorites_promote_exact_enabled_targets_once_in_saved_order()
    {
        using var dir = new TestDir();
        var png = Item(dir.Png("photo.png", 32, 24));
        var text = Item(dir.File("notes.txt", "hello world"));
        InputItem[] inputs = [png, text];
        var actions = ActionRegistry.Create(Make.Settings());
        var evidence = MenuContentEvidence.Inspect(inputs);
        string[] pins = ["file.hash", "image.rotate180", "image.rot180", "video.mute",
            "image.webp", "text.txt.md", "unknown.action"];
        var tree = ActionMenuTree.BuildWithFavorites(actions, inputs, evidence, pins,
            new Dictionary<string, string> { ["image.webp"] = "Needs FFmpeg" },
            new HashSet<string> { "text.txt.md" });
        var favorite = Assert.IsType<ActionMenuBranch>(tree[0]);
        Assert.Equal("favorites", favorite.Id);
        var promoted = favorite.Children.Cast<ActionMenuLeaf>().ToArray();
        Assert.Equal(["file.hash", "image.rot180"], promoted.Select(x => x.Action.Id));
        Assert.Equal(inputs, promoted[0].Targets);
        Assert.Same(png, Assert.Single(promoted[1].Targets));
        var leaves = Leaves(tree).ToArray();
        Assert.Equal(leaves.Length, leaves.Select(leaf => leaf.Action.Id).Distinct().Count());
        Assert.DoesNotContain(leaves, leaf => leaf.Action.Id is "video.mute" or "text.txt.md");
        Assert.False(Assert.Single(leaves, leaf => leaf.Action.Id == "image.webp").Enabled);
        Assert.Equal("file", Assert.IsType<ActionMenuBranch>(tree[^1]).Id);
    }

    [Fact]
    public void Search_keeps_favorites_in_their_original_paths_and_unpin_restores_the_normal_tree()
    {
        using var dir = new TestDir();
        var png = Item(dir.Png("photo.png", 32, 24));
        var actions = ActionRegistry.Create(Make.Settings());
        var evidence = MenuContentEvidence.Inspect([png]);
        string[] pins = ["image.resize"];
        var normal = ActionMenuTree.BuildWithFavorites(actions, [png], evidence, pins);
        Assert.Contains(Leaves(Branch(normal, "favorites").Children), leaf => leaf.Action.Id == "image.resize");

        var searched = ActionMenuTree.BuildWithFavorites(actions, [png], evidence, pins, search: "make smaller");
        Assert.DoesNotContain(searched.OfType<ActionMenuBranch>(), branch => branch.Id == "favorites");
        Assert.Single(Leaves(Branch(searched, "resize").Children), leaf => leaf.Action.Id == "image.resize");

        var unpinned = ActionMenuTree.BuildWithFavorites(actions, [png], evidence, []);
        Assert.DoesNotContain(unpinned.OfType<ActionMenuBranch>(), branch => branch.Id == "favorites");
        Assert.Single(Leaves(Branch(unpinned, "resize").Children), leaf => leaf.Action.Id == "image.resize");
        Assert.Equal(png.Path, Assert.Single(Directory.EnumerateFiles(dir.Path)));
    }

    [Fact]
    public void Genuine_pdf_shows_pdf_categories_and_universal_file_once_last()
    {
        using var dir=new TestDir();var pdf=Pdf(dir,"report.pdf");var tree=Tree([pdf]);var ids=Leaves(tree).Select(l=>l.Action.Id).ToHashSet();
        Assert.Equal("extract",Assert.IsType<ActionMenuBranch>(tree[0]).Id);
        Assert.Equal("file",Assert.IsType<ActionMenuBranch>(tree[^1]).Id); Assert.Single(tree.OfType<ActionMenuSeparator>());
        Assert.Contains("doc.pdf.delete",ids); Assert.Contains("doc.pdf.encrypt",ids);Assert.DoesNotContain(ids,id=>id.StartsWith("image."));
        Assert.DoesNotContain("doc.pdf.merge",ids);Assert.All(Branch(tree,"protect").Children,node=>Assert.IsType<ActionMenuLeaf>(node));
        Assert.Equal(1,ids.Count(id=>id=="file.hash"));
    }
    [Fact]
    public void Png_variations_are_nested_and_search_keeps_resize_ancestor()
    {
        using var dir=new TestDir();var png=Item(dir.Png("image.png",32,24));var tree=Tree([png]);
        Assert.DoesNotContain(tree,node=>node is ActionMenuLeaf); Assert.Equal("convert",Assert.IsType<ActionMenuBranch>(tree[0]).Id);
        Assert.DoesNotContain(Leaves(tree),l=>l.Action.Id=="image.png");
        Assert.Contains(Leaves(Branch(tree,"resize").Children),l=>l.Action.Id=="image.fit1920");
        var filtered=Tree([png],"make smaller");Assert.Single(filtered);Assert.Equal("resize",Assert.IsType<ActionMenuBranch>(filtered[0]).Id);
        Assert.Contains(Leaves(filtered),l=>l.Action.Id=="image.resize");
    }
    [Fact]
    public void Upload_limit_search_keeps_the_applicable_fit_action_and_does_not_write()
    {
        using var dir = new TestDir();
        var png = Item(dir.Png("photo.png", 32, 24));
        var text = Item(dir.File("notes.txt", [0x68, 0x69, 0x0A]));
        var paths = Directory.EnumerateFiles(dir.Path).Order().ToArray();

        var leaf = Assert.Single(Leaves(Tree([png, text], "under 500 KB")));

        Assert.Equal("image.fit", leaf.Action.Id);
        Assert.Same(png, Assert.Single(leaf.Targets));
        Assert.Equal(paths, Directory.EnumerateFiles(dir.Path).Order().ToArray());
    }

    [Fact]
    public void Mixed_families_keep_exact_subsets_and_complete_batch_cardinality()
    {
        using var dir=new TestDir();var pdf=Pdf(dir,"a.pdf");var pdf2=Pdf(dir,"b.pdf");var png=Item(dir.Png("photo.png",20,20));
        var tree=Tree([pdf,pdf2,png]);Assert.Equal(2,Branch(tree,"family.pdf").TargetCount);Assert.Equal(1,Branch(tree,"family.images").TargetCount);
        Assert.All(Leaves(Branch(tree,"family.pdf").Children),l=>Assert.All(l.Targets,i=>Assert.Equal("pdf",i.Format)));
        Assert.Equal(2,Assert.Single(Leaves(tree),l=>l.Action.Id=="doc.pdf.merge").Targets.Count);
        Assert.DoesNotContain(Leaves(tree),l=>l.Action.Id=="image.compare");
        var ids=Leaves(tree).Select(l=>l.Action.Id).ToArray();Assert.Equal(ids.Length,ids.Distinct().Count());
    }
    [Fact]
    public void Unverified_binary_has_only_file_branch_without_leading_divider()
    {
        using var dir=new TestDir();var fake=Item(dir.File("fake.pdf",new byte[]{0,1,5,9,0}));var tree=Tree([fake]);
        Assert.Single(tree);Assert.Equal("file",Assert.IsType<ActionMenuBranch>(tree[0]).Id);Assert.All(Leaves(tree),l=>Assert.True(ActionMenuTree.IsUniversal(l.Action.Id)));
    }
    [Fact]
    public void Missing_tools_disable_existing_leaves_and_hidden_actions_are_omitted()
    {
        using var dir=new TestDir();var png=Item(dir.Png("photo.png",20,20));var tree=Tree([png],missing:new Dictionary<string,string>{{"image.webp","Needs FFmpeg"}},hidden:new HashSet<string>{"file.hash"});
        var leaf=Assert.Single(Leaves(Branch(tree,"convert").Children),l=>l.Action.Id=="image.webp");Assert.False(leaf.Enabled);Assert.Equal("Needs FFmpeg",leaf.UnavailableReason);
        Assert.DoesNotContain(Leaves(tree),l=>l.Action.Id=="file.hash");
    }
    [Fact]
    public void Builder_uses_frozen_evidence_without_rereading_deleted_source()
    {
        using var dir=new TestDir();var png=Item(dir.Png("original.png",20,20));var facts=MenuContentEvidence.Inspect([png]);File.Delete(png.Path);
        var tree=ActionMenuTree.Build(ActionRegistry.Create(Make.Settings()),[png],facts);
        Assert.Contains(Leaves(tree),l=>l.Action.Id=="image.resize");
    }
    [Fact]
    public void Checksum_verification_requires_text_evidence_even_under_universal_file_tools()
    {
        using var dir=new TestDir();var fake=Item(dir.File("binary.sha256",new byte[]{0,0,1,0,9}));
        Assert.DoesNotContain(Leaves(Tree([fake])),l=>l.Action.Id=="checksum.verify");
        var real=Item(dir.File("checks.sha256",new string('a',64)+"  original.txt\n"));
        Assert.Contains(Leaves(Tree([real])),l=>l.Action.Id=="checksum.verify");
    }

    [Fact]
    public void Plain_txt_exposes_native_markdown_in_convert()
    {
        using var dir = new TestDir();
        using var other = new TestDir();
        var txt = Item(dir.File("notes.txt", "# literal"u8.ToArray()));
        var md = Item(other.File("notes.md", "# formatted"u8.ToArray()));
        foreach (string id in new[] { "text.txt.md", "text.txt.html", "text.txt.pdf" })
        {
            Assert.Contains(Leaves(Branch(Tree([txt]), "convert").Children), leaf => leaf.Action.Id == id);
            Assert.DoesNotContain(Leaves(Tree([md])), leaf => leaf.Action.Id == id);
        }
    }

    [Fact]
    public void Csv_data_conversions_use_the_data_submenu_without_offering_tsv_only_actions()
    {
        using var dir = new TestDir();
        var csv = Item(dir.File("rows.csv", "name,id\nBumble,001\n"));
        var tree = Tree([csv]);
        var data = Branch(Branch(tree, "convert").Children, "data");
        var leaves = Leaves(data.Children).ToArray();
        Assert.Same(csv, Assert.Single(Assert.Single(leaves, l => l.Action.Id == "text.csv.jsonl").Targets));
        Assert.Contains(leaves, l => l.Action.Id == "text.csv.html");
        Assert.DoesNotContain(leaves, l => l.Action.Id == "text.tsv.xlsx");
    }
}
