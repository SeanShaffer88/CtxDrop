using CtxDrop.Platform;
using Microsoft.Win32.SafeHandles;
using System.Security.Cryptography;
namespace CtxDrop.Tests;

public class FileManagementTests
{
    sealed class Platform : IFileManagementPlatform
    {
        readonly WindowsFileManagementPlatform native=new();
        public bool CanTrash { get;set; }=true;
        public bool ForceCopy,FailIdentityAfterCommit,CancelAfterCopyCommit,ReplacePartialBeforeCommit,FailPartialCleanup;
        public string? PreservedPartial;
        public bool AddNamedStreamAfterCopyCommit, RefuseRenameWithoutCrossDevice;
        string? sourceStage;
        public int Renames,TrashCalls;public CancellationTokenSource? Cancellation;
        bool copyRejected,failNext;
        public FileIdentity Identity(SafeFileHandle handle){if(failNext){failNext=false;throw new IOException("Injected final identity failure.");}return native.Identity(handle);}
        public void RenameNoOverwrite(string source,string destination)
        {
            Renames++;
            if(ForceCopy&&!copyRejected&&Renames==2){copyRejected=true;throw new IOException("Injected cross-device rename refusal.",new System.ComponentModel.Win32Exception(17));}
            if(RefuseRenameWithoutCrossDevice&&Renames==2)throw new IOException("Injected access denial.",new System.ComponentModel.Win32Exception(5));
            if((ReplacePartialBeforeCommit||FailPartialCleanup)&&Renames==3)
            {
                PreservedPartial=source;
                if(ReplacePartialBeforeCommit){File.Move(source,source+".original");File.WriteAllText(source,"foreign replacement");}
                throw new IOException("Injected pre-commit failure.");
            }
            native.RenameNoOverwrite(source,destination);
            if(Renames==1)sourceStage=destination;
            if(AddNamedStreamAfterCopyCommit&&Renames==3)
                File.WriteAllText(sourceStage + ":ctxdrop-synthetic", "late stream");
            if(FailIdentityAfterCommit&&Renames==2)failNext=true;
            if(CancelAfterCopyCommit&&Renames==3)Cancellation!.Cancel();
        }
        public Task TrashAsync(ManagedFileSnapshot file,CancellationToken ct){TrashCalls++;return Task.CompletedTask;}
        public void RemoveMovedSource(string path,FileIdentity expected){if(FailPartialCleanup&&path==PreservedPartial)throw new IOException("Injected cleanup failure.");native.RemoveMovedSource(path,expected);}
    }
    [Fact]
    public void Capture_rejects_duplicate_selection_and_detects_same_metadata_path_rebinding()
    {
        using var dir=new TestDir();var platform=new Platform();string source=dir.File("source.txt","same bytes");
        Assert.NotEmpty(FileManagement.Capture([source,source],platform).Problems);
        var snapshot=FileManagement.Capture([source],platform);var timestamp=File.GetLastWriteTimeUtc(source);
        File.Move(source,Path.Combine(dir.Path,"old.txt"));File.WriteAllText(source,"same bytes");File.SetLastWriteTimeUtc(source,timestamp);
        Assert.NotEmpty(FileManagement.Validate(snapshot,platform));
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Move_commits_verified_copy_or_rename_before_removing_source(bool forceCopy)
    {
        using var dir=new TestDir();string source=dir.File("source.txt","owned content");string destination=Path.Combine(dir.Path,"destination");Directory.CreateDirectory(destination);
        var timestamp=new DateTime(2021,3,4,5,6,7,DateTimeKind.Utc);File.SetLastWriteTimeUtc(source,timestamp);
        var platform=new Platform{ForceCopy=forceCopy};var snapshot=FileManagement.Capture([source],platform);
        var ledger=await FileManagement.MoveAsync(snapshot,destination,platform);var result=Assert.Single(ledger.Results);
        Assert.Equal(FileManagementStatus.Moved,result.Status);Assert.False(File.Exists(source));Assert.Equal("owned content",File.ReadAllText(Path.Combine(destination,"source.txt")));
        Assert.Equal(timestamp,File.GetLastWriteTimeUtc(Path.Combine(destination,"source.txt")));
        Assert.Empty(Directory.GetFiles(dir.Path,"*.partial",SearchOption.AllDirectories));
    }
    [Fact]
    public async Task An_unrelated_rename_error_never_switches_to_copy_then_delete()
    {
        using var dir=new TestDir();string source=dir.File("source.txt","plain data");string destination=Path.Combine(dir.Path,"destination");Directory.CreateDirectory(destination);
        var platform=new Platform{RefuseRenameWithoutCrossDevice=true};
        var result=Assert.Single((await FileManagement.MoveAsync(FileManagement.Capture([source],platform),destination,platform)).Results);
        Assert.Equal(FileManagementStatus.Failed,result.Status);Assert.Null(result.Destination);Assert.Equal("plain data",File.ReadAllText(source));
        Assert.Empty(Directory.EnumerateFiles(destination));Assert.Empty(Directory.EnumerateFiles(dir.Path,"*.partial"));
    }

    [Fact]
    public async Task Copy_fallback_refuses_a_named_stream_and_restores_the_source()
    {
        using var dir=new TestDir();string source=dir.File("source.txt","plain data");string destination=Path.Combine(dir.Path,"destination");Directory.CreateDirectory(destination);
        File.WriteAllText(source+":ctxdrop-synthetic","keep this stream");
        var platform=new Platform{ForceCopy=true};
        var result=Assert.Single((await FileManagement.MoveAsync(FileManagement.Capture([source],platform),destination,platform)).Results);
        Assert.Equal(FileManagementStatus.Failed,result.Status);Assert.Null(result.Destination);Assert.Null(result.PreservedStage);
        Assert.Contains("extra data streams",result.Message);Assert.Equal("plain data",File.ReadAllText(source));
        Assert.Equal("keep this stream",File.ReadAllText(source+":ctxdrop-synthetic"));
        Assert.Empty(Directory.EnumerateFiles(destination));Assert.Empty(Directory.EnumerateFiles(dir.Path,"*.partial"));
    }

    [Fact]
    public async Task A_late_named_stream_keeps_the_original_after_cross_volume_copy_commit()
    {
        using var dir=new TestDir();string source=dir.File("source.txt","plain data");string destination=Path.Combine(dir.Path,"destination");Directory.CreateDirectory(destination);
        var platform=new Platform{ForceCopy=true,AddNamedStreamAfterCopyCommit=true};
        var result=Assert.Single((await FileManagement.MoveAsync(FileManagement.Capture([source],platform),destination,platform)).Results);
        Assert.Equal(FileManagementStatus.Partial,result.Status);Assert.NotNull(result.Destination);Assert.Null(result.PreservedStage);
        Assert.Contains("extra data streams",result.Message);Assert.Equal("plain data",File.ReadAllText(source));
        Assert.Equal("plain data",File.ReadAllText(result.Destination));
        Assert.Equal("late stream",File.ReadAllText(source+":ctxdrop-synthetic"));
        Assert.Empty(Directory.EnumerateFiles(dir.Path,"*.partial"));
    }

    [Fact]
    public async Task All_collisions_and_same_folder_are_refused_before_any_source_moves()
    {
        using var dir=new TestDir();string first=dir.File("first.txt","first"),second=dir.File("second.txt","second");
        string destination=Path.Combine(dir.Path,"destination");Directory.CreateDirectory(destination);File.WriteAllText(Path.Combine(destination,"second.txt"),"keep");
        var platform=new Platform();var snapshot=FileManagement.Capture([first,second],platform);
        await Assert.ThrowsAsync<IOException>(()=>FileManagement.MoveAsync(snapshot,destination,platform));
        await Assert.ThrowsAsync<ArgumentException>(()=>FileManagement.MoveAsync(snapshot,dir.Path,platform));
        Assert.Equal(0,platform.Renames);Assert.True(File.Exists(first));Assert.True(File.Exists(second));Assert.Equal("keep",File.ReadAllText(Path.Combine(destination,"second.txt")));
    }
    [Fact]
    public async Task Post_rename_verification_failure_reports_actual_destination_not_a_ghost_stage()
    {
        using var dir=new TestDir();string source=dir.File("source.txt","owned");string destination=Path.Combine(dir.Path,"destination");Directory.CreateDirectory(destination);
        var platform=new Platform{FailIdentityAfterCommit=true};var snapshot=FileManagement.Capture([source],platform);
        var result=Assert.Single((await FileManagement.MoveAsync(snapshot,destination,platform)).Results);
        Assert.Equal(FileManagementStatus.Partial,result.Status);Assert.Equal(Path.Combine(destination,"source.txt"),result.Destination);Assert.True(File.Exists(result.Destination));Assert.Null(result.PreservedStage);
    }
    [Fact]
    public async Task Cancellation_during_destination_verification_retains_original_and_reports_existing_copy()
    {
        using var dir=new TestDir();string source=dir.File("source.txt",new string('x',70000));string destination=Path.Combine(dir.Path,"destination");Directory.CreateDirectory(destination);
        using var cancellation=new CancellationTokenSource();var platform=new Platform{ForceCopy=true,CancelAfterCopyCommit=true,Cancellation=cancellation};var snapshot=FileManagement.Capture([source],platform);
        var result=Assert.Single((await FileManagement.MoveAsync(snapshot,destination,platform,cancellation.Token)).Results);
        Assert.Equal(FileManagementStatus.Partial,result.Status);Assert.True(File.Exists(source));Assert.True(File.Exists(result.Destination));Assert.Null(result.PreservedStage);
        Assert.Equal(SHA256.HashData(File.ReadAllBytes(source)),SHA256.HashData(File.ReadAllBytes(result.Destination!)));
    }
    [Fact]
    public async Task A_protected_source_or_destination_refuses_the_whole_move_or_trash_selection()
    {
        using var dir = new TestDir();
        string normal = dir.File("normal.txt", "normal");
        string protectedInput = dir.File(@"Guarded\keep.txt", "keep");
        string destination = Directory.CreateDirectory(Path.Combine(dir.Path, "Elsewhere")).FullName;
        var policy = new MutationPathPolicy([Path.GetDirectoryName(protectedInput)!]);
        var platform = new Platform();
        var mixed = FileManagement.Capture([normal, protectedInput], platform);
        Assert.Empty(mixed.Problems);
        Assert.Equal(2, mixed.Files.Count);
        var single = FileManagement.Capture([normal], platform);

        var move = await Assert.ThrowsAsync<IOException>(() => FileManagement.MoveAsync(mixed, destination, platform, policy));
        Assert.Contains("protected", move.Message);
        var trash = await Assert.ThrowsAsync<IOException>(() => FileManagement.TrashAsync(mixed, platform, policy));
        Assert.Equal(move.Message, trash.Message);
        var into = await Assert.ThrowsAsync<IOException>(() => FileManagement.MoveAsync(single,
            Path.GetDirectoryName(protectedInput)!, platform, policy));
        Assert.Equal(move.Message, into.Message);
        Assert.Equal(0, platform.Renames);
        Assert.Equal(0, platform.TrashCalls);
        Assert.Equal("keep", File.ReadAllText(protectedInput));
        Assert.Equal("normal", File.ReadAllText(normal));
        Assert.Empty(Directory.EnumerateFileSystemEntries(destination));
        Assert.Empty(Directory.EnumerateFiles(dir.Path, "*.partial", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Unavailable_trash_never_calls_any_delete_adapter()
    {
        using var dir=new TestDir();string source=dir.File("source.txt","keep");var platform=new Platform{CanTrash=false};var snapshot=FileManagement.Capture([source],platform);
        await Assert.ThrowsAsync<PlatformNotSupportedException>(()=>FileManagement.TrashAsync(snapshot,platform));Assert.Equal(0,platform.TrashCalls);Assert.True(File.Exists(source));
    }
    [Fact]
    public async Task Properties_hashes_use_one_pass_and_source_identity_checks()
    {
        using var dir=new TestDir();string source=dir.File("abc.txt","abc");var platform=new Platform();var file=Assert.Single(FileManagement.Capture([source],platform).Files);
        var hashes=await FileManagement.HashesAsync(file,platform);
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",hashes["sha256"]);Assert.Equal("352441c2",hashes["crc32"]);Assert.Equal(5,hashes.Count);
        File.AppendAllText(source,"changed");await Assert.ThrowsAsync<IOException>(()=>FileManagement.HashesAsync(file,platform));
    }
    [Fact]
    public async Task Bounded_hash_stream_refuses_growth_beyond_snapshot_size()
    {
        using var stream=new MemoryStream(new byte[100]);
        await Assert.ThrowsAsync<IOException>(()=>FileTools.HashStreamAsync(stream,["sha256"],null,CancellationToken.None,99));
    }
    [Theory]
    [InlineData(".ctxdrop-0123456789abcdef0123456789abcdef.partial")]
    [InlineData("report.ctxdrop-abcdef.partial.txt")]
    public void Source_stages_and_destination_partials_are_watch_filtered(string path)=>Assert.True(WatchFiles.IsOperationTemporary(path));
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Failed_partial_cleanup_reports_its_exact_path_and_preserves_replacements(bool replace)
    {
        using var dir=new TestDir();string source=dir.File("source.txt","owned");string destination=Path.Combine(dir.Path,"destination");Directory.CreateDirectory(destination);
        var platform=new Platform{ForceCopy=true,ReplacePartialBeforeCommit=replace,FailPartialCleanup=!replace};
        var result=Assert.Single((await FileManagement.MoveAsync(FileManagement.Capture([source],platform),destination,platform)).Results);
        Assert.Equal(FileManagementStatus.Failed,result.Status);Assert.True(File.Exists(source));Assert.NotNull(platform.PreservedPartial);
        Assert.Contains("Injected pre-commit failure.",result.Message);Assert.Contains("Preserved destination partial: "+platform.PreservedPartial,result.Message);
        Assert.Equal(replace?"foreign replacement":"owned",File.ReadAllText(platform.PreservedPartial));
    }
    [Fact]
    public void Native_verified_rename_refuses_a_rebound_source_without_moving_foreign_bytes()
    {
        using var dir=new TestDir();var native=new WindowsFileManagementPlatform();string source=dir.File("selected.txt","selected");
        var expected=Assert.Single(FileManagement.Capture([source],native).Files);File.Move(source,Path.Combine(dir.Path,"original.txt"));File.WriteAllText(source,"foreign");
        string destination=Path.Combine(dir.Path,"stage.partial");Assert.Throws<IOException>(()=>native.RenameVerified(source,destination,expected.Identity));
        Assert.Equal("foreign",File.ReadAllText(source));Assert.False(File.Exists(destination));
    }    [Fact]
    public async Task Native_handle_rename_moves_a_real_owned_file_without_copy_fallback()
    {
        using var dir=new TestDir();var native=new WindowsFileManagementPlatform();string source=dir.File("source.txt","owned");string folder=Path.Combine(dir.Path,"target");Directory.CreateDirectory(folder);
        var result=Assert.Single((await FileManagement.MoveAsync(FileManagement.Capture([source],native),folder,native)).Results);
        Assert.True(result.Status==FileManagementStatus.Moved,result.Message);Assert.False(File.Exists(source));Assert.Equal("owned",File.ReadAllText(Path.Combine(folder,"source.txt")));
    }}
