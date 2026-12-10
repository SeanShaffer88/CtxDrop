using System.Text;

namespace CtxDrop.Core;

public sealed record ProcessResult(int ExitCode, IReadOnlyList<string> StderrTail, bool Stalled);

/// <summary>
/// Runs a child process with an argv array (no shell, so filenames can't inject commands),
/// streams its output, kills it on cancel or stall, and ties its lifetime to ours.
/// </summary>
public static class ProcessRunner
{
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
        catch (System.ComponentModel.Win32Exception ex) { throw new ToolException($"CtxDrop cannot start {Path.GetFileName(exe)}: {ex.Message}"); }

        ChildProcessGuard.Track(p);
        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
        try { p.StandardInput.Close(); } catch (IOException) { }

        var tail = new Queue<string>();
        int stalled = 0;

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
            string? line;
            while ((line = await r.ReadLineAsync().ConfigureAwait(false)) != null)
            {
                if (limitMs != Timeout.Infinite) watchdog.Change(limitMs, Timeout.Infinite);
                try { cb?.Invoke(line); } catch (Exception ex) { Log.Error("Output callback failed", ex); }
                if (keep) lock (tail) { tail.Enqueue(line); if (tail.Count > 40) tail.Dequeue(); }
            }
        }

        var outTask = Pump(p.StandardOutput, onStdout, false);
        var errTask = Pump(p.StandardError, onStderr, true);

        using var reg = ct.Register(() => Kill(p));
        await p.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
        watchdog.Change(Timeout.Infinite, Timeout.Infinite);

        ct.ThrowIfCancellationRequested();
        string[] t;
        lock (tail) t = tail.ToArray();
        return new ProcessResult(p.ExitCode, t, Volatile.Read(ref stalled) == 1);
    }

    static void Kill(Process p)
    {
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
    }
}
