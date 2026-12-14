using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using Xunit.Abstractions;

namespace CtxDrop.Tests;

[CollectionDefinition("Process deadline timing", DisableParallelization = true)]
public class ProcessDeadlineTimingCollection { }

[Collection("Process deadline timing")]
public class ProcessLimitsTests
{
    readonly ITestOutputHelper _output;
    public ProcessLimitsTests(ITestOutputHelper output) => _output = output;
    static string Command => Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool PeekNamedPipe(SafeFileHandle pipe, [Out] byte[] buffer, uint size,
        out uint bytesRead, out uint bytesAvailable, out uint bytesLeft);

    static void AssertPipeMarker(Stream stream, string marker)
    {
        var pipe = Assert.IsType<FileStream>(stream);
        var buffer = new byte[256];
        // The preparation delegate runs before either pump. Borrow the handle without
        // consuming data or closing it; cancellation need not deliver buffered callbacks.
        bool success = PeekNamedPipe(pipe.SafeFileHandle, buffer, (uint)buffer.Length, out uint count, out _, out _);
        int error = Marshal.GetLastPInvokeError();
        Assert.True(success, "Owned redirected pipe peek failed: " + error.ToString(CultureInfo.InvariantCulture));
        Assert.InRange(count, 1U, (uint)buffer.Length);
        Assert.Contains(marker, Encoding.UTF8.GetString(buffer, 0, (int)count).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
    }

    static async Task WaitReadyAsync(WaitHandle ready, CancellationToken ct)
    {
        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancel = ct.Register(() => signal.TrySetCanceled(ct));
        var registration = ThreadPool.RegisterWaitForSingleObject(ready,
            static (state, _) => ((TaskCompletionSource)state!).TrySetResult(), signal, Timeout.Infinite, executeOnlyOnce: true);
        try { await signal.Task; }
        finally { registration.Unregister(null); }
    }

    static Process? ExactChild(string childRecord, string fixture)
    {
        if (!File.Exists(childRecord) || new FileInfo(childRecord).Length > 1024) return null;
        using var record = JsonDocument.Parse(File.ReadAllText(childRecord));
        int pid = record.RootElement.GetProperty("Pid").GetInt32();
        long start = record.RootElement.GetProperty("StartTicks").GetInt64();
        Process? child = null;
        try
        {
            child = Process.GetProcessById(pid);
            if (!child.HasExited && child.StartTime.ToUniversalTime().Ticks == start && string.Equals(child.MainModule?.FileName, fixture, StringComparison.OrdinalIgnoreCase))
            {
                _ = child.Handle; // Retain the exact owned process handle through cleanup.
                return child;
            }
        }
        catch (ArgumentException) { } // The exact owned child has already exited.
        catch (System.ComponentModel.Win32Exception) when (child?.HasExited == true) { }
        child?.Dispose();
        return null;
    }

    static async Task CleanupChildAsync(string childRecord, string fixture, EventWaitHandle release)
    {
        try
        {
            using var child = ExactChild(childRecord, fixture);
            release.Set();
            if (child is not null)
            {
                try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)); }
                catch (TimeoutException) { child.Kill(entireProcessTree: true); await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)); }
            }
        }
        finally { release.Set(); }
    }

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
        var outputError = await Assert.ThrowsAsync<ToolException>(() => ProcessRunner.RunAsync(Command,
            ["/d", "/c", "for /L %i in (1,1,10000) do @<nul set /p =0123456789"], null, null, TimeSpan.FromSeconds(30), CancellationToken.None,
            limits: new(TimeSpan.FromSeconds(30), 10000, 100)));
        Assert.Equal("The external tool exceeded the line length limit.", outputError.Message);
        var error = await Assert.ThrowsAsync<ToolException>(() => ProcessRunner.RunAsync(Command, ["/d", "/c", "echo value"],
            _ => throw new ToolException("callback refused"), null, null, CancellationToken.None, limits: new(TimeSpan.FromSeconds(30))));
        Assert.Equal("callback refused", error.Message);
    }

    [Fact]
    public async Task Invalid_limits_are_rejected_before_start()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ProcessRunner.RunAsync("not-an-executable", [], null, null, null, CancellationToken.None,
            limits: new(TimeSpan.Zero)));
    }

    [Fact]
    public async Task Wall_deadline_callback_can_request_stop_without_joining_itself()
    {
        var ready = new TaskCompletionSource<ProcessRunner.WallClockDeadline>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopRequested = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        var deadline = new ProcessRunner.WallClockDeadline(TimeSpan.FromMilliseconds(1), () =>
        {
            Task stop = ready.Task.GetAwaiter().GetResult().StopAsync();
            stopRequested.TrySetResult(stop);
        });
        ready.SetResult(deadline);
        TimeSpan watchdog = TimeSpan.FromSeconds(5);
        Task requested = await stopRequested.Task.WaitAsync(watchdog);
        await requested.WaitAsync(watchdog);
        await deadline.DisposeAsync().AsTask().WaitAsync(watchdog);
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
        using var whole = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        bool preparedParentExited = false;
        Process? ownedChild = null;
        var stdoutChild = new ConcurrentQueue<string>();
        var stderrChild = new ConcurrentQueue<string>();
        var operation = ProcessRunner.RunObservedAsync(fixture, ["parent", token + ".Ready", token + ".Release", childRecord],
            stdoutChild.Enqueue, stderrChild.Enqueue,
            whole.Token, new(TimeSpan.FromMilliseconds(300)), observations.Enqueue, directory.Path,
            async (parent, ct) =>
            {
                using var startup = CancellationTokenSource.CreateLinkedTokenSource(ct);
                startup.CancelAfter(TimeSpan.FromSeconds(7));
                await WaitReadyAsync(ready, startup.Token);
                await parent.WaitForExitAsync(startup.Token);
                Assert.True(parent.HasExited);
                ownedChild = ExactChild(childRecord, fixture);
                Assert.NotNull(ownedChild);
                string childPid = ownedChild.Id.ToString(CultureInfo.InvariantCulture);
                AssertPipeMarker(parent.StandardOutput.BaseStream, "child-ready:" + childPid);
                AssertPipeMarker(parent.StandardError.BaseStream, "child-error:" + childPid);
                preparedParentExited = true;
            });
        try
        {
            var error = await Assert.ThrowsAsync<ToolException>(() => operation.WaitAsync(whole.Token));
            Assert.Equal("The external tool reached its time limit.", error.Message);
            var phases = observations.ToArray();
            var armed = Assert.Single(phases, p => p.Phase == "wall_armed");
            var prepared = Assert.Single(phases, p => p.Phase == "preparation_complete");
            var deadline = Assert.Single(phases, p => p.Phase == "deadline_entered");
            Assert.True(preparedParentExited && prepared.Timestamp < armed.Timestamp && armed.Timestamp < deadline.Timestamp,
                "Fixture readiness and parent exit must finish before the unchanged drain deadline is armed.");
            var completed = Assert.Single(phases, p => p.Phase == "operation_complete");
            // Check when the deadline fires separately from when Windows completes both pipe reads.
            // A busy runner can delay those continuations without delaying the 300 ms deadline.
            Assert.InRange(Stopwatch.GetElapsedTime(armed.Timestamp, deadline.Timestamp),
                TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1));
            Assert.InRange(Stopwatch.GetElapsedTime(deadline.Timestamp, completed.Timestamp),
                TimeSpan.Zero, TimeSpan.FromSeconds(5));
            Assert.NotNull(ownedChild);
            Assert.False(ownedChild.HasExited);
            string childPid = ownedChild.Id.ToString(CultureInfo.InvariantCulture);
            foreach (var line in stdoutChild.Where(line => line.StartsWith("child-ready:", StringComparison.Ordinal)))
                Assert.Equal("child-ready:" + childPid, line);
            foreach (var line in stderrChild.Where(line => line.StartsWith("child-error:", StringComparison.Ordinal)))
                Assert.Equal("child-error:" + childPid, line);
            try { using var parent = Process.GetProcessById(prepared.ProcessId); Assert.True(parent.HasExited); }
            catch (ArgumentException) { } // No live process exists for the exited owned parent.
        }
        finally
        {
            try
            {
                await CleanupChildAsync(childRecord, fixture, release);
                try { await operation.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (Exception ex) when (ex is ToolException or OperationCanceledException) { }
            }
            finally { release.Set(); ownedChild?.Dispose(); Trace(observations); }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failed_or_canceled_preparation_stops_the_owned_parent_and_child(bool cancel)
    {
        using var directory = new TestDir();
        string fixture = Path.Combine(AppContext.BaseDirectory, "DeadlineFixture", "CtxDrop.ProcessDeadlineFixture.exe");
        Assert.True(File.Exists(fixture));
        string token = @"Local\CtxDrop.Prepare." + Guid.NewGuid().ToString("N");
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, token + ".Ready");
        using var release = new EventWaitHandle(false, EventResetMode.ManualReset, token + ".Release");
        using var whole = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        string childRecord = Path.Combine(directory.Path, "child.json");
        var observations = new ConcurrentQueue<ProcessRunner.Observation>();
        Process? ownedParent = null, ownedChild = null;
        var operation = ProcessRunner.RunObservedAsync(fixture, ["parent-hold", token + ".Ready", token + ".Release", childRecord],
            null, null, whole.Token, new(TimeSpan.FromMilliseconds(300)), observations.Enqueue, directory.Path,
            async (parent, ct) =>
            {
                using var startup = CancellationTokenSource.CreateLinkedTokenSource(ct);
                startup.CancelAfter(TimeSpan.FromSeconds(7));
                await WaitReadyAsync(ready, startup.Token);
                Assert.False(parent.HasExited);
                ownedParent = Process.GetProcessById(parent.Id);
                _ = ownedParent.Handle;
                ownedChild = ExactChild(childRecord, fixture);
                Assert.NotNull(ownedChild);
                if (cancel) { whole.Cancel(); ct.ThrowIfCancellationRequested(); }
                throw new ToolException("owned preparation refused");
            });
        try
        {
            if (cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
            else Assert.Equal("owned preparation refused", (await Assert.ThrowsAsync<ToolException>(() => operation)).Message);
            Assert.NotNull(ownedParent); Assert.NotNull(ownedChild);
            await ownedParent.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2));
            await ownedChild.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2));
            Assert.True(ownedParent.HasExited && ownedChild.HasExited);
            Assert.Contains(observations, p => p.Phase == "preparation_failed");
            Assert.DoesNotContain(observations, p => p.Phase == "wall_armed");
        }
        finally
        {
            try { await CleanupChildAsync(childRecord, fixture, release); }
            finally { ownedParent?.Dispose(); ownedChild?.Dispose(); Trace(observations); }
        }
    }
}
