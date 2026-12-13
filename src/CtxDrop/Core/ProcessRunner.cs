using System.Text;

namespace CtxDrop.Core;

public sealed record ProcessResult(int ExitCode, IReadOnlyList<string> StderrTail, bool Stalled);

/// <summary>
/// Optional execution/pipe-drain deadline and decoded-output limits. The deadline starts after
/// synchronous OS process creation and initial setup; it does not bound that startup work.
/// These limits do not sandbox the child process.
/// </summary>
public sealed record ProcessLimits(TimeSpan WallTimeout, long MaxOutputCharacters = 8 * 1024 * 1024, int MaxLineCharacters = 64 * 1024);

/// <summary>
/// Runs a child process with an argv array (no shell, so filenames can't inject commands),
/// streams its output, kills it on cancel or stall, and ties its lifetime to ours.
/// </summary>
public static class ProcessRunner
{
    // Preserve the previous binary contract for independent module and pack consumers.
    public static Task<ProcessResult> RunAsync(string exe, IEnumerable<string> args,
        Action<string>? onStdout, Action<string>? onStderr, TimeSpan? stallTimeout, CancellationToken ct,
        string? workingDir) => RunAsync(exe, args, onStdout, onStderr, stallTimeout, ct, workingDir, null, null);

    public static Task<ProcessResult> RunAsync(string exe, IEnumerable<string> args,
        Action<string>? onStdout, Action<string>? onStderr, TimeSpan? stallTimeout, CancellationToken ct,
        string? workingDir = null, ProcessLimits? limits = null) => RunAsync(exe, args, onStdout, onStderr, stallTimeout, ct, workingDir, limits, null);

    public static Task<ProcessResult> RunAsync(
        string exe, IEnumerable<string> args,
        Action<string>? onStdout, Action<string>? onStderr,
        TimeSpan? stallTimeout, CancellationToken ct, string? workingDir, ProcessLimits? limits,
        IReadOnlyDictionary<string, string?>? environment) =>
        RunCoreAsync(exe, args, onStdout, onStderr, stallTimeout, ct, workingDir, limits, environment, null, null);

    internal readonly record struct Observation(string Phase, long Timestamp, int ProcessId);

    internal static Task<ProcessResult> RunObservedAsync(string exe, IEnumerable<string> args,
        Action<string>? onStdout, Action<string>? onStderr, CancellationToken ct, ProcessLimits limits,
        Action<Observation> observer, string? workingDir = null,
        Func<Process, CancellationToken, Task>? prepare = null) =>
        RunCoreAsync(exe, args, onStdout, onStderr, null, ct, workingDir, limits, null, observer, prepare);

    static async Task<ProcessResult> RunCoreAsync(string exe, IEnumerable<string> args,
        Action<string>? onStdout, Action<string>? onStderr, TimeSpan? stallTimeout, CancellationToken ct,
        string? workingDir, ProcessLimits? limits, IReadOnlyDictionary<string, string?>? environment,
        Action<Observation>? observer, Func<Process, CancellationToken, Task>? prepare)
    {
        int processId = 0;
        void Observe(string phase)
        {
            if (observer is null) return;
            // Per-call diagnostics contain only monotonic phases and this owned PID.
            // Observation must never change process execution or failure handling.
            try { observer(new(phase, Stopwatch.GetTimestamp(), processId)); } catch { }
        }
        Observe("entry");
        if (limits is not null && (limits.WallTimeout <= TimeSpan.Zero || limits.WallTimeout > TimeSpan.FromDays(1)
            || limits.MaxOutputCharacters is < 1 or > 256L * 1024 * 1024 || limits.MaxLineCharacters is < 1 or > 1024 * 1024))
            throw new ArgumentOutOfRangeException(nameof(limits));
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = workingDir ?? Path.GetTempPath(),
        };
        if (environment is not null)
            foreach (var (key, value) in environment)
            {
                if (key.Length is < 1 or > 200 || key.Contains('=') || key.Contains('\0') || value?.Contains('\0') == true)
                    throw new ArgumentException("A child environment variable is invalid.", nameof(environment));
                if (value is null) psi.Environment.Remove(key); else psi.Environment[key] = value;
            }
        foreach (var a in args) psi.ArgumentList.Add(a);

        ct.ThrowIfCancellationRequested();
        using var p = new Process { StartInfo = psi };
        try { p.Start(); }
        catch (System.ComponentModel.Win32Exception ex) { throw new ToolException($"CtxDrop cannot start {Path.GetFileName(exe)}: {ex.Message}"); }

        processId = p.Id;
        Observe("started");

        ChildProcessGuard.Track(p);
        Observe("tracked");
        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
        Observe("priority_set");
        try { p.StandardInput.Close(); } catch (IOException) { }
        Observe("stdin_closed");

        if (prepare is not null)
        {
            // Internal test preparation borrows this process; public calls always pass null.
            // Readiness is separate from the unchanged execution/pipe-drain deadline.
            Observe("preparation_entered");
            try
            {
                await prepare(p, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
            }
            catch
            {
                Kill(p);
                Observe("preparation_failed");
                throw;
            }
            Observe("preparation_complete");
        }

        var tail = new Queue<string>();
        int stalled = 0;
        int deadline = 0;
        long outputCharacters = 0;
        Exception? outputFailure = null;
        using var pumpStop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Observe("wall_arm_begin");
        void OnWallDeadline()
        {
            Observe("deadline_entered");
            Interlocked.Exchange(ref deadline, 1);
            Kill(p);
            Observe("deadline_kill_returned");
            Observe("cancel_begin");
            try { pumpStop.Cancel(); } catch (ObjectDisposedException) { }
            Observe("cancellation_requested");
        }
        WallClockDeadline? ArmWallDeadline()
        {
            if (limits is null) return null;
            try { return new WallClockDeadline(limits.WallTimeout, OnWallDeadline); }
            catch
            {
                Kill(p);
                throw;
            }
        }
        await using var wall = ArmWallDeadline();
        Observe("wall_armed");

        // Stall detection without polling: a one-shot timer that every line of output pushes back.
        // It only fires if the process stays silent for the whole limit.
        int limitMs = stallTimeout is { } lim ? (int)Math.Clamp(lim.TotalMilliseconds, 1, int.MaxValue - 1) : Timeout.Infinite;
        using var watchdog = new System.Threading.Timer(_ =>
        {
            try { if (p.HasExited) return; } catch (InvalidOperationException) { return; }
            Interlocked.Exchange(ref stalled, 1);
            Kill(p);
        }, null, limitMs, Timeout.Infinite);

        async Task Pump(StreamReader r, Action<string>? cb, bool keep)
        {
            var line = new StringBuilder();
            var buffer = new char[4096];
            void Emit()
            {
                if (limitMs != Timeout.Infinite) watchdog.Change(limitMs, Timeout.Infinite);
                var value = line.ToString().TrimEnd('\r');
                line.Clear();
                try { cb?.Invoke(value); }
                catch (ToolException) { throw; }
                catch (Exception ex) { Log.Error("Output callback failed", ex); }
                if (keep) lock (tail) { tail.Enqueue(value); if (tail.Count > 40) tail.Dequeue(); }
            }
            try
            {
                int read;
                while ((read = await r.ReadAsync(buffer.AsMemory(), pumpStop.Token).ConfigureAwait(false)) > 0)
                {
                    long total = Interlocked.Add(ref outputCharacters, read);
                    if (limits is not null && total > limits.MaxOutputCharacters)
                        throw new ToolException("The external tool exceeded the output limit.");
                    for (int i = 0; i < read; i++)
                    {
                        if (buffer[i] == '\n') Emit();
                        else
                        {
                            if (limits is not null && line.Length >= limits.MaxLineCharacters)
                                throw new ToolException("The external tool exceeded the line length limit.");
                            line.Append(buffer[i]);
                        }
                    }
                }
                if (line.Length > 0) Emit();
            }
            catch (Exception ex)
            {
                Interlocked.CompareExchange(ref outputFailure, ex, null);
                Kill(p);
                pumpStop.Cancel();
            }
            finally { Observe(keep ? "stderr_complete" : "stdout_complete"); }
        }

        var outTask = Pump(p.StandardOutput, onStdout, false);
        var errTask = Pump(p.StandardError, onStderr, true);

        using var reg = ct.Register(() => Kill(p));
        await p.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        Observe("parent_wait_complete");
        await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
        watchdog.Change(Timeout.Infinite, Timeout.Infinite);
        if (wall is not null) await wall.StopAsync().ConfigureAwait(false);
        Observe("operation_complete");

        ct.ThrowIfCancellationRequested();
        if (Volatile.Read(ref deadline) != 0) throw new ToolException("The external tool reached its time limit.");
        if (outputFailure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(outputFailure).Throw();
        string[] t;
        lock (tail) t = tail.ToArray();
        return new ProcessResult(p.ExitCode, t, Volatile.Read(ref stalled) == 1);
    }

    // A redirected pipe can occupy ThreadPool workers. Wait outside that pool
    // so the deadline can cancel work even when those workers are busy.
    internal sealed class WallClockDeadline : IAsyncDisposable
    {
        readonly ManualResetEvent _stop = new(false);
        readonly TaskCompletionSource _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public WallClockDeadline(TimeSpan timeout, Action elapsed)
        {
            long started = Stopwatch.GetTimestamp();
            try
            {
                var thread = new Thread(() =>
                {
                    try
                    {
                        TimeSpan remaining = timeout - Stopwatch.GetElapsedTime(started);
                        if (!_stop.WaitOne(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero))
                            elapsed();
                        _finished.TrySetResult();
                    }
                    catch (Exception ex) { _finished.TrySetException(ex); }
                })
                {
                    IsBackground = true,
                    Name = "CtxDrop process deadline",
                };
                thread.Start();
            }
            catch
            {
                _stop.Dispose();
                throw;
            }
        }

        // A cancellation callback can resume a pipe continuation inline on the
        // deadline thread. Return a task instead of synchronously joining it.
        public Task StopAsync()
        {
            _stop.Set();
            return _finished.Task;
        }

        public async ValueTask DisposeAsync()
        {
            try { await StopAsync().ConfigureAwait(false); }
            finally { _stop.Dispose(); }
        }
    }

    static void Kill(Process p)
    {
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
    }
}
