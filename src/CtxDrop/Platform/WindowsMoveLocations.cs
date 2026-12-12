using System.Runtime.InteropServices;
namespace CtxDrop.Platform;
/// <summary>Read-only Windows known-folder resolution; it never creates missing folders.</summary>
public static class WindowsMoveLocations
{
    public static IReadOnlyDictionary<string,string> Resolve()
    {
        string Folder(Environment.SpecialFolder id)=>Environment.GetFolderPath(id,Environment.SpecialFolderOption.DoNotVerify);
        var paths=new Dictionary<string,string>(StringComparer.Ordinal)
        {
            ["desktop"]=Folder(Environment.SpecialFolder.DesktopDirectory),["documents"]=Folder(Environment.SpecialFolder.MyDocuments),
            ["pictures"]=Folder(Environment.SpecialFolder.MyPictures),["music"]=Folder(Environment.SpecialFolder.MyMusic),["videos"]=Folder(Environment.SpecialFolder.MyVideos),
        };
        Guid downloads=new("374DE290-123F-4565-9164-39C4925E467B");nint value=0;
        try{if(SHGetKnownFolderPath(ref downloads,0x4000,0,out value)>=0&&value!=0)paths["downloads"]=Marshal.PtrToStringUni(value)??"";}
        finally{if(value!=0)Marshal.FreeCoTaskMem(value);}
        return paths;
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern int SHGetKnownFolderPath(ref Guid folder,uint flags,nint token,out nint path);
}
