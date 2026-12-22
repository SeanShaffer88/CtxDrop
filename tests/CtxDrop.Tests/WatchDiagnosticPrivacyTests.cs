namespace CtxDrop.Tests;

public sealed class WatchDiagnosticPrivacyTests
{
    [Fact]
    public async Task Watch_worker_logs_fixed_events_and_keeps_exact_dispatch_paths()
    {
        using var test = new TestDir();
        var folder = Path.Combine(test.Path, "PRIVATE-WATCH-PATH");
        Directory.CreateDirectory(folder);
        var paths = new[] { "00-skip-secret.txt", "01-check-secret.txt", "02-fail-secret.txt", "03-run-secret.txt" }
            .Select(name => Path.Combine(folder, name)).ToArray();
        foreach (var path in paths) File.WriteAllText(path, "synthetic input");
        string log = Path.Combine(test.Path, "watch.log");
        string? previous = Log.PathOverrideForTests.Value;
        Log.PathOverrideForTests.Value = log;
        var checkedInputs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var dispatched = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            using var watch = new FolderWatchService(path =>
            {
                checkedInputs.Enqueue(path);
                if (path == paths[0]) return false;
                if (path == paths[1]) throw new IOException("PRIVATE-CHECK-TEXT: " + path + "\r\nINJECTED-LINE");
                return true;
            }, (path, _) =>
            {
                dispatched.Enqueue(path);
                if (path == paths[2]) throw new IOException("PRIVATE-RUN-TEXT: " + path + "\r\nINJECTED-LINE");
                done.TrySetResult();
                return Task.CompletedTask;
            }, () => true);
            watch.Start(new WatchSettings { Folder = folder, ActionId = "test" }, scanExisting: true);
            await done.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(paths, checkedInputs.ToArray());
            Assert.Equal(paths[2..], dispatched.ToArray());
            string[] lines = File.ReadAllLines(log);
            Assert.Contains(lines, line => line.Contains("watch_event code=FileSkipped", StringComparison.Ordinal));
            Assert.Contains(lines, line => line.Contains("watch_event code=CheckFailed exception=IOException", StringComparison.Ordinal));
            Assert.Contains(lines, line => line.Contains("watch_event code=ProcessFailed exception=IOException", StringComparison.Ordinal));
            Assert.Equal(2, lines.Count(line => line.Contains("watch_event code=FileRunning", StringComparison.Ordinal)));
            foreach (string forbidden in paths.Select(Path.GetFileName).OfType<string>()
                .Concat([folder, "PRIVATE-CHECK-TEXT", "PRIVATE-RUN-TEXT", "INJECTED-LINE"]))
                Assert.DoesNotContain(forbidden, string.Join("\n", lines));
            Assert.All(paths, path => Assert.Equal("synthetic input", File.ReadAllText(path)));
        }
        finally { Log.PathOverrideForTests.Value = previous; }
    }

    [Fact]
    public async Task Injected_watcher_error_restarts_subscription_without_logging_private_text()
    {
        using var test = new TestDir();
        string folder = Path.Combine(test.Path, "PRIVATE-RESTART-FOLDER");
        Directory.CreateDirectory(folder);
        string log = Path.Combine(test.Path, "restart.log");
        string? previous = Log.PathOverrideForTests.Value;
        Log.PathOverrideForTests.Value = log;
        var ran = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            using var watch = new FolderWatchService(_ => true,
                (path, _) => { ran.TrySetResult(path); return Task.CompletedTask; }, () => true);
            watch.Start(new WatchSettings { Folder = folder, ActionId = "test" }, scanExisting: false);
            // Inject the same error callback the native FileSystemWatcher uses. Do not
            // claim that an actual OS overflow occurred. The new subscription is real.
            var callback = typeof(FolderWatchService).GetMethod("OnWatcherError",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(callback);
            callback.Invoke(watch, [new IOException("PRIVATE-WATCHER-ERROR " + folder)]);
            Assert.Equal(WatchState.Watching, watch.State);
            string file = Path.Combine(folder, "private-result.txt");
            File.WriteAllText(file, "original");
            Assert.Equal(file, await ran.Task.WaitAsync(TimeSpan.FromSeconds(15)));
            string content = File.ReadAllText(log);
            Assert.Contains("watch_event code=WatcherError exception=IOException", content);
            Assert.Contains("watch_event code=WatcherRestarted", content);
            Assert.DoesNotContain(folder, content);
            Assert.DoesNotContain("private-result.txt", content);
            Assert.DoesNotContain("PRIVATE-WATCHER-ERROR", content);
        }
        finally { Log.PathOverrideForTests.Value = previous; }
    }
}
