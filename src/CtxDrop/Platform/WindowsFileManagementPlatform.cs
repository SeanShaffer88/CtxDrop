using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CtxDrop.Platform;

/// <summary>Windows handle identities and recycle-only Shell operations. No UI framework dependency.</summary>
public sealed class WindowsFileManagementPlatform : IFileManagementPlatform
{
    public bool CanTrash => OperatingSystem.IsWindowsVersionAtLeast(10);
    public FileIdentity Identity(SafeFileHandle handle)
    {
        if (!GetFileInformationByHandleEx(handle,18,out NativeIdentity id,(uint)Marshal.SizeOf<NativeIdentity>())) throw new Win32Exception(Marshal.GetLastWin32Error());
        return new(id.Volume.ToString("X16"),id.High.ToString("X16")+id.Low.ToString("X16"));
    }
    public void RenameNoOverwrite(string source,string destination)
    {
        if(!MoveFileEx(source,destination,0))throw new IOException("The file could not be renamed without replacement or cross-volume copying.",new Win32Exception(Marshal.GetLastWin32Error()));
    }
    public void RemoveMovedSource(string path,FileIdentity expected)
    {
        using var handle=CreateFile(path,0x00010000|0x80,1|4,0,3,0x00200000,0);
        if(handle.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());
        if(Identity(handle)!=expected)throw new IOException("The source move stage changed; removal was refused.");
        var disposition=new Disposition{Delete=true};
        if(!SetFileInformationByHandle(handle,4,ref disposition,(uint)Marshal.SizeOf<Disposition>()))throw new Win32Exception(Marshal.GetLastWin32Error());
    }
    public void RenameVerified(string source,string destination,FileIdentity expected)
    {
        using var handle=CreateFile(source,0x00010000|0x80,1|4,0,3,0x00200000,0);
        if(handle.IsInvalid)throw new IOException("The rename source could not be opened.",new Win32Exception(Marshal.GetLastWin32Error()));
        if(Identity(handle)!=expected)throw new IOException("The rename source identity changed; no file was renamed.");
        byte[] name=System.Text.Encoding.Unicode.GetBytes(Path.GetFullPath(destination));
        int rootOffset=IntPtr.Size==8?8:4,lengthOffset=rootOffset+IntPtr.Size,nameOffset=lengthOffset+4;
        int size=checked(nameOffset+name.Length+2);
        nint buffer=Marshal.AllocHGlobal(size);
        try
        {
            Marshal.Copy(new byte[size],0,buffer,size);Marshal.WriteInt32(buffer,lengthOffset,name.Length);
            Marshal.Copy(name,0,buffer+nameOffset,name.Length);
            if(!SetFileInformationByHandleBuffer(handle,3,buffer,(uint)size))
                throw new IOException("The verified file could not be renamed without replacement.",new Win32Exception(Marshal.GetLastWin32Error()));
        }
        finally{Marshal.FreeHGlobal(buffer);}
    }
    public async Task TrashAsync(ManagedFileSnapshot file,CancellationToken cancellationToken)
    { using var receipt=await RecycleAsync(file,cancellationToken).ConfigureAwait(false); }

    /// <summary>Returns only the exact recycled item reported by this operation, for scoped restore/undo without listing user trash.</summary>
    public async Task<RecycleReceipt> RecycleAsync(ManagedFileSnapshot file,CancellationToken ct=default)
    {
        if(!CanTrash)throw new PlatformNotSupportedException("Windows recycle-only operations are unavailable.");
        var session=new StaSession();
        try {return await session.Invoke(()=>RecycleCore(file,ct,session)).ConfigureAwait(false);}
        catch {session.Dispose();throw;}
    }
    RecycleReceipt RecycleCore(ManagedFileSnapshot expected,CancellationToken ct,StaSession session)
    {
        ct.ThrowIfCancellationRequested();
        using var guard=new FileStream(expected.Path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        Verify(guard,expected);
        object? operation=null;IShellItem? source=null;ProgressSink? sink=null;
        try
        {
            operation=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3AD05575-8857-4850-9277-11B85BDB8E09"),true)!)!;
            var api=(IFileOperation)operation;
            Check(api.SetOperationFlags(0x00080000|0x20000000|0x00100000|0x0400|0x0010|0x0004|0x2000));
            Guid shellItem=typeof(IShellItem).GUID;
            Check(SHCreateItemFromParsingName(expected.Path,0,ref shellItem,out source));
            sink=new ProgressSink(()=>{ct.ThrowIfCancellationRequested();using var current=new FileStream(expected.Path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);Verify(current,expected);});
            Check(api.DeleteItem(source,sink));Check(api.PerformOperations());Check(api.GetAnyOperationsAborted(out bool aborted));
            if(aborted)throw new IOException("The OS recycle operation was aborted.");
            Check(sink.DeleteResult);
            if(sink.Recycled is null)throw new IOException("Windows did not return a recycled item. No permanent-delete retry is allowed.");
            var recycled=sink.Recycled;sink.Recycled=null;
            return new RecycleReceipt(expected.Path,recycled,session);
        }
        finally {if(sink?.Recycled is not null)Release(sink.Recycled);Release(source);Release(operation);}
    }
    void Verify(FileStream stream,ManagedFileSnapshot expected)
    {
        if(Identity(stream.SafeFileHandle)!=expected.Identity||stream.Length!=expected.Length||File.GetLastWriteTimeUtc(stream.SafeFileHandle)!=expected.LastWriteUtc)
            throw new IOException("The selected file changed; recycle was refused.");
    }
    static void Check(int result){if(result<0)Marshal.ThrowExceptionForHR(result);}
    static void Release(object? value){if(value is not null&&Marshal.IsComObject(value))Marshal.FinalReleaseComObject(value);}

    public sealed class RecycleReceipt : IDisposable
    {
        readonly IShellItem item;readonly StaSession session;bool disposed,restored;
        public string OriginalPath{get;}
        internal RecycleReceipt(string path,IShellItem item,StaSession session){OriginalPath=path;this.item=item;this.session=session;}
        /// <summary>Captures this exact Shell identity for a host-owned recovery receipt, without listing other recycled items.</summary>
        public Task<byte[]> ExportShellIdentityAsync()=>session.Invoke(()=>
        {
            ObjectDisposedException.ThrowIf(disposed,this);nint pidl=0;
            try
            {
                Check(SHGetIDListFromObject(item,out pidl));uint size=ILGetSize(pidl);
                if(size<2||size>65536)throw new IOException("The recycled Shell identity exceeds the recovery receipt limit.");
                var bytes=new byte[size];Marshal.Copy(pidl,bytes,0,bytes.Length);return bytes;
            }
            finally{if(pidl!=0)Marshal.FreeCoTaskMem(pidl);}
        });
        /// <summary>Restores this one returned Shell item to its original free path, without enumerating the Recycle Bin.</summary>
        public Task RestoreAsync(CancellationToken ct=default)=>session.Invoke(()=>
        {
            ObjectDisposedException.ThrowIf(disposed,this);ct.ThrowIfCancellationRequested();
            if(restored)throw new InvalidOperationException("This item was already restored.");
            if(File.Exists(OriginalPath)||Directory.Exists(OriginalPath))throw new IOException("The original path is occupied; restore was refused.");
            object? menuObject=null,folderObject=null;IShellItem? recycleFolder=null;IShellFolder? parent=null;nint nativeMenu=0,pidl=0,parsingName=0;
            try
            {
                // PostDeleteItem may return a filesystem PIDL. Parse its exact path in the virtual Recycle Bin,
                // rather than enumerating the bin or requesting an ordinary filesystem context menu.
                Check(item.GetDisplayName(0x80058000,out parsingName));string exactPath=Marshal.PtrToStringUni(parsingName)??throw new IOException("Missing recycled path.");
                Guid shellId=typeof(IShellItem).GUID,folderId=typeof(IShellFolder).GUID,context=typeof(IContextMenu).GUID;
                Check(SHCreateItemFromParsingName("::{645FF040-5081-101B-9F08-00AA002F954E}",0,ref shellId,out recycleFolder));
                Guid folderHandler=new("3981E224-F559-11D3-8E3A-00C04F6837D5");
                Check(recycleFolder.BindToHandler(0,ref folderHandler,ref folderId,out folderObject));parent=(IShellFolder)folderObject;
                uint eaten=0,attributes=0;Check(parent.ParseDisplayName(0,0,exactPath,ref eaten,out pidl,ref attributes));
                Check(parent.GetUIObjectOf(0,1,[pidl],ref context,0,out menuObject));var menu=(IContextMenu)menuObject;
                nativeMenu=CreatePopupMenu();if(nativeMenu==0)throw new Win32Exception(Marshal.GetLastWin32Error());
                int count=menu.QueryContextMenu(nativeMenu,0,1,0x7FFF,0);Check(count);
                nint name=Marshal.AllocHGlobal(1024);int restore=-1;
                try
                {
                    for(uint i=0;i<(count&0xFFFF);i++)
                    {
                        Marshal.WriteInt16(name,0);
                        bool isRestore=menu.GetCommandString(i,4,0,name,512)>=0&&string.Equals(Marshal.PtrToStringUni(name),"undelete",StringComparison.OrdinalIgnoreCase);
                        if(!isRestore){Marshal.WriteByte(name,0);isRestore=menu.GetCommandString(i,0,0,name,512)>=0&&string.Equals(Marshal.PtrToStringAnsi(name),"undelete",StringComparison.OrdinalIgnoreCase);}
                        if(isRestore){restore=(int)i;break;}
                    }
                }
                finally{Marshal.FreeHGlobal(name);}
                if(restore<0)throw new IOException("Windows did not expose a restore command for this exact recycled item.");
                // Shell restore has no atomic no-overwrite contract; this check only narrows a concurrent-writer race.
                ct.ThrowIfCancellationRequested();
                if(File.Exists(OriginalPath)||Directory.Exists(OriginalPath))throw new IOException("The original path is occupied; restore was refused.");
                var command=new InvokeCommand{Size=Marshal.SizeOf<InvokeCommand>(),Mask=0x00000100,Verb=(nint)restore,Show=0};
                Check(menu.InvokeCommand(ref command));restored=true;
                return true;
            }
            finally{if(nativeMenu!=0)DestroyMenu(nativeMenu);Release(menuObject);Release(folderObject);Release(recycleFolder);if(pidl!=0)Marshal.FreeCoTaskMem(pidl);if(parsingName!=0)Marshal.FreeCoTaskMem(parsingName);}
        });
        public void Dispose()
        {
            if(disposed)return;disposed=true;
            try{session.Invoke(()=>{Release(item);return true;}).GetAwaiter().GetResult();}finally{session.Dispose();}
        }
    }
    internal sealed class StaSession:IDisposable
    {
        readonly BlockingCollection<Action> work=new();
        public StaSession(){var thread=new Thread(()=>{foreach(var action in work.GetConsumingEnumerable())action();}){IsBackground=true,Name="CtxDrop OS file operation"};thread.SetApartmentState(ApartmentState.STA);thread.Start();}
        public Task<T> Invoke<T>(Func<T> action){var completion=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);work.Add(()=>{try{completion.SetResult(action());}catch(Exception ex){completion.SetException(ex);}});return completion.Task;}
        public void Dispose()=>work.CompleteAdding();
    }

    [StructLayout(LayoutKind.Sequential)]struct NativeIdentity{public ulong Volume,Low,High;}
    [StructLayout(LayoutKind.Sequential)]struct Disposition{[MarshalAs(UnmanagedType.U1)]public bool Delete;}
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool GetFileInformationByHandleEx(SafeFileHandle file,int kind,out NativeIdentity data,uint size);
    [DllImport("kernel32.dll",EntryPoint="CreateFileW",CharSet=CharSet.Unicode,SetLastError=true)]static extern SafeFileHandle CreateFile(string path,uint access,uint share,nint security,uint creation,uint flags,nint template);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool SetFileInformationByHandle(SafeFileHandle file,int kind,ref Disposition data,uint size);
    [DllImport("kernel32.dll",EntryPoint="SetFileInformationByHandle",SetLastError=true)]static extern bool SetFileInformationByHandleBuffer(SafeFileHandle file,int kind,nint data,uint size);
    [DllImport("kernel32.dll",EntryPoint="MoveFileExW",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool MoveFileEx(string source,string destination,uint flags);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern int SHCreateItemFromParsingName(string path,nint bind,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IShellItem item);
    [DllImport("shell32.dll")]static extern int SHGetIDListFromObject([MarshalAs(UnmanagedType.IUnknown)]object item,out nint pidl);
    [DllImport("shell32.dll")]static extern uint ILGetSize(nint pidl);
    [DllImport("shell32.dll")]static extern int SHBindToParent(nint pidl,ref Guid iid,out IShellFolder folder,out nint child);
    [ComImport,Guid("000214E6-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]interface IShellFolder
    {
        [PreserveSig]int ParseDisplayName(nint owner,nint bind,[MarshalAs(UnmanagedType.LPWStr)]string name,ref uint eaten,out nint pidl,ref uint attributes);
        [PreserveSig]int EnumObjects(nint owner,uint flags,nint result);
        [PreserveSig]int BindToObject(nint pidl,nint bind,ref Guid iid,nint result);
        [PreserveSig]int BindToStorage(nint pidl,nint bind,ref Guid iid,nint result);
        [PreserveSig]int CompareIDs(nint parameter,nint first,nint second);
        [PreserveSig]int CreateViewObject(nint owner,ref Guid iid,nint result);
        [PreserveSig]int GetAttributesOf(uint count,nint items,nint attributes);
        [PreserveSig]int GetUIObjectOf(nint owner,uint count,[MarshalAs(UnmanagedType.LPArray,SizeParamIndex=1)]nint[] items,ref Guid iid,nint reserved,[MarshalAs(UnmanagedType.Interface)]out object result);
    }
    [DllImport("user32.dll",SetLastError=true)]static extern nint CreatePopupMenu();
    [DllImport("user32.dll")]static extern bool DestroyMenu(nint menu);
    [StructLayout(LayoutKind.Sequential)]struct InvokeCommand{public int Size;public uint Mask;public nint Owner,Verb,Parameters,Directory;public int Show;public uint HotKey;public nint Icon;}
    [ComImport,Guid("000214E4-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]interface IContextMenu
    {[PreserveSig]int QueryContextMenu(nint menu,uint index,uint first,uint last,uint flags);[PreserveSig]int InvokeCommand(ref InvokeCommand command);[PreserveSig]int GetCommandString(nuint id,uint flags,nint reserved,nint name,uint length);}
    [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]public interface IShellItem
    {[PreserveSig]int BindToHandler(nint bind,ref Guid handler,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out object result);[PreserveSig]int GetParent(out IShellItem parent);[PreserveSig]int GetDisplayName(uint kind,out nint name);[PreserveSig]int GetAttributes(uint mask,out uint attributes);[PreserveSig]int Compare(IShellItem item,uint hint,out int order);}
    [ComImport,Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]interface IFileOperation
    {
        [PreserveSig]int Advise(nint sink,out uint cookie);[PreserveSig]int Unadvise(uint cookie);[PreserveSig]int SetOperationFlags(uint flags);
        [PreserveSig]int SetProgressMessage(nint message);[PreserveSig]int SetProgressDialog(nint dialog);[PreserveSig]int SetProperties(nint properties);[PreserveSig]int SetOwnerWindow(nint owner);
        [PreserveSig]int ApplyPropertiesToItem(nint item);[PreserveSig]int ApplyPropertiesToItems(nint items);[PreserveSig]int RenameItem(nint item,nint name,nint sink);[PreserveSig]int RenameItems(nint items,nint name);
        [PreserveSig]int MoveItem(nint item,nint folder,nint name,nint sink);[PreserveSig]int MoveItems(nint items,nint folder);[PreserveSig]int CopyItem(nint item,nint folder,nint name,nint sink);[PreserveSig]int CopyItems(nint items,nint folder);
        [PreserveSig]int DeleteItem(IShellItem item,IProgressSink sink);[PreserveSig]int DeleteItems(nint items);[PreserveSig]int NewItem(nint folder,uint attributes,nint name,nint template,nint sink);
        [PreserveSig]int PerformOperations();[PreserveSig]int GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)]out bool aborted);
    }
    [ComVisible(true),Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]public interface IProgressSink
    {
        [PreserveSig]int StartOperations();[PreserveSig]int FinishOperations(int result);[PreserveSig]int PreRenameItem(uint flags,IShellItem item,[MarshalAs(UnmanagedType.LPWStr)]string name);[PreserveSig]int PostRenameItem(uint flags,IShellItem item,[MarshalAs(UnmanagedType.LPWStr)]string name,int result,IShellItem? created);
        [PreserveSig]int PreMoveItem(uint flags,IShellItem item,IShellItem folder,[MarshalAs(UnmanagedType.LPWStr)]string name);[PreserveSig]int PostMoveItem(uint flags,IShellItem item,IShellItem folder,[MarshalAs(UnmanagedType.LPWStr)]string name,int result,IShellItem? created);
        [PreserveSig]int PreCopyItem(uint flags,IShellItem item,IShellItem folder,[MarshalAs(UnmanagedType.LPWStr)]string name);[PreserveSig]int PostCopyItem(uint flags,IShellItem item,IShellItem folder,[MarshalAs(UnmanagedType.LPWStr)]string name,int result,IShellItem? created);
        [PreserveSig]int PreDeleteItem(uint flags,IShellItem item);[PreserveSig]int PostDeleteItem(uint flags,IShellItem item,int result,IShellItem? recycled);
        [PreserveSig]int PreNewItem(uint flags,IShellItem folder,[MarshalAs(UnmanagedType.LPWStr)]string name);[PreserveSig]int PostNewItem(uint flags,IShellItem folder,[MarshalAs(UnmanagedType.LPWStr)]string name,[MarshalAs(UnmanagedType.LPWStr)]string template,uint attributes,int result,IShellItem? created);
        [PreserveSig]int UpdateProgress(uint total,uint completed);[PreserveSig]int ResetTimer();[PreserveSig]int PauseTimer();[PreserveSig]int ResumeTimer();
    }
    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]public sealed class ProgressSink(Action beforeDelete):IProgressSink
    {
        internal IShellItem? Recycled;internal int DeleteResult=unchecked((int)0x80004005);
        public int PreDeleteItem(uint flags,IShellItem item){try{beforeDelete();return 0;}catch(Exception ex){return Marshal.GetHRForException(ex);}}
        public int PostDeleteItem(uint flags,IShellItem item,int result,IShellItem? recycled){DeleteResult=result;Recycled=recycled;return 0;}
        public int StartOperations()=>0;public int FinishOperations(int result)=>0;
        public int PreRenameItem(uint f,IShellItem i,string n)=>0;public int PostRenameItem(uint f,IShellItem i,string n,int r,IShellItem? c)=>0;
        public int PreMoveItem(uint f,IShellItem i,IShellItem d,string n)=>0;public int PostMoveItem(uint f,IShellItem i,IShellItem d,string n,int r,IShellItem? c)=>0;
        public int PreCopyItem(uint f,IShellItem i,IShellItem d,string n)=>0;public int PostCopyItem(uint f,IShellItem i,IShellItem d,string n,int r,IShellItem? c)=>0;
        public int PreNewItem(uint f,IShellItem d,string n)=>0;public int PostNewItem(uint f,IShellItem d,string n,string t,uint a,int r,IShellItem? c)=>0;
        public int UpdateProgress(uint t,uint c)=>0;public int ResetTimer()=>0;public int PauseTimer()=>0;public int ResumeTimer()=>0;
    }
}
