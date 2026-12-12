using CtxDrop.Core;
using CtxDrop.Desktop;
namespace CtxDrop.Portable.Tests;
public sealed class PortableMenuTests
{
    [Fact]
    public void Evidence_and_tree_reject_fake_images_and_keep_universal_tools_last()
    {
        using var files=new Inputs();var png=files.Add("real.png",[137,80,78,71,13,10,26,10]);var fake=files.Add("fake.png",[0,6,0,8]);
        var registry=ActionRegistry.Create(new(){PluginDirectory=""});
        var facts=MenuContentEvidence.Inspect([png,fake]);
        var tree=ActionMenuTree.Build(registry,[png,fake],facts);
        Assert.Equal("file",Assert.IsType<ActionMenuBranch>(tree[^1]).Id);
        Assert.Single(tree.OfType<ActionMenuSeparator>());
        var images=Leaves(tree).Where(l=>l.Action.Id.StartsWith("image.")).ToArray();Assert.NotEmpty(images);
        Assert.All(images,l=>Assert.Equal(png.Path,Assert.Single(l.Targets).Path));
        Assert.DoesNotContain(images,l=>l.Action.Id=="image.png");
        var rejected=ActionMenuTree.Build(registry,[fake],facts);
        Assert.Equal("file",Assert.IsType<ActionMenuBranch>(Assert.Single(rejected)).Id);
    }
    [Fact]
    public void Search_keeps_categories_and_yields_exact_action_without_resolving_private_inputs()
    {
        using var files=new Inputs();var text=files.Add("notes.txt",System.Text.Encoding.UTF8.GetBytes("long\na\n"));
        var tree=ActionMenuTree.Build(ActionRegistry.Create(new(){PluginDirectory=""}),[text],MenuContentEvidence.Inspect([text]),search:"Sort lines by length");
        Assert.All(tree,n=>Assert.IsType<ActionMenuBranch>(n));Assert.Equal("text.lines.length",Assert.Single(Leaves(tree)).Action.Id);
        var action=new DropAction(){Id="custom.0",Title="Recovery fixture",Section=Sections.File};
        Assert.Equal("Recovery fixture: notes.txt",MainWindow.HumanProgress("custom.0: notes.txt",action));
        Assert.Equal("notes-custom.0.txt",MainWindow.HumanProgress("notes-custom.0.txt",action));
    }
    static IEnumerable<ActionMenuLeaf> Leaves(IEnumerable<ActionMenuNode> nodes)=>nodes.SelectMany(n=>n is ActionMenuLeaf leaf?[leaf]:n is ActionMenuBranch branch?Leaves(branch.Children):[]);
    sealed class Inputs:IDisposable
    {
        readonly string root=Path.Combine(Path.GetTempPath(),"ctxdrop-portable-menu-"+Guid.NewGuid().ToString("N"));
        public Inputs()=>Directory.CreateDirectory(root);
        public InputItem Add(string name,byte[] data){string path=Path.Combine(root,name);File.WriteAllBytes(path,data);var item=new InputItem(){Path=path,BaseDir=root,Size=data.Length};Detector.Classify(item);return item;}
        public void Dispose()=>Directory.Delete(root,true);
    }
}
