using System.IO.Pipes;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace CtxDrop.Platform;

/// <summary>
/// One CtxDrop process per user session. A second launch (another drop on the exe, Send To,
/// or a plain double-click) hands its arguments to the first over a user-only named pipe and exits,
/// so the shared job queue and the single floating drop target stay in one place.
/// </summary>
internal sealed class InstanceBroker : IDisposable
{
    static readonly string Id = BuildId();
    readonly Mutex _mutex;
    readonly CancellationTokenSource _cts = new();

    public bool IsPrimary { get; private set; }

    public InstanceBroker()
    {
        _mutex = new Mutex(false, $@"Local\{Id}");
        IsPrimary = TryAcquire(0);
    }

    static string BuildId()
    {
        var sid = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        return "CtxDrop-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sid)))[..16];
    }

    bool TryAcquire(int ms)
    {
        try { return _mutex.WaitOne(ms); }
        catch (AbandonedMutexException) { return true; }
    }

    /// <summary>True when another instance took the arguments and this process should exit.</summary>
    public bool TryForward(string[] args)
    {
        if (IsPrimary) return false;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (SendOnce(args)) return true;
            if (TryAcquire(300)) { IsPrimary = true; return false; } // the old primary just exited
        }
        Log.Info("Couldn't reach the running instance; continuing standalone.");
        return false;
    }

    static bool SendOnce(string[] args)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", Id, PipeDirection.InOut, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
            client.Connect(1500);
            if (Native.GetNamedPipeServerProcessId(client.SafePipeHandle, out var pid))
                Native.AllowSetForegroundWindow(pid); // let the primary bring its window to the front

            var payload = JsonSerializer.SerializeToUtf8Bytes(args);
            client.Write(BitConverter.GetBytes(payload.Length));
            client.Write(payload);
            client.Flush();

            var ack = new byte[1];
            var read = client.ReadAsync(ack, 0, 1);
            return read.Wait(5000) && read.Result == 1 && ack[0] == 1;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or AggregateException)
        {
            return false;
        }
    }

    public void StartServer(Func<string[], bool> handler) => _ = Task.Run(() => ServeAsync(handler, _cts.Token));

    async Task ServeAsync(Func<string[], bool> handler, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(Id, PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(ct);

                var lenBuf = new byte[4];
                await server.ReadExactlyAsync(lenBuf, ct);
                int len = BitConverter.ToInt32(lenBuf);
                if (len is < 0 or > 16 * 1024 * 1024) continue;
                var buf = new byte[len];
                await server.ReadExactlyAsync(buf, ct);

                var args = JsonSerializer.Deserialize<string[]>(buf) ?? [];
                bool ok = handler(args);
                await server.WriteAsync(new[] { (byte)(ok ? 1 : 0) }, ct);
                await server.FlushAsync(ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Log.Error("Instance pipe", ex);
                try { await Task.Delay(250, ct); } catch (OperationCanceledException) { break; }
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        if (IsPrimary)
        {
            try { _mutex.ReleaseMutex(); } catch (ApplicationException) { }
        }
        _mutex.Dispose();
    }
}
