using System.Text.Json.Nodes;
using Avalonia.Media;
using CtxDrop.Core;
using CtxDrop.Domain;
using CtxDrop.Desktop;
namespace CtxDrop.Portable.Tests;
public sealed class PortableRuntimeTests
{
    [Fact]
    public void Runtime_has_no_Windows_graphics_or_forms_dependencies()
    {
        var assembly=typeof(Cli).Assembly;
        Assert.Equal("CtxDrop",assembly.GetName().Name);
        Assert.DoesNotContain(assembly.GetReferencedAssemblies(),a=>a.Name is "System.Windows.Forms" or "System.Drawing.Common");
    }
    [Fact]
    public void Registry_keeps_portable_image_actions_and_reports_their_Ffmpeg_requirement()
    {
        var actions=ActionRegistry.Create(new(){PluginDirectory=""});
        var image=new InputItem(){Path="sample.png",BaseDir=".",Kind=FileKind.Image,Format="png",Size=10};
        Assert.False(image.GdiDecodable);
        foreach(string id in new[]{"image.png","image.half","image.gray","image.invert"})
        {
            var action=Assert.Single(actions,a=>a.Id==id);
            Assert.True(action.NeedsFfmpeg(image));
        }
        Assert.Contains(actions,a=>a.Id=="text.lines.length");
    }
    [Fact]
    public void Webp_quality_preserves_the_portable_default_and_accepts_zero()
    {
        var action = ActionRegistry.Create(new Settings { PluginDirectory = "", JpegQuality = 74 })
            .Single(a => a.Id == "image.webp");
        Assert.Equal("74", Automation.ResolveParams(action, new Dictionary<string, string>())["quality"]);
        Assert.Equal("0", Automation.ResolveParams(action, new Dictionary<string, string> { ["quality"] = "0" })["quality"]);
        Assert.Equal("74", Assert.Single(action.Params).Default);
    }
    [Theory]
    [InlineData("#000000",true)]
    [InlineData("#FFFFFF",false)]
    [InlineData("#2459A6",true)]
    [InlineData("#FFFF00",false)]
    public void Accent_foreground_uses_higher_contrast(string hex,bool white)=>
        Assert.Equal(white?Colors.White:Colors.Black,DesktopAppearance.OnAccent(Color.Parse(hex)));
    [Fact]
    public void Placement_keeps_negative_monitor_origin_and_clamps_to_current_dpi()
    {
        var saved=new WindowPlacement(-1800,100,900,700,1,false);
        var restored=WindowPlacementRules.Restore(saved,[new(-1920,0,1920,1080,1.5),new(0,0,1920,1080,1)])!;
        Assert.True(restored.X<0);Assert.InRange(restored.X,-1920,-1350);
        Assert.InRange(restored.Width,600,1280);Assert.InRange(restored.Height,480,720);
    }
    [Fact]
    public void Placement_recovers_removed_monitor_and_rejects_invalid_dimensions()
    {
        var recovered=WindowPlacementRules.Restore(new(5000,5000,900,700,2,true),[new(0,0,1280,720,1)])!;
        Assert.InRange(recovered.X,0,380);Assert.InRange(recovered.Y,0,20);Assert.True(recovered.Maximized);
        Assert.Null(WindowPlacementRules.Restore(new(0,0,double.NaN,700,1,false),[new(0,0,1280,720,1)]));
    }
    [Fact]
    public void System_theme_is_fresh_default_and_saved_graphite_remains_explicit()
    {
        var fresh=new Settings();fresh.Normalize();Assert.Equal("system",fresh.Theme);Assert.Equal("system",fresh.TileTheme);Assert.Equal("",fresh.Accent);
        var saved=new Settings(){TileTheme="graphite",Theme="dark",Accent="#12AB34"};saved.Normalize();
        Assert.Equal("graphite",saved.TileTheme);Assert.Equal("dark",saved.Theme);Assert.Equal("#12AB34",saved.Accent);
    }
    [Fact]
    public void Case_distinct_paths_are_retained_on_case_sensitive_platforms()
    {
        if(OperatingSystem.IsWindows())return;
        string root=Path.Combine(Path.GetTempPath(),"CtxDrop-portable-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try{File.WriteAllText(Path.Combine(root,"test.txt"),"a");File.WriteAllText(Path.Combine(root,"TEST.txt"),"b");var result=PathIngest.Ingest([Path.Combine(root,"test.txt"),Path.Combine(root,"TEST.txt")],10);Assert.Equal(2,result.Items.Count);}
        finally{Directory.Delete(root,true);}
    }
    [Fact]
    public async Task NonWindows_pinned_download_is_refused_before_network_or_writes()
    {
        if(OperatingSystem.IsWindows())return;
        string dest=Path.Combine(Path.GetTempPath(),"CtxDrop-never-created-"+Guid.NewGuid().ToString("N"));
        var error=await Assert.ThrowsAsync<ToolException>(()=>FfmpegInstaller.InstallAsync(FfmpegInstaller.Pinned,null,CancellationToken.None,toolsDir:dest));
        Assert.Contains("for Windows",error.Message);Assert.False(Directory.Exists(dest));
    }
    #pragma warning disable xUnit1031 // The named mutex lease must be acquired and released on one thread.
    [Fact]
    public void Single_instance_forwards_bounded_paths_through_current_user_pipe()
    {
        // Named mutex ownership stays on this thread; async pipe operations are completed synchronously here.
        using var first=new DesktopInstance();Assert.True(first.IsPrimary);
        using var signal=new ManualResetEventSlim();string[]? received=null;
        first.Start(paths=>{received=paths;signal.Set();});
        using(var second=new DesktopInstance()) {Assert.False(second.IsPrimary);second.ForwardAsync([Path.GetFullPath("sample.txt")],CancellationToken.None).GetAwaiter().GetResult();}
        Assert.True(signal.Wait(TimeSpan.FromSeconds(5)));Assert.Single(received!);
        Assert.Throws<ArgumentException>(()=>first.ForwardAsync(new string[257],CancellationToken.None).GetAwaiter().GetResult());
    }
    #pragma warning restore xUnit1031
}
