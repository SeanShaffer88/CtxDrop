namespace CtxDrop.Tests;

public class ReconciliationTests
{
    static IEnumerable<ActionMenuLeaf> Leaves(IEnumerable<ActionMenuNode> nodes)=>nodes.SelectMany(n=>n is ActionMenuLeaf leaf?[leaf]:n is ActionMenuBranch branch?Leaves(branch.Children):[]);
    [Fact]
    public void Compatibility_ids_keep_execution_but_show_only_canonical_leaves()
    {
        using var dir=new TestDir();var text=Make.Item(dir.File("log.txt","one\ntwo"),dir.Path);
        var actions=ActionRegistry.Create(Make.Settings());var tree=ActionMenuTree.Build(actions,[text],MenuContentEvidence.Inspect([text]));
        Assert.Contains(Leaves(tree),l=>l.Action.Id=="text.filterlines");Assert.DoesNotContain(Leaves(tree),l=>l.Action.Id=="text.lines.filter");
        foreach(var id in new[]{"text.lines.filter","image.rotate180","image.flip.vertical"})
        {var alias=Assert.Single(actions,a=>a.Id==id);Assert.Equal(ActionPresentation.CanonicalId(id),alias.MenuAliasOf);Assert.NotNull(alias.Run);}
        var legacy=actions.Single(a=>a.Id=="text.lines.filter");Assert.Contains(legacy.Params,p=>p.Key=="result");Assert.Contains(legacy.Params,p=>p.Key=="ignorecase");
        Assert.EndsWith("_filter",legacy.PlannedOutput!(text,new Dictionary<string,string>{{"find","one"},{"result","keep"},{"ignorecase","true"},{"match","regex"}})!.Value.Stem);
        Assert.Contains(Leaves(ActionMenuTree.Build(actions,[text],MenuContentEvidence.Inspect([text]),search:"text.lines.filter")),l=>l.Action.Id=="text.filterlines");
        Assert.DoesNotContain(Leaves(ActionMenuTree.Build(actions,[text],MenuContentEvidence.Inspect([text]),hiddenIds:new HashSet<string>{"text.lines.filter"})),l=>l.Action.Id=="text.filterlines");
    }
    [Fact]
    public void Aliases_cannot_chain_cycle_or_reference_missing_actions()
    {
        DropAction A(string id,string? alias)=>new(){Id=id,Title=id,Section=Sections.Text,MenuAliasOf=alias};
        Assert.Throws<InvalidOperationException>(()=>ActionPresentation.Validate([A("a","missing")]));
        Assert.Throws<InvalidOperationException>(()=>ActionPresentation.Validate([A("a","b"),A("b","a")]));
        Assert.Throws<InvalidOperationException>(()=>ActionPresentation.Validate([A("a","b"),A("b","c"),A("c",null)]));
        ActionPresentation.Validate([A("a","b"),A("b",null)]);
    }
    [Fact]
    public void Poppler_readiness_is_per_executable_and_ocr_also_needs_tesseract()
    {
        var resolved=Enum.GetValues<Capability>().ToDictionary(c=>c,c=>(string?)null);resolved[Capability.Poppler]="pdftotext.exe";
        var actions=ActionRegistry.Create(Make.Settings());var snapshot=new CapabilityRegistry(resolved,new());
        var missing=ActionMenuTree.UnavailableReasons(actions,[],snapshot);Assert.Contains("pdfunite",missing["doc.pdf.merge"]);Assert.Contains("pdftoppm",missing["doc.pdf.ocr"]);Assert.Contains("Tesseract",missing["doc.pdf.ocr"]);
        snapshot=new(resolved,new(){{(Capability.Poppler,"pdfunite.exe"),"pdfunite"},{(Capability.Poppler,"pdftoppm.exe"),"pdftoppm"}});
        missing=ActionMenuTree.UnavailableReasons(actions,[],snapshot);Assert.DoesNotContain("doc.pdf.merge",missing.Keys);Assert.Contains("Tesseract",missing["doc.pdf.ocr"]);
        resolved[Capability.Tesseract]="tesseract";Assert.DoesNotContain("doc.pdf.ocr",ActionMenuTree.UnavailableReasons(actions,[],snapshot).Keys);
    }
    [Fact]
    public void Output_preview_is_bounded_cancellable_and_does_not_reserve_or_create()
    {
        using var dir=new TestDir();var planner=new OutputPlanner(Make.Settings());
        for(int i=1;i<=32;i++)dir.File(i==1?"clip.png":$"clip_{i}.png","");
        Assert.Null(planner.PreviewPath(dir.Path,new("clip",".png"),CancellationToken.None));
        Assert.Throws<OperationCanceledException>(()=>planner.PreviewPath(dir.Path,new("clip",".png"),new CancellationToken(true)));
        var item=Make.Item(dir.File("notes.txt","one"),dir.Path);var settings=Make.Settings();settings.OutputLocation="subfolder";settings.SubfolderName="not-created";
        var action=ActionRegistry.Create(settings).Single(a=>a.Id=="text.filterlines");
        var supplied=new Dictionary<string,string>{{"find","one"},{"filtermode","keep"},{"matchcase","false"},{"match","literal"}};
        Assert.NotNull(ActionOutputPreview.Describe(action,[item],settings,supplied,CancellationToken.None));
        Assert.False(Directory.Exists(Path.Combine(dir.Path,"not-created")));
        Assert.Null(ActionOutputPreview.Describe(action,[item],settings,new Dictionary<string,string>(),CancellationToken.None));
        Assert.Empty(Directory.GetDirectories(dir.Path));
    }
}
