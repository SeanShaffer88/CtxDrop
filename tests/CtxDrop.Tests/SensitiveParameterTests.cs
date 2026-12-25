using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CtxDrop.Tests;

public sealed class SensitiveParameterTests
{
    const string Canary = "PRIVATE_CANARY_7e37f1bb";
    static DropAction Action(Func<JobContext,CancellationToken,Task>? run=null) => new()
    {
        Id="test.private."+Guid.NewGuid().ToString("N"),Title="Private test",Section=Sections.File,
        Params=[new("password_file","Password file",ParamKind.Text,"",Sensitive:true),new("mode","Mode",ParamKind.Text,"safe")],
        Run=run??((_,_)=>Task.CompletedTask),MayTouchInputs=true,
    };
    [Fact]
    public void Old_constructor_and_deconstruction_remain_binary_compatible()
    {
        Type[] original=[typeof(string),typeof(string),typeof(ParamKind),typeof(string),typeof(double),typeof(double),typeof(string[]),typeof(bool),typeof(string),typeof(string[])];
        Assert.NotNull(typeof(ParamDef).GetConstructor(original));
        var p=new ParamDef("x","X",ParamKind.Text,"",0,0,null,false,null,null);
        p.Deconstruct(out _,out _,out _,out _,out _,out _,out _,out _,out _,out _);
        Assert.False(p.Sensitive);
    }
    [Fact]
    public void Settings_presets_history_and_pending_queue_never_store_private_values()
    {
        using var dir=new TestDir();var action=Action();SensitiveParameters.Register(action);
        var values=new Dictionary<string,string>{{"password_file",Canary},{"mode","safe"}};
        var settings=new Settings();settings.LastParams[action.Id]=new(values);
        settings.ParameterPresets[action.Id]=[new(){Name="Safe preset",Values=new(values)}];
        var config=Path.Combine(dir.Path,"config.json");Assert.True(SettingsStore.TrySave(settings,config));
        Assert.DoesNotContain(Canary,File.ReadAllText(config));Assert.Equal("safe",settings.LastParams[action.Id]["mode"]);
        Assert.DoesNotContain("password_file",settings.ParameterPresets[action.Id][0].Values.Keys);
        var input=Make.Item(dir.File("input.txt","original"),dir.Path);
        var history=Path.Combine(dir.Path,"history.json");RunHistory.JobStarted("private",action,values,null,[input],history);
        Assert.DoesNotContain(Canary,File.ReadAllText(history));
        var queue=Path.Combine(dir.Path,"queue.json");
        Assert.False(PendingRuns.Save(new(){ActionId=action.Id,Paths=[input.Path],Parameters=values},queue));Assert.False(File.Exists(queue));
    }
    [Fact]
    public void Private_values_require_reentry_and_never_appear_in_action_metadata_or_returned_parameters()
    {
        var action=Action();
        Assert.Throws<AutomationException>(()=>Automation.ResolveParams(action,new Dictionary<string,string>()));
        var values=Automation.ResolveParams(action,new Dictionary<string,string>{{"password_file",Canary}});
        Assert.Equal(Canary,values["password_file"]);
        Assert.Equal(SensitiveParameters.Redacted,SensitiveParameters.ForDisplay(action,values)["password_file"]);
        var describe=typeof(Automation).GetMethod("ActionJson",BindingFlags.NonPublic|BindingFlags.Static)!;
        var metadata=(JsonObject)describe.Invoke(null,[action])!;
        Assert.True(metadata["params"]![0]!["sensitive"]!.GetValue<bool>());
        Assert.DoesNotContain(Canary,metadata.ToJsonString());
    }
    [Fact]
    public async Task Runner_gets_actual_private_file_but_errors_logs_and_backup_notes_are_redacted()
    {
        using var dir=new TestDir();string secretFile=dir.File("private.key",Canary+"\r\n");
        string input=dir.File("input.txt","original");bool received=false;
        var action=Action((c,_)=>
        {
            received=c.Str("password_file")==secretFile;
            using(var secret=SensitiveParameters.ReadUtf8File(c.Str("password_file")))
            {Assert.Equal(Canary,secret.Value);Log.Info("Private content: "+secret.Value);}
            // Even after the value wrapper is disposed, the owning run still redacts its failure diagnostics.
            throw new ToolException("Private engine failure: "+Canary+" "+secretFile);
        });
        var settings=Make.Settings();settings.BackupDirectory=Path.Combine(dir.Path,"backups");
        var log=Path.Combine(dir.Path,"run.log");var before=Log.PathOverrideForTests.Value;Log.PathOverrideForTests.Value=log;
        try
        {
            var result=await new JobRunner(1).RunAsync(action,[Make.Item(input,dir.Path)],new Dictionary<string,string>{{"password_file",secretFile}},settings,new(null),new Recorder(),CancellationToken.None);
            Assert.True(received);Assert.Equal(JobStatus.Failed,result.Status);
            Assert.DoesNotContain(Canary,result.Message);Assert.DoesNotContain(secretFile,result.Message);
            Assert.DoesNotContain(Canary,File.ReadAllText(log));Assert.DoesNotContain(secretFile,File.ReadAllText(log));
            foreach (var batch in Directory.EnumerateFiles(settings.BackupDirectory,"batch.json",SearchOption.AllDirectories))
            {Assert.DoesNotContain(Canary,File.ReadAllText(batch));Assert.DoesNotContain(secretFile,File.ReadAllText(batch));}
            Assert.Equal("original",File.ReadAllText(input));
        }
        finally {Log.PathOverrideForTests.Value=before;}
    }
    [Fact]
    public void Diagnostics_log_redacts_escaped_and_incomplete_quoted_credentials()
    {
        using var dir = new TestDir();
        string log = Path.Combine(dir.Path, "quoted-credentials.log");
        string? previous = Log.PathOverrideForTests.Value;
        Log.PathOverrideForTests.Value = log;
        try
        {
            Log.Info("password=\"before\\\"SYNTHETIC_LOG_SUFFIX_A\" next=ok");
            Log.Error("{\"Authorization\":\"Bearer before SYNTHETIC_LOG_SUFFIX_B");
            string text = File.ReadAllText(log);
            Assert.Contains("password=\"[REDACTED]\" next=ok", text);
            Assert.Contains("{\"Authorization\":\"[REDACTED]\"", text);
            Assert.DoesNotContain("SYNTHETIC_LOG_SUFFIX_", text);
        }
        finally { Log.PathOverrideForTests.Value = previous; }
    }
    [Fact]
    public void Private_file_is_strict_bounded_and_preserves_spaces()
    {
        using var dir=new TestDir();
        using(var secret=SensitiveParameters.ReadUtf8File(dir.File("valid.key","  spaced value  \r\n")))Assert.Equal("  spaced value  ",secret.Value);
        foreach(var bytes in new[]{new byte[4097],new byte[]{0xff,0xff},System.Text.Encoding.UTF8.GetBytes("two\nlines"),new byte[]{0}})
        {
            var file=dir.File(Guid.NewGuid()+".key",bytes);
            var failure=Assert.Throws<ToolException>(()=>SensitiveParameters.ReadUtf8File(file));Assert.DoesNotContain(file,failure.Message);
        }
        Assert.Throws<ToolException>(()=>SensitiveParameters.ReadUtf8File("relative.key"));
    }
    [Fact]
    public async Task Parallel_run_scopes_do_not_share_values()
    {
        async Task<string> Run(string value)
        {
            var action=Action();using var scope=SensitiveParameters.BeginRun(action,new Dictionary<string,string>{{"password_file",value}});
            await Task.Yield();return SensitiveParameters.Redact("a="+Canary+" b=OTHER_PRIVATE_CANARY");
        }
        var results=await Task.WhenAll(Task.Run(()=>Run(Canary)),Task.Run(()=>Run("OTHER_PRIVATE_CANARY")));
        Assert.DoesNotContain(Canary,results[0]);Assert.Contains("OTHER_PRIVATE_CANARY",results[0]);
        Assert.Contains(Canary,results[1]);Assert.DoesNotContain("OTHER_PRIVATE_CANARY",results[1]);
    }
    [Fact]
    public async Task A_preflight_refusal_releases_capacity_for_the_next_job()
    {
        using var dir=new TestDir();var input=Make.Item(dir.File("input.txt","original"),dir.Path);var runner=new JobRunner(1);
        var unavailable=new DropAction(){Id="test.missing",Title="Missing tool",Section=Sections.File,NeedsFfmpeg=_=>true,Run=(_,_)=>Task.CompletedTask};
        var first=await runner.RunAsync(unavailable,[input],Make.NoParams,Make.Settings(),new(null),new Recorder(),CancellationToken.None);
        Assert.Equal(JobStatus.Failed,first.Status);
        var valid=new DropAction(){Id="test.next",Title="Next action",Section=Sections.File,Run=(_,_)=>Task.CompletedTask};
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var next=await runner.RunAsync(valid,[input],Make.NoParams,Make.Settings(),new(null),new Recorder(),timeout.Token);
        Assert.Equal(JobStatus.Done,next.Status);
    }
}
