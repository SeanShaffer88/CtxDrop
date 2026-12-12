using CtxDrop.Platform;
namespace CtxDrop.Tests;

public class ShortcutOwnershipTests
{
    const string Exe=@"C:\owned\CtxDrop.exe";
    [Fact]
    public void Portable_sync_calls_no_directory_reader_writer_or_enumerator()
    {
        int calls=0;
        IEnumerable<string> names=Enumerable.Range(0,1).Select<int,string>(_=>throw new Exception("names must remain lazy"));
        ShellOps.SyncChainShortcutsCore(true,names,Exe,()=>{calls++;throw new Exception();},_=>{calls++;throw new Exception();},_=>{calls++;throw new Exception();},(_,_)=>calls++,_=>calls++);
        Assert.Equal(0,calls);
    }
    [Fact]
    public void Sync_updates_owned_links_creates_absent_and_preserves_foreign_malformed_plain()
    {
        using var dir=new TestDir();
        var links=new Dictionary<string,ShellOps.ShortcutDetails>(StringComparer.OrdinalIgnoreCase)
        {
            ["CtxDrop - Keep.lnk"]=new(Exe.ToUpperInvariant(),ChainLinks.ArgumentsFor("Keep"),ShellOps.ChainShortcutMarker),
            ["CtxDrop - Gone.lnk"]=new(Exe,ChainLinks.ArgumentsFor("Gone"),"Drop files here for quick actions"),
            ["CtxDrop - Foreign.lnk"]=new(@"C:\other\CtxDrop.exe",ChainLinks.ArgumentsFor("Foreign"),ShellOps.ChainShortcutMarker),
            ["CtxDrop - ForeignGone.lnk"]=new(@"C:\other\CtxDrop.exe",ChainLinks.ArgumentsFor("ForeignGone"),ShellOps.ChainShortcutMarker),
            ["CtxDrop - Malformed.lnk"]=new(Exe,"run-chain \"Malformed\" extra",ShellOps.ChainShortcutMarker),
            ["CtxDrop.lnk"]=new(Exe,"",ShellOps.PlainShortcutMarker),
        };
        var writes=new List<string>();var deleted=new List<string>();var inspected=new List<string>();
        ShellOps.SyncChainShortcutsCore(false,["Keep","New","Foreign","Malformed"],Exe,()=>dir.Path,_=>links.Keys.ToArray(),
            path=>{inspected.Add(Path.GetFileName(path));return links.GetValueOrDefault(Path.GetFileName(path));},
            (path,args)=>writes.Add(Path.GetFileName(path)),path=>deleted.Add(Path.GetFileName(path)));
        Assert.Equal(new[]{"CtxDrop - Keep.lnk","CtxDrop - New.lnk"},writes.Order().ToArray());
        Assert.Equal(new[]{"CtxDrop - Gone.lnk"},deleted);
        Assert.DoesNotContain("CtxDrop.lnk",inspected);
    }
    [Fact]
    public void Manual_link_updates_require_same_target_and_known_plain_ownership()
    {
        Assert.True(ShellOps.CanReplaceShortcut("CtxDrop.lnk",new(Exe,"",ShellOps.PlainShortcutMarker),Exe,false));
        Assert.False(ShellOps.CanReplaceShortcut("CtxDrop.lnk",new(@"C:\foreign\CtxDrop.exe","",ShellOps.PlainShortcutMarker),Exe,false));
        Assert.False(ShellOps.CanReplaceShortcut("CtxDrop.lnk",new(Exe,"--custom","user-created"),Exe,false));
        Assert.False(ShellOps.CanReplaceShortcut("CtxDrop - Other.lnk",new(Exe,ChainLinks.ArgumentsFor("Name"),ShellOps.ChainShortcutMarker),Exe,true));
        Assert.False(ShellOps.CanReplaceShortcut("CtxDrop - Name.lnk",new("CtxDrop.exe",ChainLinks.ArgumentsFor("Name"),ShellOps.ChainShortcutMarker),Exe,true));
        Assert.False(ShellOps.CanReplaceShortcut("CtxDrop - Name.lnk",new(Exe,"run-chain \"Name\" extra",ShellOps.ChainShortcutMarker),Exe,true));
    }
}
