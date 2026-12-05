using System.Text;

namespace CtxDrop.Core;

public sealed record ProcessResult(int ExitCode, IReadOnlyList<string> StderrTail, bool Stalled);

/// <summary>
/// Runs a child process with an argv array (no shell, so filenames can't inject commands),
/// streams its output, kills it on cancel or stall, and ties its lifetime to ours.
/// </summary>
public static class ProcessRunner
{
    sealed class Activity { public long Last = Environment.TickCount64; }

    public static async Task<ProcessResult> RunAsync(
        string exe, IEnumerable<string> args,
        Action<string>? onStdout, Action<string>? onStderr,
        TimeSpan? stallTimeout, CancellationToken ct, string? workingDir = null)
    {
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
        foreach (var a in args) psi.ArgumentList.Add(a);

        ct.ThrowIfCancellationRequested();
        using var p = new Process { StartInfo = psi };
        try { p.Start(); }
        catch (System.ComponentModel.Win32Exception ex) { throw new ToolException($"Couldn't start {Path.GetFileName(exe)}: {ex.Message}"); }

        ChildProcessGuard.Track(p);
        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
        try { p.StandardInput.Close(); } catch (IOException) { }

        var act = new Activity();
        var tail = new Queue<string>();
        bool stalled = false;

        async Task Pump(StreamReader r, Action<string>? cb, bool keep)
        {
            string? line;
            while ((line = await r.ReadLineAsync().ConfigureAwait(false)) != null)
            {
                Volatile.Write(ref act.Last, Environment.TickCount64);
                try { cb?.Invoke(line); } catch (Exception ex) { Log.Error("Output callback failed", ex); }
                if (keep) lock (tail) { tail.Enqueue(line); if (tail.Count > 40) tail.Dequeue(); }
            }
        }

        var outTask = Pump(p.StandardOutput, onStdout, false);
        var errTask = Pump(p.StandardError, onStderr, true);

        using var reg = ct.Register(() => Kill(p));
        using var watchCts = new CancellationTokenSource();
        Task watchdog = Task.CompletedTask;
        if (stallTimeout is { } limit)
        {
            watchdog = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        await Task.Delay(1000, watchCts.Token).ConfigureAwait(false);
                        if (Environment.TickCount64 - Volatile.Read(ref act.Last) > limit.TotalMilliseconds)
                        {
                            stalled = true;
                            Kill(p);
                            return;
                        }
                    }
                }
                catch (OperationCanceledException) { }
            });
        }

        await p.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
        watchCts.Cancel();
        await watchdog.ConfigureAwait(false);

        ct.ThrowIfCancellationRequested();
        string[] t;
        lock (tail) t = tail.ToArray();
        return new ProcessResult(p.ExitCode, t, stalled);
    }

    static void Kill(Process p)
    {
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
    }
}
