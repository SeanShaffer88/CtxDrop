using System.Text.Json.Nodes;
using CtxDrop.Core;
using CtxDrop.Desktop;

namespace CtxDrop.Portable.Tests;

public sealed class DesktopRecoveryTests
{
    [Fact]
    public void Selection_is_held_during_review_or_execution()
    {
        Assert.False(MainWindow.CanReceiveSelection(false,true));
        Assert.False(MainWindow.CanReceiveSelection(true,false));
        Assert.False(MainWindow.CanReceiveSelection(true,true));
        Assert.True(MainWindow.CanReceiveSelection(false,false));
    }
    [Fact]
    public void Reveal_accepts_completed_directory_outputs()
    {
        using var dir=new Fixture();
        var result=new JsonObject(){["outputs"]=new JsonArray(dir.Root)};
        Assert.Equal(dir.Root,MainWindow.FindFirstOutput(result));
    }
    [Fact]
    public void Prepared_run_freezes_expanded_files_and_retains_folder_origins()
    {
        using var dir=new Fixture();string folder=Path.Combine(dir.Root,"source");Directory.CreateDirectory(Path.Combine(folder,"nested"));
        string first=Path.Combine(folder,"nested","a.txt");File.WriteAllText(first,"original");
        var settings=new Settings(){PluginDirectory=""};var action=ActionRegistry.Create(settings).Single(a=>a.Id=="file.zip");
        var queued=DesktopRecovery.Prepare(action,[folder],new Dictionary<string,string>(),settings,Path.Combine(dir.Root,"output"));
        string later=Path.Combine(folder,"later.txt");File.WriteAllText(later,"later");
        Assert.Equal(first,Assert.Single(queued.Paths));Assert.DoesNotContain(later,queued.Paths);
        Assert.Equal(dir.Root,queued.Origins[first].BaseDirectory);Assert.Equal(folder,queued.Origins[first].Root);
        Assert.Equal(Path.Combine(dir.Root,"output"),queued.OutputDirectory);
    }
    [Fact]
    public void Resume_skips_complete_and_holds_uncertain_until_explicitly_chosen()
    {
        using var dir=new Fixture();string a=dir.File("a.txt"),b=dir.File("b.txt"),c=dir.File("c.txt");
        var pending=new PendingRun(){ActionId="text.lines.length",Paths=[a,b,c]};
        RunFileRecord FileRecord(string path,RunFileState state)
        {var f=InputFingerprint.Take(path);return new(){InputPath=path,InputSize=f.Size,InputWriteUtc=f.WriteUtc,State=state};}
        var history=new RunRecord(){Id=pending.Id,ActionId=pending.ActionId,Files=[FileRecord(a,RunFileState.Done),FileRecord(b,RunFileState.Uncertain),FileRecord(c,RunFileState.Failed)]};
        var preview=DesktopRecovery.Preview(pending,new(){PluginDirectory=""},[history]);
        Assert.True(preview.HasJournal);Assert.Equal([c],DesktopRecovery.Choose(preview,false));
        Assert.Equal([b,c],DesktopRecovery.Choose(preview,true));Assert.Equal(a,Assert.Single(preview.Plan!.Skipped));
        var resumed=DesktopRecovery.ForResume(preview);
        Assert.Equal([b,c],resumed.Paths);Assert.Equal([a,b,c],pending.Paths);
        var result=new JsonObject(){["results"]=new JsonArray(new JsonObject(){["status"]="done",["inputs"]=new JsonArray(c)})};
        Assert.Equal([b],DesktopRecovery.Remainder(resumed,result));
    }
    [Fact]
    public void Missing_history_requires_explicit_uncertain_retry()
    {
        using var dir=new Fixture();string a=dir.File("a.txt"),b=dir.File("b.txt");
        var pending=new PendingRun(){ActionId="text.lines.length",Paths=[a,b]};
        var preview=DesktopRecovery.Preview(pending,new(){PluginDirectory=""},[]);
        Assert.False(preview.HasJournal);Assert.Empty(DesktopRecovery.Choose(preview,false));
        Assert.Equal([a,b],DesktopRecovery.Choose(preview,true));
        Assert.Equal([a,b],DesktopRecovery.ForResume(preview).Paths);
    }
    [Fact]
    public void Completion_removes_only_known_done_files_and_keeps_canceled_and_held_files()
    {
        var pending=new PendingRun(){ActionId="text.lines.length",Paths=["a","b","c"]};
        var result=new JsonObject(){["results"]=new JsonArray(new JsonObject(){["status"]="done",["inputs"]=new JsonArray("a")},new JsonObject(){["status"]="canceled",["inputs"]=new JsonArray("b")})};
        Assert.Equal(["b","c"],DesktopRecovery.Remainder(pending,result));
        Assert.StartsWith("Cancelled.",MainWindow.DescribeResult(new(){["ok"]=false,["results"]=(JsonArray)result["results"]!.DeepClone()}));
    }
    [Fact]
    public void Private_input_actions_are_never_queued_for_resume()
    {
        var action=new DropAction(){Id="test.private",Title="Private",Section=Sections.File,Params=[new("password_file","Password file",ParamKind.Text,"",Sensitive:true)]};
        Assert.Throws<InvalidOperationException>(()=>DesktopRecovery.Prepare(action,[],new Dictionary<string,string>(),new()));
    }
    [Fact]
    public void Saved_run_roundtrip_preserves_output_and_origin_metadata()
    {
        using var dir=new Fixture();string file=dir.File("input.txt"),queue=Path.Combine(dir.Root,"queue.json");
        var pending=new PendingRun(){ActionId="text.lines.length",Paths=[file],OutputDirectory=Path.Combine(dir.Root,"out"),Origins=new(){{file,new(dir.Root,null)}}};
        Assert.True(PendingRuns.Save(pending,queue));var loaded=Assert.Single(PendingRuns.Load(queue));
        Assert.Equal(pending.OutputDirectory,loaded.OutputDirectory);Assert.Equal(dir.Root,loaded.Origins[file].BaseDirectory);
        Assert.True(PendingRuns.Remove(loaded.Id,queue));Assert.Empty(PendingRuns.Load(queue));Assert.True(System.IO.File.Exists(file));
    }
    sealed class Fixture:IDisposable
    {
        public string Root{get;}=Path.Combine(Path.GetTempPath(),"CtxDrop-recovery-"+Guid.NewGuid().ToString("N"));
        public Fixture()=>Directory.CreateDirectory(Root);
        public string File(string name){string path=Path.Combine(Root,name);System.IO.File.WriteAllText(path,"original");return path;}
        public void Dispose()=>Directory.Delete(Root,true);
    }
}
