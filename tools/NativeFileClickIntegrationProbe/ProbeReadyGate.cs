using System.Diagnostics;
using System.Text.Json;

internal sealed record CaseReady(string Schema, string CaseId, string CaseDirectory, string ReceiptPath, string ReceiptSha256,
    string RuntimeManifestSha256, string SourceRevision, int ProcessId, DateTime ProcessStartUtc, string EventName);

/// <summary>One event-driven pre-input coordination barrier; GO never replaces target guards.</summary>
internal sealed class ProbeReadyGate : IDisposable
{
    readonly EventWaitHandle signal;
    int disposed, waitStarted;
    internal string EventName { get; }
    internal bool IsDisposed => Volatile.Read(ref disposed) != 0;
    internal ProbeReadyGate(string caseId)
    {
        Fixtures.Require(Guid.TryParseExact(caseId, "N", out _), "Readiness requires a GUID-only private case directory.");
        EventName = @"Local\CtxDropProbe.Go." + caseId;
        signal = new EventWaitHandle(false, EventResetMode.AutoReset, EventName, out bool createdNew);
        if (!createdNew) { signal.Dispose(); throw new InvalidDataException("Owned readiness event already exists; refuse reuse."); }
    }
    internal string Publish(string directory, string receiptPath, string receiptSha, string runtimeSha, string revision)
    {
        Fixtures.Require(!IsDisposed, "Readiness gate is disposed.");
        string caseId = Path.GetFileName(directory);
        Fixtures.Require(EventName == @"Local\CtxDropProbe.Go." + caseId, "Readiness case/event identity mismatch.");
        using var process = Process.GetCurrentProcess();
        var ready = new CaseReady("ctxdrop.live-file-click-ready/1", caseId, directory, receiptPath, receiptSha, runtimeSha,
            revision, Environment.ProcessId, process.StartTime.ToUniversalTime(), EventName);
        string final = Path.Combine(directory, "case-ready.json"), temporary = Path.Combine(directory, "case-ready-" + Guid.NewGuid().ToString("N") + ".tmp");
        using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        { JsonSerializer.Serialize(file, ready, Fixtures.Json); file.Flush(true); }
        File.Move(temporary, final, overwrite: false);
        return final;
    }
    internal async Task Wait(CancellationToken cancellation = default, TimeSpan? timeout = null)
    {
        Fixtures.Require(!IsDisposed && Interlocked.Exchange(ref waitStarted, 1) == 0, "Readiness wait already used or disposed.");
        using var bound = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        bound.CancelAfter(timeout ?? TimeSpan.FromSeconds(60));
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken token = bound.Token;
        // The queued callback captures only the managed signal, never this gate or its native handle.
        var registration = ThreadPool.RegisterWaitForSingleObject(signal, static (state, _) =>
            ((TaskCompletionSource<bool>)state!).TrySetResult(true), completion, Timeout.Infinite, executeOnlyOnce: true);
        using var canceled = token.Register(() => completion.TrySetCanceled(token));
        try { await completion.Task; }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        { throw new TimeoutException("Readiness GO was not received within its separate coordination bound."); }
        finally { registration.Unregister(null); }
    }
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        signal.Dispose();
    }
}
