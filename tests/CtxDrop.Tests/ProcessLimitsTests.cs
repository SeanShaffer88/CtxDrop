using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Xunit.Abstractions;

namespace CtxDrop.Tests;

public class ProcessLimitsTests
{
    readonly ITestOutputHelper _output;
    public ProcessLimitsTests(ITestOutputHelper output) => _output = output;
    static string Command => Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";

    void Trace(ConcurrentQueue<ProcessRunner.Observation> observations)
    {
        _output.WriteLine($"Runtime {Environment.Version}; {RuntimeInformation.FrameworkDescription}; CPU {Environment.ProcessorCount}");
        var phases = observations.ToArray();
        if (phases.Length == 0) return;
        foreach (var phase in phases)
            _output.WriteLine(phase.Phase + " " + Stopwatch.GetElapsedTime(phases[0].Timestamp, phase.Timestamp).TotalMilliseconds.ToString("F1", CultureInfo.InvariantCulture) + "ms pid=" + phase.ProcessId.ToString(CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Output_without_newlines_is_bounded_and_callback_failure_is_propagated()
    {
        await Assert.ThrowsAsync<ToolException>(() => ProcessRunner.RunAsync(Command,
            ["/d", "/c", "for /L %i in (1,1,10000) do @<nul set /p =0123456789"], null, null, TimeSpan.FromSeconds(3), CancellationToken.None,
            limits: new(TimeSpan.FromSeconds(5), 10000, 100)));
        var error = await Assert.ThrowsAsync<ToolException>(() => ProcessRunner.RunAsync(Command, ["/d", "/c", "echo value"],
            _ => throw new ToolException("callback refused"), null, null, CancellationToken.None, limits: new(TimeSpan.FromSeconds(5))));
        Assert.Equal("callback refused", error.Message);
    }

    [Fact]
    public async Task Invalid_limits_are_rejected_before_start()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ProcessRunner.RunAsync("not-an-executable", [], null, null, null, CancellationToken.None,
            limits: new(TimeSpan.Zero)));
    }

    [Fact]
    public async Task Wall_deadline_also_bounds_pipe_drain_after_parent_exit()
    {
        using var directory = new TestDir();
        string fixture = Path.Combine(AppContext.BaseDirectory, "DeadlineFixture", "CtxDrop.ProcessDeadlineFixture.exe");
        Assert.True(File.Exists(fixture));
        string token = @"Local\CtxDrop.Deadline." + Guid.NewGuid().ToString("N");
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, token + ".Ready");
        using var release = new EventWaitHandle(false, EventResetMode.ManualReset, token + ".Release");
        string childRecord = Path.Combine(directory.Path, "child.json");
        var observations = new ConcurrentQueue<ProcessRunner.Observation>();
        var stdoutChild = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stderrChild = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        static void ChildLine(string line, string prefix, TaskCompletionSource<int> signal)
        {
            if (line.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(line.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int pid) && pid > 0)
                signal.TrySetResult(pid);
        }
        var operation = ProcessRunner.RunObservedAsync(fixture, ["parent", token + ".Ready", token + ".Release", childRecord],
            line => ChildLine(line, "child-ready:", stdoutChild), line => ChildLine(line, "child-error:", stderrChild),
            CancellationToken.None, new(TimeSpan.FromMilliseconds(300)), observations.Enqueue, directory.Path);
        try
        {
            var error = await Assert.ThrowsAsync<ToolException>(() => operation.WaitAsync(TimeSpan.FromSeconds(15)));
            Assert.Equal("The external tool reached its time limit.", error.Message);
            var phases = observations.ToArray();
            var armed = Assert.Single(phases, p => p.Phase == "wall_armed");
            var exited = Assert.Single(phases, p => p.Phase == "parent_wait_complete");
            var deadline = Assert.Single(phases, p => p.Phase == "deadline_entered");
            Assert.True(exited.Timestamp < deadline.Timestamp, "Fixture parent must exit before the deadline, with its child still holding the writers.");
            Assert.True(Stopwatch.GetElapsedTime(armed.Timestamp) < TimeSpan.FromSeconds(2), "Pipe drain exceeded the post-arm cleanup bound.");
            Assert.True(stdoutChild.Task.IsCompletedSuccessfully && stderrChild.Task.IsCompletedSuccessfully);
            int childPid = await stdoutChild.Task;
            Assert.Equal(childPid, await stderrChild.Task);
            using var child = Process.GetProcessById(childPid);
            Assert.False(child.HasExited);
            try { using var parent = Process.GetProcessById(exited.ProcessId); Assert.True(parent.HasExited); }
            catch (ArgumentException) { } // No live process exists for the exited owned parent.
        }
        finally
        {
            try
            {
            if (File.Exists(childRecord) && new FileInfo(childRecord).Length <= 1024)
            {
                using var record = JsonDocument.Parse(File.ReadAllText(childRecord));
                int pid = record.RootElement.GetProperty("Pid").GetInt32();
                long start = record.RootElement.GetProperty("StartTicks").GetInt64();
                try
                {
                    using var child = Process.GetProcessById(pid);
                    if (!child.HasExited && child.StartTime.ToUniversalTime().Ticks == start && string.Equals(child.MainModule?.FileName, fixture, StringComparison.OrdinalIgnoreCase))
                    {
                        // Verify identity before releasing it, avoiding an exit/MainModule race.
                        release.Set();
                        try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)); }
                        catch (TimeoutException) { child.Kill(entireProcessTree: true); await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)); }
                    }
                }
                catch (ArgumentException) { } // The exact owned child has already exited.
            }
            release.Set();
            try { await operation.WaitAsync(TimeSpan.FromSeconds(5)); } catch (ToolException) { }
            }
            finally { release.Set(); Trace(observations); }
        }
    }
}
