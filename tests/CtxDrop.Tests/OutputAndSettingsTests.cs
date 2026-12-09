namespace CtxDrop.Tests;

public class OutputPlannerTests
{
    [Fact]
    public void Collisions_GetNumberedNames_AndNothingIsOverwritten()
    {
        using var d = new TestDir();
        d.File("clip.gif", "existing");
        var planner = new OutputPlanner(Make.Settings());

        var t1 = planner.Reserve(d.Path, "clip", ".gif");
        var t2 = planner.Reserve(d.Path, "clip", ".gif"); // reserved but not yet written: must not reuse
        Assert.Equal(Path.Combine(d.Path, "clip_2.gif"), t1.FinalPath);
        Assert.Equal(Path.Combine(d.Path, "clip_3.gif"), t2.FinalPath);
        Assert.EndsWith(".partial.gif", t1.TempPath);
        OutputPlanner.Release(t1);
        OutputPlanner.Release(t2);
    }

    [Fact]
    public void Commit_RenamesTemp_Discard_RemovesIt()
    {
        using var d = new TestDir();
        var planner = new OutputPlanner(Make.Settings());
        var good = planner.Reserve(d.Path, "out", ".txt");
        File.WriteAllText(good.TempPath, "ok");
        OutputPlanner.Commit(good);
        Assert.True(File.Exists(good.FinalPath));
        Assert.False(File.Exists(good.TempPath));

        var bad = planner.Reserve(d.Path, "out", ".txt");
        File.WriteAllText(bad.TempPath, "partial");
        OutputPlanner.Discard(bad);
        Assert.False(File.Exists(bad.TempPath));
        Assert.False(File.Exists(bad.FinalPath));
        OutputPlanner.Release(good); OutputPlanner.Release(bad);
    }

    [Fact]
    public void EmptyOutput_IsRejected()
    {
        using var d = new TestDir();
        var t = new OutputPlanner(Make.Settings()).Reserve(d.Path, "x", ".bin");
        File.WriteAllBytes(t.TempPath, []);
        Assert.Throws<ToolException>(() => OutputPlanner.Commit(t));
        OutputPlanner.Release(t);
    }

    [Fact]
    public void Subfolder_Mode_And_SafeStems()
    {
        using var d = new TestDir();
        var s = Make.Settings();
        s.OutputLocation = "subfolder";
        var t = new OutputPlanner(s).Reserve(d.Path, "a:b*c?", ".png");
        Assert.Equal(Path.Combine(d.Path, "CtxDrop", "a_b_c_.png"), t.FinalPath);
        OutputPlanner.Release(t);
    }

    [Fact]
    public void ReadOnlyFolder_FallsBack()
    {
        var s = Make.Settings();
        s.OutputLocation = "folder";
        s.OutputFolder = @"Z:\definitely\not\a\real\drive";
        var (dir, fallback) = new OutputPlanner(s).ResolveDir(@"C:\whatever");
        Assert.True(fallback);
        Assert.Equal(OutputPlanner.FallbackDir, dir);
    }
}

public class SettingsTests
{
    [Fact]
    public void DropTargetPositionAndLock_RoundTrip()
    {
        using var d = new TestDir();
        var file = Path.Combine(d.Path, "config.json");
        var (s, warning) = SettingsStore.Load(file);   // creates defaults
        Assert.Null(warning);
        Assert.True(File.Exists(file));
        Assert.Null(s.DropTarget.X);

        SettingsStore.Update(x => { x.DropTarget.X = 1500; x.DropTarget.Y = -300; x.DropTarget.Locked = true; }, file);

        var (again, _) = SettingsStore.Load(file);
        Assert.Equal(1500, again.DropTarget.X);
        Assert.Equal(-300, again.DropTarget.Y);
        Assert.True(again.DropTarget.Locked);
        Assert.Contains("\"dropTarget\"", File.ReadAllText(file));
    }

    [Fact]
    public void DropBoxStyleAndSize_RoundTrip()
    {
        using var d = new TestDir();
        var file = Path.Combine(d.Path, "config.json");
        SettingsStore.Load(file); // creates defaults
        SettingsStore.Update(x => { x.DropTarget.Style = "pill"; x.DropTarget.Width = 200; x.DropTarget.Height = 150; }, file);

        var (again, _) = SettingsStore.Load(file);
        Assert.Equal("pill", again.DropTarget.Style);
        Assert.Equal(200, again.DropTarget.Width);
        Assert.Equal(150, again.DropTarget.Height);
    }

    [Fact]
    public void DropBoxStyleAndSize_FallBackAndClampOnLoad()
    {
        using var d = new TestDir();
        var file = d.File("config.json", "{ \"dropTarget\": { \"style\": \"weird\", \"width\": 10, \"height\": 99999 } }");
        var (s, warning) = SettingsStore.Load(file);
        Assert.Null(warning);
        Assert.Equal(DropBoxStyle.Classic, s.DropTarget.Style);
        Assert.Equal(DropBoxStyle.MinSize, s.DropTarget.Width);
        Assert.Equal(DropBoxStyle.MaxSize, s.DropTarget.Height);
    }

    [Fact]
    public void DropBoxStyle_Mapping()
    {
        Assert.Equal("classic", DropBoxStyle.Normalize(null));
        Assert.Equal("classic", DropBoxStyle.Normalize("nope"));
        Assert.Equal("pill", DropBoxStyle.Normalize(" PILL "));
        Assert.Equal(DropBoxStyle.MinSize, DropBoxStyle.ClampSize(1));
        Assert.Equal(DropBoxStyle.MaxSize, DropBoxStyle.ClampSize(100_000));
        Assert.Equal(50f, DropBoxStyle.CornerRadius(DropBoxStyle.Pill, 100, 1.0));
        Assert.Equal(0f, DropBoxStyle.CornerRadius(DropBoxStyle.Ghost, 100, 1.0));
        Assert.Equal(21f, DropBoxStyle.CornerRadius(DropBoxStyle.Classic, 100, 1.5));
        Assert.Equal(24f, DropBoxStyle.CornerRadius(DropBoxStyle.Rounded, 100, 1.0));
        Assert.True(DropBoxStyle.Borderless(DropBoxStyle.Ghost));
        Assert.False(DropBoxStyle.Borderless(DropBoxStyle.Classic));
        Assert.Equal(0.7, DropBoxStyle.IdleOpacityFactor(DropBoxStyle.Ghost));
        Assert.Equal(1.0, DropBoxStyle.IdleOpacityFactor(DropBoxStyle.Rounded));
    }

    [Fact]
    public void BrokenConfig_IsNeverOverwritten()
    {
        using var d = new TestDir();
        var file = d.File("config.json", "{ \"outputLocation\": \"beside\", oops }");
        var (s, warning) = SettingsStore.Load(file);
        Assert.NotNull(warning);
        Assert.True(s.LoadFailed);
        Assert.False(SettingsStore.TrySave(s, file));
        Assert.Equal("config.json has an error (line 1): using defaults, and changes aren't saved until it's fixed.",
            SettingsStore.Update(x => x.DropTarget.Locked = true, file));
        Assert.Contains("oops", File.ReadAllText(file));
    }

    [Fact]
    public void Update_says_whether_the_change_was_saved()
    {
        using var d = new TestDir();
        var file = d.File("config.json", "{}");
        Assert.Null(SettingsStore.Update(x => x.Theme = "dark", file));
        Assert.Equal("dark", SettingsStore.Load(file).Settings.Theme);

        // A file that can't be written (read-only) is reported, not ignored.
        File.SetAttributes(file, FileAttributes.ReadOnly);
        try
        {
            var why = SettingsStore.Update(x => x.Theme = "light", file);
            Assert.StartsWith("Couldn't write config.json: ", why);
            Assert.Equal("dark", SettingsStore.Load(file).Settings.Theme);
        }
        finally { File.SetAttributes(file, FileAttributes.Normal); }

        // Once the file is fixed, saving works again.
        Assert.Null(SettingsStore.Update(x => x.Theme = "light", file));
        Assert.Equal("light", SettingsStore.Load(file).Settings.Theme);
    }

    [Fact]
    public void CommentsAndTrailingCommas_AreAccepted_AndValuesClamped()
    {
        using var d = new TestDir();
        var file = d.File("config.json", "{\n // mine\n \"maxParallelJobs\": 99, \"outputLocation\": \"SUBFOLDER\",\n}");
        var (s, warning) = SettingsStore.Load(file);
        Assert.Null(warning);
        Assert.Equal(16, s.MaxParallelJobs);
        Assert.Equal("subfolder", s.OutputLocation);
    }

    [Fact]
    public void ParameterPresetsAndTrayPreference_RoundTrip()
    {
        using var d = new TestDir();
        var file = Path.Combine(d.Path, "config.json");
        SettingsStore.Update(s =>
        {
            s.ParameterPresets["video.gif.custom"] = [new ParameterPreset
            {
                Name = "Small web clip",
                Values = new Dictionary<string, string> { ["fps"] = "12", ["width"] = "480" },
            }];
            s.DropTarget.UseSystemTray = true;
        }, file);

        var again = SettingsStore.Load(file).Settings;
        Assert.Equal("Small web clip", Assert.Single(again.ParameterPresets["video.gif.custom"]).Name);
        Assert.Equal("12", again.ParameterPresets["video.gif.custom"][0].Values["fps"]);
        Assert.True(again.DropTarget.UseSystemTray);
    }

    [Fact]
    public void InterruptedRuns_AreSavedAndRemoved()
    {
        using var d = new TestDir();
        var file = Path.Combine(d.Path, "queue.json");
        var run = new PendingRun
        {
            Id = "run-1", ActionId = "file.hash", Paths = [@"C:\photos\a.jpg"],
            Parameters = new Dictionary<string, string> { ["algo"] = "sha256" },
        };
        Assert.True(PendingRuns.Save(run, file));
        var saved = Assert.Single(PendingRuns.Load(file));
        Assert.Equal("file.hash", saved.ActionId);
        Assert.Equal(@"C:\photos\a.jpg", saved.Paths.Single());
        Assert.Equal("sha256", saved.Parameters["algo"]);
        Assert.True(PendingRuns.Remove(run.Id, file));
        Assert.Empty(PendingRuns.Load(file));
    }
}

public class PlacementTests
{
    static readonly Rectangle Primary = new(0, 0, 1920, 1040);
    static readonly Rectangle Left = new(-1280, 0, 1280, 984);
    static readonly Size Target = new(92, 92);

    [Fact]
    public void Default_IsBottomRightOfPrimary() =>
        Assert.Equal(new Point(1920 - 92 - 24, 1040 - 92 - 24), Placement.DefaultTarget(Target, Primary, 24));

    [Fact]
    public void Saved_OnASecondMonitor_IsRestored() =>
        Assert.Equal(new Point(-600, 400), Placement.RestoreSaved(-600, 400, Target, [Primary, Left]));

    [Fact]
    public void Saved_OnAMissingMonitor_IsIgnored() =>
        Assert.Null(Placement.RestoreSaved(-600, 400, Target, [Primary]));

    [Fact]
    public void Saved_HalfOffscreen_IsPulledBackIn() =>
        Assert.Equal(new Point(1920 - 92, 100), Placement.RestoreSaved(1860, 100, Target, [Primary]));

    [Fact]
    public void Unset_IsNull() => Assert.Null(Placement.RestoreSaved(null, 5, Target, [Primary]));

    [Fact]
    public void Clamp_KeepsWindowsOnScreen()
    {
        Assert.Equal(new Point(8, 8), Placement.Clamp(new Point(-50, -50), new Size(400, 300), Primary, 8));
        Assert.Equal(new Point(1920 - 400 - 8, 1040 - 300 - 8), Placement.Clamp(new Point(5000, 5000), new Size(400, 300), Primary, 8));
    }

    [Fact]
    public void Menu_OpensLeftOfTarget_OrRightWhenNoRoom()
    {
        var menu = new Size(440, 500);
        Assert.Equal(1700 - 8 - 440, Placement.BesideAnchor(new Rectangle(1700, 600, 92, 92), menu, Primary, 8).X);
        Assert.Equal(100 + 92 + 8, Placement.BesideAnchor(new Rectangle(100, 100, 92, 92), menu, Primary, 8).X);
    }

    [Fact]
    public void SmallJitter_IsAClick_NotADrag()
    {
        var threshold = new Size(4, 4);
        Assert.False(Placement.ExceedsThreshold(new Point(10, 10), new Point(12, 11), threshold));
        Assert.True(Placement.ExceedsThreshold(new Point(10, 10), new Point(13, 10), threshold));
    }
}
