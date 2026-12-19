using CtxDrop.Core;
using CtxDrop.Platform;
using System.Security.Cryptography;
using System.Text.Json;
using System.Reflection;
using System.Runtime.InteropServices;

internal static class Program
{
    static async Task<int> Main(string[] args)
    {
        if(args.Length==2&&args[0]=="--cross-volume")return await CrossVolumeProof.Run(args[1]);
        if(args.Length==2&&args[0]=="--move-owned")
        {
            var moveRoot=Path.GetDirectoryName(Path.GetFullPath(args[1]))!;if(!moveRoot.Contains("ctxdrop/work/native-file-probe-",StringComparison.OrdinalIgnoreCase)&&!moveRoot.Contains("ctxdrop\\work\\native-file-probe-",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Owned receipt only.");
            using var document=JsonDocument.Parse(await File.ReadAllTextAsync(args[1]));string moveSource=document.RootElement.GetProperty("originalPath").GetString()!;if(Path.GetDirectoryName(moveSource)!=moveRoot)throw new ArgumentException("Original outside receipt moveRoot.");
            string folder=Path.Combine(moveRoot,"native-moved");Directory.CreateDirectory(folder);var platform=new WindowsFileManagementPlatform();var result=await FileManagement.MoveAsync(FileManagement.Capture([moveSource],platform),folder,platform);Console.WriteLine(JsonSerializer.Serialize(result));return result.Results.Single().Status==FileManagementStatus.Moved?0:1;
        }
        if(args.Length==2&&args[0]=="--restore")return await RestoreOwnedReceipt(args[1]);
        if(args.Length!=1||!Path.IsPathFullyQualified(args[0])||!Directory.Exists(args[0]))throw new ArgumentException("Supply one existing owned work directory.");
        string parent=Path.GetFullPath(args[0]);string root=Path.Combine(parent,"native-file-probe-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);string source=Path.Combine(root,"CtxDrop-owned-restore-"+Guid.NewGuid().ToString("N")+".txt");
        bool restored=false;
        try
        {
            await File.WriteAllTextAsync(source,"Original CtxDrop owned recycle fixture ✓\n");
            byte[] expected=SHA256.HashData(await File.ReadAllBytesAsync(source));
            var platform=new WindowsFileManagementPlatform();var snapshot=FileManagement.Capture([source],platform);
            if(snapshot.Problems.Count!=0||snapshot.Files.Count!=1)throw new Exception("Native identity snapshot failed.");
            await File.WriteAllTextAsync(Path.Combine(root,"receipt.json"),JsonSerializer.Serialize(new{originalPath=source,sha256=Convert.ToHexString(expected)}));
            using(var receipt=await platform.RecycleAsync(snapshot.Files[0]))
            {
                if(File.Exists(source))throw new Exception("Recycle operation did not remove original path.");
                if(receipt.OriginalPath!=source)throw new Exception("Recycle receipt lost original path.");
                await File.WriteAllTextAsync(Path.Combine(root,"receipt.json"),JsonSerializer.Serialize(new{originalPath=source,sha256=Convert.ToHexString(expected),shellIdentity=Convert.ToBase64String(await receipt.ExportShellIdentityAsync())}));
                await File.WriteAllTextAsync(source,"owned occupied-path sentinel");
                bool refused=false;try{await receipt.RestoreAsync();}catch(IOException){refused=true;}
                if(!refused||await File.ReadAllTextAsync(source)!="owned occupied-path sentinel")throw new Exception("Occupied restore path was not preserved.");
                File.Delete(source);
                await receipt.RestoreAsync();
                var deadline=DateTime.UtcNow.AddSeconds(5);
                while(!File.Exists(source)&&DateTime.UtcNow<deadline)await Task.Delay(10);
                if(!File.Exists(source)||!SHA256.HashData(await File.ReadAllBytesAsync(source)).SequenceEqual(expected))throw new Exception("Exact owned recycle receipt restore did not preserve original name/path/content.");
                restored=true;
            }
            Console.WriteLine("Native recycle-only + exact returned-item restore PASS; original GUID filename, full path and SHA-256 preserved. No trash listing or host clipboard access.");
            string destination=Path.Combine(root,"moved");Directory.CreateDirectory(destination);
            var moved=await FileManagement.MoveAsync(FileManagement.Capture([source],platform),destination,platform);
            if(moved.Results.Single().Status!=FileManagementStatus.Moved||File.Exists(source)||!File.Exists(Path.Combine(destination,Path.GetFileName(source))))throw new Exception("Native move failed.");
            Console.WriteLine("Native handle-identity guarded same-volume move PASS.");
            return 0;
        }
        finally
        {
            if(restored&&Path.GetFullPath(root).StartsWith(parent+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))Directory.Delete(root,true);
            else Console.Error.WriteLine("Owned fixture retained for recovery: "+root);
        }
    }
    static async Task<int> RestoreOwnedReceipt(string manifest)
    {
        string work="C:/Users/Sean Shaffer/Documents/Codex/2026-12-10/c-users-sean-shaffer-repo-ctxdrop/work";
        string full=Path.GetFullPath(manifest);string root=Path.GetDirectoryName(full)!;
        if(!Path.GetDirectoryName(root)!.Equals(Path.GetFullPath(work),StringComparison.OrdinalIgnoreCase)||!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(root),"^native-file-probe-[0-9a-f]{32}$")||Path.GetFileName(full)!="receipt.json")throw new ArgumentException("Only an exact owned probe receipt is accepted.");
        using var document=JsonDocument.Parse(await File.ReadAllTextAsync(full));var record=document.RootElement;
        string original=record.GetProperty("originalPath").GetString()!;
        if(!Path.GetDirectoryName(original)!.Equals(root,StringComparison.OrdinalIgnoreCase)||!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(original),"^CtxDrop-owned-restore-[0-9a-f]{32}\\.txt$")||File.Exists(original)||Directory.Exists(original))throw new IOException("Owned source scope mismatch or original occupied.");
        byte[] bytes=Convert.FromBase64String(record.GetProperty("shellIdentity").GetString()!);if(bytes.Length<2||bytes.Length>65536)throw new IOException("Receipt identity bound.");
        var platformType=typeof(WindowsFileManagementPlatform);var sessionType=platformType.GetNestedType("StaSession",BindingFlags.NonPublic)!;var session=Activator.CreateInstance(sessionType,true)!;
        Func<WindowsFileManagementPlatform.RecycleReceipt> create=()=>
        {
            nint pidl=Marshal.AllocCoTaskMem(bytes.Length);
            try
            {
                Marshal.Copy(bytes,0,pidl,bytes.Length);Guid id=typeof(WindowsFileManagementPlatform.IShellItem).GUID;
                Marshal.ThrowExceptionForHR(SHCreateItemFromIDList(pidl,ref id,out var item));
                return (WindowsFileManagementPlatform.RecycleReceipt)Activator.CreateInstance(typeof(WindowsFileManagementPlatform.RecycleReceipt),BindingFlags.Instance|BindingFlags.NonPublic,null,[original,item,session],null)!;
            }
            finally{Marshal.FreeCoTaskMem(pidl);}
        };
        var task=(Task<WindowsFileManagementPlatform.RecycleReceipt>)sessionType.GetMethod("Invoke")!.MakeGenericMethod(typeof(WindowsFileManagementPlatform.RecycleReceipt)).Invoke(session,[create])!;
        using var receipt=await task;await receipt.RestoreAsync();
        var deadline=DateTime.UtcNow.AddSeconds(8);while(!File.Exists(original)&&DateTime.UtcNow<deadline)await Task.Delay(20);
        if(!File.Exists(original)||!Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(original))).Equals(record.GetProperty("sha256").GetString(),StringComparison.OrdinalIgnoreCase))throw new IOException("Owned restored path/content verification failed.");
        Console.WriteLine("Exact persisted receipt restored original GUID name/path/SHA256 PASS. No trash enumeration.");return 0;
    }
    [DllImport("shell32.dll")]static extern int SHCreateItemFromIDList(nint pidl,ref Guid iid,out WindowsFileManagementPlatform.IShellItem item);}
