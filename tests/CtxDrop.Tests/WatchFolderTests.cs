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
    public void Watch_output_dir_is_a_subfolder_of_the_watched_folder()
    {
        var folder = Path.Combine("C:", "watch");
        Assert.Equal(Path.Combine(folder, "CtxDrop output"), WatchFiles.WatchOutputDir(folder));
    }

    [Fact]
    public void Watch_output_check_matches_only_paths_inside_the_output_subfolder()
    {
        var folder = Path.Combine("C:", "watch");
        Assert.True(WatchFiles.IsWatchOutput(folder, Path.Combine(folder, "CtxDrop output", "a.png")));
        Assert.True(WatchFiles.IsWatchOutput(folder, Path.Combine(folder, "CtxDrop output", "deep", "a.png")));
        // A plain file in the watched folder is an input, not an output.
        Assert.False(WatchFiles.IsWatchOutput(folder, Path.Combine(folder, "a.png")));
        // The same folder name under another root is not this watch's output.
        Assert.False(WatchFiles.IsWatchOutput(folder, Path.Combine("C:", "elsewhere", "CtxDrop output", "a.png")));
        // A sibling folder that only shares the name prefix is not the output folder.
        Assert.False(WatchFiles.IsWatchOutput(folder, Path.Combine(folder, "CtxDrop output2", "a.png")));
    }

    [Fact]
    public void Match_takes_every_file_when_the_list_is_empty()
    {
        Assert.True(WatchFiles.Matches("", "a.png"));
        Assert.True(WatchFiles.Matches(null, "a.png"));
        Assert.True(WatchFiles.Matches("  ", Path.Combine("x", "b.txt")));
    }

    [Fact]
    public void Match_takes_an_extension_in_any_case()
    {
        Assert.True(WatchFiles.Matches(".png", "a.png"));
        Assert.True(WatchFiles.Matches(".PNG", "a.png"));
        Assert.True(WatchFiles.Matches(".png", "a.PNG"));
        Assert.False(WatchFiles.Matches(".png", "a.jpg"));
        Assert.False(WatchFiles.Matches(".png", "a.png.bak"));
    }

    [Fact]
    public void Match_takes_a_name_pattern()
    {
        Assert.True(WatchFiles.Matches("IMG_*", "IMG_0001.jpg"));
        Assert.True(WatchFiles.Matches("img_*", "IMG_0001.jpg"));
        Assert.False(WatchFiles.Matches("IMG_*", "VID_0001.jpg"));
        Assert.True(WatchFiles.Matches("IMG_????.jpg", "IMG_0001.jpg"));
        Assert.False(WatchFiles.Matches("IMG_????.jpg", "IMG_001.jpg"));
        // A pattern that names an extension works too; it is matched on the name.
        Assert.True(WatchFiles.Matches("*.png", "a.png"));
        Assert.False(WatchFiles.Matches("*.png", "a.jpg"));
    }

    [Fact]
    public void Match_takes_any_entry_of_a_mixed_list()
    {
        Assert.True(WatchFiles.Matches(".png, IMG_*", "a.png"));
        Assert.True(WatchFiles.Matches(".png, IMG_*", "IMG_1.txt"));
        Assert.False(WatchFiles.Matches(".png, IMG_*", "a.txt"));
        Assert.True(WatchFiles.Matches(" , .jpg ,", "a.jpg"));
    }

    [Fact]
    public void Preview_rows_follow_the_match_then_the_action()
    {
        using var dir = new TestDir();
        dir.Png("a.png", 8, 8);
        dir.File("b.txt", "hello");
        dir.Png("c.png", 8, 8);
        var settings = Make.Settings();
        var half = ActionRegistry.Create(settings).First(a => a.Id == "image.half");

        var rows = WatchFiles.Preview(dir.Path, ".png", half, settings);
        Assert.Equal(3, rows.Count);
        Assert.True(rows[0].Accepted);
        Assert.Equal(WatchFiles.WatchOutputDir(dir.Path), rows[0].OutputDir);
        // The text file never reaches the action: the match list turns it away.
        Assert.False(rows[1].Accepted);
        Assert.Equal("match", rows[1].SkipReason);
        Assert.True(rows[2].Accepted);

        // With no match list, the same text file is the action's call.
        var open = WatchFiles.Preview(dir.Path, "", half, settings);
        Assert.False(open[1].Accepted);
        Assert.Equal("action", open[1].SkipReason);
    }

    static string NoisyImage(TestDir dir, string name, bool bmp)
    {
        // Random blocks: a photo-like file whose JPG stays far smaller than the
        // source, so Compress keeps its output instead of skipping it as no gain.
        using var bitmap = new Bitmap(512, 512);
        var rnd = new Random(7);
        for (int y = 0; y < bitmap.Height; y += 2)
            for (int x = 0; x < bitmap.Width; x += 2)
                bitmap.SetPixel(x, y, Color.FromArgb(rnd.Next(256), rnd.Next(256), rnd.Next(256)));
        var path = Path.Combine(dir.Path, name);
        bitmap.Save(path, bmp ? System.Drawing.Imaging.ImageFormat.Bmp : System.Drawing.Imaging.ImageFormat.Png);
        return path;
    }

    [Fact]
    public void Planned_names_agree_with_the_job_naming_path()
    {
        using var dir = new TestDir();
        var aPng = NoisyImage(dir, "a.png", bmp: false);
        var aBmp = NoisyImage(dir, "a.bmp", bmp: true);
        var outDir = WatchFiles.WatchOutputDir(dir.Path);
        Directory.CreateDirectory(outDir);
        File.WriteAllText(Path.Combine(outDir, "a_small.jpg"), "taken");
        var settings = Make.Settings();
        settings.OutputLocation = "folder";
        settings.OutputFolder = outDir;

        // Plan first, the way the preview does: nothing is reserved or written.
        var plan = new OutputNamePlan(new OutputPlanner(settings));
        var planned = new List<string>();
        foreach (var path in new[] { aPng, aBmp })
        {
            var item = Make.Item(path, dir.Path);
            planned.Add(Path.GetFileName(plan.Plan(item.Dir, PlannedName.FromSuffix(item, "_small", ".jpg"))));
        }

        // Then the run's own naming path, one context per file as the runner makes them.
        var named = new List<string>();
        foreach (var path in new[] { aPng, aBmp })
        {
            var item = Make.Item(path, dir.Path);
            var ctx = new JobContext
            {
                Items = [item], Params = Make.NoParams, Settings = settings, Tools = new Tools(null),
                Progress = new Recorder(), Planner = new OutputPlanner(settings),
            };
            named.Add(Path.GetFileName(ctx.NewSuffixed("_small", ".jpg").FinalPath));
        }

        // The name on disk moves both to _2; the second file of the pair moves to _3.
        Assert.Equal(["a_small_2.jpg", "a_small_3.jpg"], planned);
        Assert.Equal(planned, named);
    }

    [Fact]
    public void Preview_names_outputs_and_marks_collisions()
    {
        using var dir = new TestDir();
        NoisyImage(dir, "a.png", bmp: false);
        NoisyImage(dir, "a.bmp", bmp: true);
        NoisyImage(dir, "b.png", bmp: false);
        dir.File("c.txt", "hello");
        var outDir = WatchFiles.WatchOutputDir(dir.Path);
        Directory.CreateDirectory(outDir);
        File.WriteAllText(Path.Combine(outDir, "b_small.jpg"), "taken");
        var settings = Make.Settings();
        var compress = ActionRegistry.Create(settings).First(a => a.Id == "image.compress");

        var rows = WatchFiles.Preview(dir.Path, "", compress, settings);
        Assert.Equal(4, rows.Count);
        var byName = rows.ToDictionary(r => r.Name);
        // Two files plan the same output name: the later one shows its suffixed name.
        Assert.Equal("a_small.jpg", byName["a.bmp"].OutputName);
        Assert.False(byName["a.bmp"].Collision);
        Assert.Equal("a_small_2.jpg", byName["a.png"].OutputName);
        Assert.True(byName["a.png"].Collision);
        // A name already in the output folder: the preview shows the moved name.
        Assert.Equal("b_small_2.jpg", byName["b.png"].OutputName);
        Assert.True(byName["b.png"].Collision);
        // The text file is the action's call, as before.
        Assert.False(byName["c.txt"].Accepted);
        Assert.Equal("action", byName["c.txt"].SkipReason);

        // The match list still turns files away before the action sees them.
        var matched = WatchFiles.Preview(dir.Path, ".png", compress, settings);
        Assert.Equal("match", matched.ToDictionary(r => r.Name)["a.bmp"].SkipReason);
    }

    [Fact]
    public async Task Preview_names_match_what_the_run_produces()
    {
        using var dir = new TestDir();
        var aPng = NoisyImage(dir, "a.png", bmp: false);
        var aBmp = NoisyImage(dir, "a.bmp", bmp: true);
        var settings = Make.Settings();
        var compress = ActionRegistry.Create(settings).First(a => a.Id == "image.compress");

        var rows = WatchFiles.Preview(dir.Path, "", compress, settings);
        var planned = rows.Where(r => r.Accepted).ToDictionary(r => r.Name, r => r.OutputName!);
        Assert.Equal(2, planned.Count);

        // The real run, one file at a time as the watch runs arrivals, into the
        // same output folder the preview planned against.
        var outDir = WatchFiles.WatchOutputDir(dir.Path);
        var produced = new Dictionary<string, string>();
        foreach (var path in new[] { aBmp, aPng })
        {
            var r = await Automation.RunAsync(
                new Automation.RunRequest("image.compress", [path], new Dictionary<string, string>(), outDir),
                Make.Settings(), null, CancellationToken.None);
            Assert.True(r["ok"]!.GetValue<bool>());
            produced[Path.GetFileName(path)] = Path.GetFileName(r["outputs"]![0]!.GetValue<string>());
        }
        Assert.Equal(planned, produced);
    }

    [Fact]
    public void Watch_rules_round_trip_through_json()
    {
        var s = new Settings
        {
            WatchRules =
            [
                new WatchSettings { Enabled = true, Folder = @"C:\watch", ActionId = "image.half", Preset = "p1", Match = " .png, IMG_* " },
                new WatchSettings { Enabled = false, Folder = @"D:\drop", ActionId = "text.upper" },
            ],
        };
        var json = JsonSerializer.Serialize(s, SettingsStore.Options);
        var back = JsonSerializer.Deserialize<Settings>(json, SettingsStore.Options)!;
        back.Normalize();
        Assert.Equal(2, back.WatchRules.Count);
        Assert.True(back.WatchRules[0].Enabled);
        Assert.Equal(@"C:\watch", back.WatchRules[0].Folder);
        Assert.Equal("image.half", back.WatchRules[0].ActionId);
        Assert.Equal("p1", back.WatchRules[0].Preset);
        Assert.Equal(".png, IMG_*", back.WatchRules[0].Match);
        Assert.Equal("", back.WatchRules[1].Match);
        Assert.False(back.WatchRules[1].Enabled);
        Assert.Equal(@"D:\drop", back.WatchRules[1].Folder);
        // The legacy single-rule shape is never written back.
        Assert.Null(back.Watch);
        Assert.DoesNotContain("\"watch\":", json);
    }

    [Fact]
    public void Single_rule_config_migrates_to_a_one_rule_list()
    {
        // The shape v0.17.0 wrote: one "watch" object, no "watchRules".
        const string oldJson = """
            { "watch": { "enabled": true, "folder": "C:\\watch", "actionId": "image.half", "preset": "p1" } }
            """;
        var s = JsonSerializer.Deserialize<Settings>(oldJson, SettingsStore.Options)!;
        s.Normalize();
        var rule = Assert.Single(s.WatchRules);
        Assert.True(rule.Enabled);
        Assert.Equal(@"C:\watch", rule.Folder);
        Assert.Equal("image.half", rule.ActionId);
        Assert.Equal("p1", rule.Preset);
        Assert.Null(s.Watch);

        // Saving after the migration writes the list shape only.
        var saved = JsonSerializer.Serialize(s, SettingsStore.Options);
        Assert.Contains("\"watchRules\"", saved);
        Assert.DoesNotContain("\"watch\":", saved);
    }

    [Fact]
    public void Unused_single_rule_config_migrates_to_an_empty_list()
    {
        // A v0.17.0 config whose watch was never set up still holds the default object.
        const string oldJson = """{ "watch": { "enabled": false, "folder": "", "actionId": "" } }""";
        var s = JsonSerializer.Deserialize<Settings>(oldJson, SettingsStore.Options)!;
        s.Normalize();
        Assert.Empty(s.WatchRules);
        Assert.Null(s.Watch);
    }

    [Fact]
    public void Watch_rules_fall_back_to_off_and_clean_up()
    {
        var s = new Settings
        {
            WatchRules =
            [
                new WatchSettings { Enabled = true, Folder = " ", ActionId = "" },
                new WatchSettings { Enabled = true, Folder = @"C:\w", ActionId = "image.half", Preset = "  " },
            ],
        };
        s.Normalize();
        Assert.False(s.WatchRules[0].Enabled);
        Assert.True(s.WatchRules[1].Enabled);
        Assert.Null(s.WatchRules[1].Preset);

        var noRules = new Settings { WatchRules = null! };
        noRules.Normalize();
        Assert.NotNull(noRules.WatchRules);
        Assert.Empty(noRules.WatchRules);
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
    public async Task Rules_run_side_by_side_and_a_missing_folder_pauses_only_its_rule()
    {
        using var dir = new TestDir();
        var first = dir.File(Path.Combine("a", "one.txt"), "one");
        var folderA = Path.Combine(dir.Path, "a");
        var folderB = Path.Combine(dir.Path, "b");
        var ranA = new List<string>();
        var ranB = new List<string>();
        using var svcA = new FolderWatchService(
            _ => true,
            (p, _) => { lock (ranA) ranA.Add(p); return Task.CompletedTask; },
            () => true);
        using var svcB = new FolderWatchService(
            _ => true,
            (p, _) => { lock (ranB) ranB.Add(p); return Task.CompletedTask; },
            () => true);
        svcA.Start(Rule(folderA), scanExisting: true);
        svcB.Start(Rule(folderB), scanExisting: false);
        await WaitFor(() => svcA.FilesRunThisSession == 1);
        Assert.Equal([first], ranA);
        Assert.Equal(WatchState.Watching, svcA.State);
        Assert.Equal(WatchState.FolderMissing, svcB.State);

        Directory.CreateDirectory(folderB);
        await WaitFor(() => svcB.State == WatchState.Watching);
        var second = dir.File(Path.Combine("b", "two.txt"), "two");
        await WaitFor(() => svcB.FilesRunThisSession == 1);
        Assert.Equal([second], ranB);
        Assert.Equal(1, svcA.FilesRunThisSession);
    }

    [Fact]
    public async Task Service_never_runs_files_from_the_output_subfolder()
    {
        using var dir = new TestDir();
        Directory.CreateDirectory(WatchFiles.WatchOutputDir(dir.Path));
        using var svc = new FolderWatchService(
            _ => true,
            (_, _) => throw new InvalidOperationException("must not run"),
            () => true);
        svc.Start(Rule(dir.Path), scanExisting: false);
        dir.File(Path.Combine("CtxDrop output", "a.txt"), "hello");
        await Task.Delay(3000);
        Assert.Equal(0, svc.FilesRunThisSession);
        Assert.Equal(WatchState.Watching, svc.State);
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
