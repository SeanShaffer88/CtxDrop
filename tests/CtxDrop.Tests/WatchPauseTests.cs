namespace CtxDrop.Tests;

public sealed class WatchPauseTests
{
    static WatchSettings Rule(string folder) => new() { Folder = folder, ActionId = "test" };

    [Fact]
    public async Task Resume_queues_files_added_while_the_watch_was_paused()
    {
        using var dir = new TestDir();
        var ran = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watch = new FolderWatchService(_ => true,
            (path, _) => { ran.TrySetResult(path); return Task.CompletedTask; }, () => true);
        watch.Start(Rule(dir.Path), scanExisting: false);
        watch.Pause();
        Assert.Equal(WatchState.Paused, watch.State);
        var incoming = dir.File("incoming.txt", "contents");

        watch.Resume();
        Assert.Equal(incoming, await ran.Task.WaitAsync(TimeSpan.FromSeconds(8)));
        Assert.Equal(WatchState.Watching, watch.State);
    }

    [Fact]
    public async Task Pausing_does_not_cancel_a_file_run_already_in_progress()
    {
        using var dir = new TestDir();
        dir.File("ready.txt", "contents");
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runToken = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watch = new FolderWatchService(_ => true, async (_, token) =>
        {
            runToken.TrySetResult(token);
            await finish.Task;
        }, () => true);
        watch.StateChanged += () =>
        {
            if (watch.FilesRunThisSession == 1) completed.TrySetResult();
        };
        watch.Start(Rule(dir.Path), scanExisting: true);
        var token = await runToken.Task.WaitAsync(TimeSpan.FromSeconds(8));

        watch.Pause();
        finish.TrySetResult();
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(token.IsCancellationRequested);
        Assert.Equal(WatchState.Paused, watch.State);
        Assert.Equal(1, watch.FilesRunThisSession);
    }
}