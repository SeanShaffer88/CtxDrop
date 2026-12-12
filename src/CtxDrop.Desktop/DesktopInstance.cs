using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CtxDrop.Core;
namespace CtxDrop.Desktop;

/// <summary>Per-user, bounded desktop file activation. CLI/MCP sessions remain independent.</summary>
public sealed class DesktopInstance : IDisposable
{
    const int MaxBytes=64*1024;
    readonly Mutex _mutex;
    readonly CancellationTokenSource _stop=new();
    readonly string _name;
    readonly bool _owns;
    Task? _server;
    public bool IsPrimary=>_owns;
    public DesktopInstance()
    {
        string identity=Environment.UserName+"\n"+Path.GetFullPath(AppPaths.ConfigDir);
        _name="ctxdrop-desktop-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..24];
        _mutex=new Mutex(true,_name,out _owns);
    }
    public async Task ForwardAsync(string[] paths,CancellationToken ct)
    {
        if(paths.Length>256) throw new ArgumentException("Select at most 256 activation paths.");
        byte[] json=JsonSerializer.SerializeToUtf8Bytes(paths);
        if(json.Length>MaxBytes) throw new ArgumentException("The activation paths exceed 64 KiB.");
        using var pipe=new NamedPipeClientStream(".",_name,PipeDirection.Out,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(3000,ct);
        await pipe.WriteAsync(BitConverter.GetBytes(json.Length),ct); await pipe.WriteAsync(json,ct); await pipe.FlushAsync(ct);
    }
    public void Start(Action<string[]> receive)
    {
        if(!_owns||_server is not null) throw new InvalidOperationException("Only the primary desktop instance can start one listener.");
        // The listener must not capture the UI synchronization context: Dispose waits for cancellation at exit.
        _server=Task.Run(()=>ListenAsync(receive,_stop.Token));
    }
    async Task ListenAsync(Action<string[]> receive,CancellationToken ct)
    {
        while(!ct.IsCancellationRequested)
        {
            try
            {
                using var server=new NamedPipeServerStream(_name,PipeDirection.In,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(ct);
                using var request=CancellationTokenSource.CreateLinkedTokenSource(ct);request.CancelAfter(TimeSpan.FromSeconds(5));
                byte[] prefix=new byte[4]; await server.ReadExactlyAsync(prefix,request.Token);
                int length=BitConverter.ToInt32(prefix); if(length is <=0 or >MaxBytes) continue;
                byte[] json=new byte[length];await server.ReadExactlyAsync(json,request.Token);
                var paths=JsonSerializer.Deserialize<string[]>(json);
                if(paths is not null&&paths.Length<=256&&paths.All(p=>p is not null&&p.Length<=32768)) receive(paths);
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested) {break;}
            catch(Exception e) when(e is IOException or JsonException or OperationCanceledException or UnauthorizedAccessException) {Log.Error("Desktop activation failed",e);}
        }
    }
    public void Dispose()
    {
        _stop.Cancel();
        // The listener owns its pipe. Cancellation closes the pending accept/read before shutdown.
        try {_server?.GetAwaiter().GetResult();} catch(OperationCanceledException){}
        _stop.Dispose();
        if(_owns) _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}
