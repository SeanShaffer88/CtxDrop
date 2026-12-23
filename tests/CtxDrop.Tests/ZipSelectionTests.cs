using System.IO.Compression;
using CtxDrop.Core;

namespace CtxDrop.Tests;

public sealed class ZipSelectionTests
{
    static byte[] Fixture(params (string Name, byte[] Bytes, int Attributes)[] entries)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen:true))
            foreach (var member in entries)
            {
                var entry = archive.CreateEntry(member.Name, CompressionLevel.NoCompression);
                entry.ExternalAttributes = member.Attributes;
                using var output = entry.Open(); output.Write(member.Bytes);
            }
        return stream.ToArray();
    }

    static Task<JobResult> Run(InputItem item, ZipSelection.Plan plan, CancellationToken ct = default) =>
        new JobRunner(1).RunAsync(ZipSelection.Action(plan), [item], Make.NoParams,
            Make.Settings().WithOutputDirectory(plan.Directory), new Tools(null), new Recorder(), ct,
            batchProgress:null, runId:null, allowOutputFallback:false);

    [Fact]
    public async Task Only_selected_members_are_committed_and_archive_and_existing_output_remain_unchanged()
    {
        using var d = new TestDir();
        byte[] bytes = Fixture(("nested/", [],0), ("nested/a.txt",[1,2,3],0), ("empty.txt",[],0), ("skip.txt",[9],0));
        string zip = d.File("a.zip",bytes), sentinel = d.File("a_selected/keep.txt","existing");
        var item = Make.Item(zip,d.Path);
        var snapshot = await ZipSelection.Inspect(item,default);
        Assert.Equal(4,snapshot.Entries.Length);
        Assert.Equal(2,Directory.GetFileSystemEntries(d.Path).Length);
        var plan = ZipSelection.Confirm(item,snapshot,[0,1,2],d.Path,Make.Settings());
        Assert.Equal(3,plan.Bytes); Assert.EndsWith("a_selected_2",plan.FinalPath);
        var result = await Run(item,plan);
        Assert.Equal(JobStatus.Done,result.Status);
        Assert.Equal(new byte[]{1,2,3},File.ReadAllBytes(Path.Combine(plan.FinalPath,"nested","a.txt")));
        Assert.Empty(File.ReadAllBytes(Path.Combine(plan.FinalPath,"empty.txt")));
        Assert.False(File.Exists(Path.Combine(plan.FinalPath,"skip.txt")));
        Assert.Equal("existing",File.ReadAllText(sentinel)); Assert.Equal(bytes,File.ReadAllBytes(zip));
        Assert.Empty(Directory.GetFileSystemEntries(d.Path,"*.partial*"));
    }

    [Fact]
    public async Task Empty_duplicate_directory_only_or_out_of_range_selection_and_bad_destination_are_refused_without_writes()
    {
        using var d = new TestDir(); string zip = d.File("a.zip",Fixture(("dir/",[],0),("file",[1],0)));
        var item = Make.Item(zip,d.Path); var snapshot = await ZipSelection.Inspect(item,default);
        foreach (int[] selection in new[]{Array.Empty<int>(),new[]{0},new[]{1,1},new[]{-1},new[]{2}})
            Assert.Throws<ToolException>(()=>ZipSelection.Confirm(item,snapshot,selection,d.Path,Make.Settings()));
        Assert.Throws<ToolException>(()=>ZipSelection.Confirm(item,snapshot,[1],Path.Combine(d.Path,"missing"),Make.Settings()));
        Assert.Throws<ToolException>(()=>ZipSelection.Confirm(item,snapshot,[1],@"\\invalid\share",Make.Settings()));
        Assert.Equal([zip],Directory.GetFileSystemEntries(d.Path));
    }

    [Fact]
    public async Task Changed_same_length_archive_is_not_extracted()
    {
        using var d = new TestDir(); string zip = d.File("a.zip",Fixture(("file",[1],0)));
        var item = Make.Item(zip,d.Path); var snapshot = await ZipSelection.Inspect(item,default);
        var plan = ZipSelection.Confirm(item,snapshot,[0],d.Path,Make.Settings());
        File.WriteAllBytes(zip,Fixture(("file",[2],0))); Assert.Equal(snapshot.Length,new FileInfo(zip).Length);
        Assert.Equal(JobStatus.Failed,(await Run(item,plan)).Status);
        Assert.Equal([zip],Directory.GetFileSystemEntries(d.Path));
    }

    [Fact]
    public async Task Late_output_collision_is_held_for_another_review()
    {
        using var d = new TestDir(); string zip = d.File("a.zip",Fixture(("file",[1],0)));
        var item = Make.Item(zip,d.Path); var snapshot = await ZipSelection.Inspect(item,default);
        var plan = ZipSelection.Confirm(item,snapshot,[0],d.Path,Make.Settings());
        Directory.CreateDirectory(plan.FinalPath); string sentinel = d.File("a_selected/keep","old");
        Assert.Equal(JobStatus.Failed,(await Run(item,plan)).Status);
        Assert.Equal("old",File.ReadAllText(sentinel)); Assert.Equal(2,Directory.GetFileSystemEntries(d.Path).Length);
    }

    [Fact]
    public async Task Replaced_destination_is_refused_even_when_new_name_is_identical()
    {
        using var d = new TestDir(); string zip=d.File("a.zip",Fixture(("file",[1],0)));
        string destination=Path.Combine(d.Path,"target"), old=Path.Combine(d.Path,"old-target");
        Directory.CreateDirectory(destination);
        var item=Make.Item(zip,d.Path); var snapshot=await ZipSelection.Inspect(item,default);
        var plan=ZipSelection.Confirm(item,snapshot,[0],destination,Make.Settings());
        Directory.Move(destination,old); Directory.CreateDirectory(destination);
        Assert.Equal(JobStatus.Failed,(await Run(item,plan)).Status);
        Assert.Empty(Directory.GetFileSystemEntries(destination)); Assert.Empty(Directory.GetFileSystemEntries(old));
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("file:stream")]
    [InlineData("CON.txt")]
    [InlineData("/absolute")]
    [InlineData("file/../escape")]
    public async Task Unsafe_names_are_not_browsable(string name)
    {
        using var d = new TestDir(); string zip = d.File("bad.zip",Fixture((name,[1],0)));
        await Assert.ThrowsAsync<ToolException>(()=>ZipSelection.Inspect(Make.Item(zip,d.Path),default));
        Assert.Equal([zip],Directory.GetFileSystemEntries(d.Path));
    }

    [Fact]
    public async Task Duplicate_case_collision_link_and_bomb_are_not_browsable()
    {
        using var d = new TestDir();
        foreach (var members in new[]{new[]{("name",new byte[]{1},0),("name",new byte[]{2},0)},new[]{("dir/a",new byte[]{1},0),("DIR/b",new byte[]{2},0)},new[]{("link",new byte[]{1},unchecked((int)0xA0000000))}})
        {
            string zip = d.File(Guid.NewGuid()+".zip",Fixture(members));
            await Assert.ThrowsAsync<ToolException>(()=>ZipSelection.Inspect(Make.Item(zip,d.Path),default));
        }
        string bomb=Path.Combine(d.Path,"bomb.zip");
        using(var zip=ZipFile.Open(bomb,ZipArchiveMode.Create)) using(var output=zip.CreateEntry("zeros",CompressionLevel.SmallestSize).Open()) output.Write(new byte[1024*1024]);
        await Assert.ThrowsAsync<ToolException>(()=>ZipSelection.Inspect(Make.Item(bomb,d.Path),default));
        Assert.Empty(Directory.GetDirectories(d.Path));
    }

    [Fact]
    public async Task Selected_payload_crc_failure_leaves_no_output_and_cancellation_is_safe()
    {
        using var d = new TestDir(); byte[] bytes=Fixture(("abc",[17,19,21],0));
        bytes[33]^=1; // three-byte name follows fixed 30-byte local header; first stored payload byte
        string zip=d.File("badcrc.zip",bytes); var item=Make.Item(zip,d.Path);
        var snapshot=await ZipSelection.Inspect(item,default); var plan=ZipSelection.Confirm(item,snapshot,[0],d.Path,Make.Settings());
        Assert.Equal(JobStatus.Failed,(await Run(item,plan)).Status);
        Assert.Equal(JobStatus.Canceled,(await Run(item,plan,new CancellationToken(true))).Status);
        Assert.Equal([zip],Directory.GetFileSystemEntries(d.Path)); Assert.Equal(bytes,File.ReadAllBytes(zip));
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("collision")]
    [InlineData("tamper")]
    public async Task Late_precommit_changes_do_not_publish(string scenario)
    {
        using var d=new TestDir(); string zip=d.File("a.zip",Fixture(("file",[1],0)));
        var item=Make.Item(zip,d.Path); var snapshot=await ZipSelection.Inspect(item,default);
        var plan=ZipSelection.Confirm(item,snapshot,[0],d.Path,Make.Settings());
        using var abort=new CancellationTokenSource();
        var action=new DropAction { Id=ZipSelection.ActionId, Title="Synthetic ZIP precommit", Section=Sections.Archive,
            Params=[ZipSelection.PrivateSelection], Accepts=ZipToUstar.Accepts,
            Run=async (context,ct)=>
            {
                await ZipSelection.Extract(context,plan,ct);
                var stage=Assert.Single(context.Targets); var verify=stage.ReviewedPreCommit!;
                Assert.True(WatchFiles.IsOperationTemporary(stage.TempPath));
                Assert.False(WatchFiles.IsOperationTemporary(stage.FinalPath));
                stage.ReviewedPreCommit=async token=>
                {
                    if(scenario=="tamper") File.WriteAllBytes(Path.Combine(stage.TempPath,"file"),[2]);
                    await verify(token);
                    if(scenario=="cancel") abort.Cancel();
                    if(scenario=="collision") Directory.CreateDirectory(plan.FinalPath);
                };
            }};
        var result=await new JobRunner(1).RunAsync(action,[item],Make.NoParams,Make.Settings().WithOutputDirectory(plan.Directory),new Tools(null),new Recorder(),abort.Token,
            batchProgress:null,runId:null,allowOutputFallback:false);
        Assert.Equal(scenario=="cancel"?JobStatus.Canceled:JobStatus.Failed,result.Status);
        if(scenario=="collision") Assert.Empty(Directory.GetFileSystemEntries(plan.FinalPath));
        else Assert.False(Directory.Exists(plan.FinalPath));
        Assert.Empty(Directory.GetFileSystemEntries(d.Path,"*.partial*"));
    }

    [Theory]
    [InlineData(96, 1024, 720, 760, 565)]
    [InlineData(120, 1024, 708, 950, 696)]
    [InlineData(144, 1920, 1008, 1140, 848)]
    [InlineData(144, 1024, 708, 1012, 696)]
    public void Dialog_physical_size_scales_and_fits_working_area(int dpi, int workWidth, int workHeight, int width, int height)
    {
        Assert.Equal(new Size(width,height), CtxDrop.UI.ZipSelectionDialog.PreferredWindowSize(dpi,new Size(workWidth,workHeight)));
    }

    [Fact]
    public void Selection_is_ui_only_and_private_for_recovery()
    {
        var settings=Make.Settings(); var action=ActionRegistry.Create(settings).Single(a=>a.Id==ZipSelection.ActionId);
        Assert.Null(action.Run); Assert.True(SensitiveParameters.HasSensitiveParameters(action));
        Assert.DoesNotContain(Automation.RunnableActions(settings),a=>a.Id==ZipSelection.ActionId);
        using var d=new TestDir(); string path=Path.Combine(d.Path,"pending.json");
        Assert.False(PendingRuns.Save(new(){ActionId=action.Id,Paths=["synthetic.zip"],Parameters=new()},path));
        Assert.False(File.Exists(path));
    }
}
