namespace CtxDrop.Tests;

public class ProcessLimitsTests
{
    static string Command => Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";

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
        var timer = System.Diagnostics.Stopwatch.StartNew();
        await Assert.ThrowsAsync<ToolException>(() => ProcessRunner.RunAsync(Command,
            ["/d", "/c", "start \"\" /b powershell.exe -NoProfile -NonInteractive -Command \"Start-Sleep -Seconds 3\""],
            null, null, null, CancellationToken.None, limits: new(TimeSpan.FromMilliseconds(300))));
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(2));
    }
}
