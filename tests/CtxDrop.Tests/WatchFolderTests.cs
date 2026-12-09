using System.Text.Json;
using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

/// <summary>
/// The watch folder, tested without a window: the readiness rule (a file runs when
/// its size holds still), the accept filter, the settings round-trip and fallbacks,
/// and the service loop driven by the startup scan and by real watcher events.
/// </summary>
public class WatchFolderTests
{
    static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(500);
    static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
    static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Stability_needs_one_quiet_interval_at_one_size()
    {
        var s = new FileStability(Quiet, Limit);
        Assert.Equal(FileStability.Verdict.Waiting, s.Sample(100, T0));
        Assert.Equal(FileStability.Verdict.Waiting, s.Sample(100, T0 + TimeSpan.FromMilliseconds(400)));
        Assert.Equal(FileStability.Verdict.Ready, s.Sample(100, T0 + TimeSpan.FromMilliseconds(500)));
    }

    [Fact]
    public void Stability_restarts_the_quiet_wait_when_the_size_changes()
    {
        var s = new FileStability(Quiet, Limit);
        Assert.Equal(FileStability.Verdict.Waiting, s.Sample(100, T0));
        Assert.Equal(FileStability.Verdict.Waiting, s.Sample(200, T0 + TimeSpan.FromMilliseconds(400)));
        Assert.Equal(FileStability.Verdict.Waiting, s.Sample(200, T0 + TimeSpan.FromMilliseconds(800)));
        Assert.Equal(FileStability.Verdict.Ready, s.Sample(200, T0 + TimeSpan.FromMilliseconds(900)));
    }

    [Fact]
    public void Stability_gives_up_after_the_timeout()
    {
        var s = new FileStability(Quiet, Limit);
        Assert.Equal(FileStability.Verdict.Waiting, s.Sample(1, T0));
        var verdict = FileStability.Verdict.Waiting;
        for (int i = 1; i <= 40 && verdict == FileStability.Verdict.Waiting; i++)
            verdict = s.Sample(1 + i, T0 + TimeSpan.FromSeconds(i));
        Assert.Equal(FileStability.Verdict.TimedOut, verdict);
    }

    [Fact]
    public void Stability_times_out_when_the_quiet_interval_never_fits()
    {
        var s = new FileStability(TimeSpan.FromSeconds(60), Limit);
        Assert.Equal(FileStability.Verdict.Waiting, s.Sample(7, T0));
        Assert.Equal(FileStability.Verdict.TimedOut, s.Sample(7, T0 + TimeSpan.FromSeconds(31)));
    }

    [Fact]
    public void Top_level_files_skips_subfolders_and_missing_folders()
    {
        using var dir = new TestDir();
        var a = dir.File("a.txt", "a");
        var b = dir.File("b.txt", "b");
        dir.File(Path.Combine("sub", "c.txt"), "c");
        Assert.Equal([a, b], WatchFiles.TopLevelFiles(dir.Path));
        Assert.Empty(WatchFiles.TopLevelFiles(Path.Combine(dir.Path, "nope")));
    }

    [Fact]
    public void Accept_filter_needs_a_handler_and_a_matching_file()
    {
        using var dir = new TestDir();
        var settings = Make.Settings();
        var actions = ActionRegistry.Create(settings);
        var half = actions.First(a => a.Id == "image.half");
        var notepad = actions.First(a => a.Id == "text.notepad");
        var png = Make.Item(dir.Png("a.png", 8, 8), dir.Path);
        var txt = Make.Item(dir.File("a.txt", "hello"), dir.Path);

        Assert.True(WatchFiles.Accepts(half, png));
        Assert.False(WatchFiles.Accepts(half, txt));
        // "Open in Notepad" takes the text file but has no background handler: never a watch action.
        Assert.False(WatchFiles.Accepts(notepad, txt));
    }

    [Fact]
    public void Watch_settings_round_trip_and_fall_back_to_off()
    {
        var s = new Settings
        {
            Watch = new WatchSettings { Enabled = true, Folder = @"C:\watch", ActionId = "image.half", Preset = "p1" },
        };
        var json = JsonSerializer.Serialize(s, SettingsStore.Options);
        var back = JsonSerializer.Deserialize<Settings>(json, SettingsStore.Options)!;
        back.Normalize();
        Assert.True(back.Watch.Enabled);
        Assert.Equal(@"C:\watch", back.Watch.Folder);
        Assert.Equal("image.half", back.Watch.ActionId);
        Assert.Equal("p1", back.Watch.Preset);

        var broken = new Settings { Watch = new WatchSettings { Enabled = true, Folder = " ", ActionId = "" } };
        broken.Normalize();
        Assert.False(broken.Watch.Enabled);

        var blankPreset = new Settings
        {
            Watch = new WatchSettings { Enabled = true, Folder = @"C:\w", ActionId = "image.half", Preset = "  " },
        };
        blankPreset.Normalize();
        Assert.Null(blankPreset.Watch.Preset);

        var noWatch = new Settings { Watch = null! };
        noWatch.Normalize();
        Assert.NotNull(noWatch.Watch);
        Assert.False(noWatch.Watch.Enabled);
    }

    static WatchSettings Rule(string folder) => new() { Enabled = true, Folder = folder, ActionId = "any.action" };

    static async Task WaitFor(Func<bool> done, int seconds = 20)
    {
        for (int i = 0; i < seconds * 10 && !done(); i++) await Task.Delay(100);
        Assert.True(done(), "the watch did not get there in time");
    }

    [Fact]
    public async Task Service_runs_scanned_files_and_counts_them()
    {
        using var dir = new TestDir();
        var file = dir.File("a.txt", "hello");
        var ran = new List<string>();
        using var svc = new FolderWatchService(
            _ => true,
            (p, _) => { lock (ran) ran.Add(p); return Task.CompletedTask; },
            () => true);
        svc.Start(Rule(dir.Path), scanExisting: true);
        await WaitFor(() => svc.FilesRunThisSession == 1);
        Assert.Equal([file], ran);
        Assert.Equal(WatchState.Watching, svc.State);
    }

    [Fact]
    public async Task Service_without_scan_waits_for_new_files()
    {
        using var dir = new TestDir();
        dir.File("old.txt", "old");
        var ran = new List<string>();
        using var svc = new FolderWatchService(
            _ => true,
            (p, _) => { lock (ran) ran.Add(p); return Task.CompletedTask; },
            () => true);
        svc.Start(Rule(dir.Path), scanExisting: false);
        await Task.Delay(2000);
        Assert.Equal(0, svc.FilesRunThisSession);
        var fresh = dir.File("new.txt", "new");
        await WaitFor(() => svc.FilesRunThisSession == 1);
        Assert.Equal([fresh], ran);
    }

    [Fact]
    public async Task Service_defers_runs_while_the_host_is_busy()
    {
        using var dir = new TestDir();
        dir.File("a.txt", "hello");
        int checks = 0;
        using var svc = new FolderWatchService(
            _ => true,
            (_, _) => Task.CompletedTask,
            () => Interlocked.Increment(ref checks) > 3);
        svc.Start(Rule(dir.Path), scanExisting: true);
        await WaitFor(() => svc.FilesRunThisSession == 1);
        Assert.True(checks > 3, "the run should have waited for the host");
    }

    [Fact]
    public async Task Service_pauses_when_the_folder_is_missing_and_resumes_when_it_returns()
    {
        using var dir = new TestDir();
        var folder = Path.Combine(dir.Path, "watched");
        using var svc = new FolderWatchService(_ => true, (_, _) => Task.CompletedTask, () => true);
        svc.Start(Rule(folder), scanExisting: false);
        Assert.Equal(WatchState.FolderMissing, svc.State);
        Directory.CreateDirectory(folder);
        await WaitFor(() => svc.State == WatchState.Watching);
    }

    [Fact]
    public async Task Service_skips_files_the_filter_rejects_and_keeps_watching()
    {
        using var dir = new TestDir();
        dir.File("a.txt", "hello");
        using var svc = new FolderWatchService(
            _ => false,
            (_, _) => throw new InvalidOperationException("must not run"),
            () => true);
        svc.Start(Rule(dir.Path), scanExisting: true);
        await Task.Delay(3000);
        Assert.Equal(0, svc.FilesRunThisSession);
        Assert.Equal(WatchState.Watching, svc.State);
    }
}
