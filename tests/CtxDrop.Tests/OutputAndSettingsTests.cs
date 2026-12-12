namespace CtxDrop.Tests;

public class OutputPlannerTests
{
    [Fact]
    public void Preview_does_not_create_an_output_directory_or_reserve_a_name()
    {
        using var d = new TestDir();
        var settings = Make.Settings();
        settings.OutputLocation = "subfolder";
        var planner = new OutputPlanner(settings);
        string dir = planner.ConfiguredDir(d.Path);
        string path = planner.PreviewPath(dir, new PlannedName("clip", ".png"));
        Assert.Equal(Path.Combine(d.Path, settings.SubfolderName, "clip.png"), path);
        Assert.False(Directory.Exists(dir));
        Assert.False(OutputPlanner.IsReserved(path));
    }

    [Fact]
    public void Preview_skips_paths_on_disk_and_paths_that_a_job_reserved()
    {
        using var d = new TestDir();
        File.WriteAllText(Path.Combine(d.Path, "clip.png"), "existing");
        var planner = new OutputPlanner(Make.Settings());
        var reserved = planner.Reserve(d.Path, "clip", ".png");
        try
        {
            var preview = planner.PreviewPath(d.Path, new PlannedName("clip", ".png"));
            Assert.Equal(Path.Combine(d.Path, "clip_3.png"), preview);
            Assert.False(OutputPlanner.IsReserved(preview));
            Assert.False(File.Exists(preview));
            Assert.Equal("existing", File.ReadAllText(Path.Combine(d.Path, "clip.png")));
        }
        finally { OutputPlanner.Release(reserved); }
    }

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
        SettingsStore.Update(x => { x.DropTarget.Style = "edge"; x.DropTarget.Width = 200; x.DropTarget.Height = 150; }, file);

        var (again, _) = SettingsStore.Load(file);
        Assert.Equal("edge", again.DropTarget.Style);
        Assert.Equal(200, again.DropTarget.Width);
        Assert.Equal(150, again.DropTarget.Height);
    }

    [Fact]
    public void DropTargetDesignSettings_RoundTrip()
    {
        using var d = new TestDir();
        var file = Path.Combine(d.Path, "config.json");
        SettingsStore.Load(file); // creates defaults
        SettingsStore.Update(x =>
        {
            x.DropTarget.ShowLabel = false;
            x.DropTarget.Edge = "top";
            x.DropTarget.EdgeOffset = 120;
        }, file);

        var (again, _) = SettingsStore.Load(file);
        Assert.False(again.DropTarget.ShowLabel);
        Assert.Equal("top", again.DropTarget.Edge);
        Assert.Equal(120, again.DropTarget.EdgeOffset);
    }

    [Fact]
    public void TileThemeAndAccent_RoundTrip()
    {
        using var d = new TestDir();
        var file = Path.Combine(d.Path, "config.json");
        SettingsStore.Load(file); // creates defaults
        SettingsStore.Update(x => { x.TileTheme = "neon"; x.Accent = "#12AB34"; }, file);

        var (again, _) = SettingsStore.Load(file);
        Assert.Equal("neon", again.TileTheme);
        Assert.Equal("#12AB34", again.Accent);
        Assert.Contains("\"tileTheme\"", File.ReadAllText(file));
        Assert.Contains("\"accent\"", File.ReadAllText(file));
    }

    [Fact]
    public void TileTheme_Normalize()
    {
        // Unset settles on graphite, the tile's default look.
        var s = new Settings();
        s.Normalize();
        Assert.Equal("graphite", s.TileTheme);

        // Known ids are kept (trimmed, lowercased): graphite and the app themes.
        foreach (var id in new[] { "graphite", "system", "light", "dark", "amoled", "neon", "industrial", "contrast" })
        {
            s = new Settings { TileTheme = " " + id.ToUpperInvariant() + " " };
            s.Normalize();
            Assert.Equal(id, s.TileTheme);
        }

        // Anything else settles on graphite, never on a guess.
        foreach (var bad in new[] { "plaid", "", "  ", "graphites" })
        {
            s = new Settings { TileTheme = bad };
            s.Normalize();
            Assert.Equal("graphite", s.TileTheme);
        }
    }

    [Fact]
    public void Accent_Normalize()
    {
        // Empty means no custom accent, and stays empty.
        var s = new Settings();
        s.Normalize();
        Assert.Equal("", s.Accent);

        // A valid hex color is kept, trimmed and uppercased.
        s = new Settings { Accent = " #a1b2c3 " };
        s.Normalize();
        Assert.Equal("#A1B2C3", s.Accent);
        s = new Settings { Accent = "#0F7B0F" };
        s.Normalize();
        Assert.Equal("#0F7B0F", s.Accent);

        // Anything that is not "#" plus six hex digits becomes no custom accent.
        foreach (var bad in new[] { "red", "123456", "#12345", "#1234567", "#GGGGGG", "#12 456", "#" })
        {
            s = new Settings { Accent = bad };
            s.Normalize();
            Assert.Equal("", s.Accent);
        }
    }

    [Fact]
    public void DropBoxStyleAndSize_FallBackAndClampOnLoad()
    {
        using var d = new TestDir();
        var file = d.File("config.json", "{ \"dropTarget\": { \"style\": \"weird\", \"width\": 10, \"height\": 99999 } }");
        var (s, warning) = SettingsStore.Load(file);
        Assert.Null(warning);
        Assert.Equal(DropBoxStyle.Tile, s.DropTarget.Style);
        Assert.Equal(DropBoxStyle.MinSize, s.DropTarget.Width);
        Assert.Equal(DropBoxStyle.MaxSize, s.DropTarget.Height);
    }

    [Fact]
    public void DropBoxStyle_Mapping()
    {
        // The three designs, and the default for anything missing or unknown.
        Assert.Equal("tile", DropBoxStyle.Normalize(null));
        Assert.Equal("tile", DropBoxStyle.Normalize("nope"));
        Assert.Equal("tile", DropBoxStyle.Normalize(" TILE "));
        Assert.Equal("edge", DropBoxStyle.Normalize("Edge"));
        Assert.Equal("minimal", DropBoxStyle.Normalize(" MINIMAL"));
        // The old style set maps to its nearest design on load.
        Assert.Equal("tile", DropBoxStyle.Normalize("classic"));
        Assert.Equal("tile", DropBoxStyle.Normalize("rounded"));
        Assert.Equal("tile", DropBoxStyle.Normalize(" PILL "));
        Assert.Equal("minimal", DropBoxStyle.Normalize("ghost"));
        Assert.Equal(DropBoxStyle.MinSize, DropBoxStyle.ClampSize(1));
        Assert.Equal(DropBoxStyle.MaxSize, DropBoxStyle.ClampSize(100_000));
        Assert.Equal(21f, DropBoxStyle.CornerRadius(DropBoxStyle.Tile, 100, 1.5));
        Assert.Equal(14f, DropBoxStyle.CornerRadius(DropBoxStyle.Edge, 100, 1.0));
        Assert.Equal(8f, DropBoxStyle.CornerRadius(DropBoxStyle.Minimal, 100, 1.0));
        // The label: the setting rules, except Minimal, which never shows it.
        Assert.True(DropBoxStyle.ShowsLabel(DropBoxStyle.Tile, true));
        Assert.True(DropBoxStyle.ShowsLabel(DropBoxStyle.Edge, true));
        Assert.False(DropBoxStyle.ShowsLabel(DropBoxStyle.Tile, false));
        Assert.False(DropBoxStyle.ShowsLabel(DropBoxStyle.Minimal, true));
        Assert.False(DropBoxStyle.ShowsLabel(DropBoxStyle.Minimal, false));
    }

    [Fact]
    public void DropBoxStyle_EdgeGeometry()
    {
        var area = new Rectangle(0, 0, 1920, 1040); // a working area above a taskbar
        // Thickness is the saved cross size, held to the tab range.
        Assert.Equal(DropBoxStyle.EdgeMinThickness, DropBoxStyle.EdgeThickness(10));
        Assert.Equal(36, DropBoxStyle.EdgeThickness(36));
        Assert.Equal(DropBoxStyle.EdgeMaxThickness, DropBoxStyle.EdgeThickness(500));
        // Edges normalize, with right as the fallback.
        Assert.Equal("left", DropBoxStyle.NormalizeEdge(" LEFT "));
        Assert.Equal("right", DropBoxStyle.NormalizeEdge(null));
        Assert.Equal("right", DropBoxStyle.NormalizeEdge("middle"));
        Assert.True(DropBoxStyle.EdgeIsVertical("left"));
        Assert.True(DropBoxStyle.EdgeIsVertical("right"));
        Assert.False(DropBoxStyle.EdgeIsVertical("top"));
        Assert.False(DropBoxStyle.EdgeIsVertical("bottom"));
        // A right tab hugs the right edge, runs its length down it, and centers by default.
        Assert.Equal(new Rectangle(1920 - 36, (1040 - 200) / 2, 36, 200),
            DropBoxStyle.EdgeBounds(area, "right", 200, 36, -1));
        // An explicit offset sits that far from the top; an oversized one clamps to the end.
        Assert.Equal(new Rectangle(1920 - 36, 50, 36, 200),
            DropBoxStyle.EdgeBounds(area, "right", 200, 36, 50));
        Assert.Equal(new Rectangle(1920 - 36, 1040 - 200, 36, 200),
            DropBoxStyle.EdgeBounds(area, "right", 200, 36, 99999));
        // The other three edges mirror the same rules.
        Assert.Equal(new Rectangle(0, 50, 36, 200), DropBoxStyle.EdgeBounds(area, "left", 200, 36, 50));
        Assert.Equal(new Rectangle(50, 0, 300, 36), DropBoxStyle.EdgeBounds(area, "top", 300, 36, 50));
        Assert.Equal(new Rectangle(50, 1040 - 36, 300, 36), DropBoxStyle.EdgeBounds(area, "bottom", 300, 36, 50));
        // A length longer than the edge clamps to the edge.
        Assert.Equal(new Rectangle(1920 - 36, 0, 36, 1040),
            DropBoxStyle.EdgeBounds(area, "right", 5000, 36, -1));
        // The offset of a placed tab round-trips through EdgeBounds.
        var placed = DropBoxStyle.EdgeBounds(area, "bottom", 300, 36, 240);
        Assert.Equal(240, DropBoxStyle.EdgeOffsetFor("bottom", placed.Location, area));
        // The nearest edge is the one a dropped tab re-docks to.
        Assert.Equal("left", DropBoxStyle.NearestEdge(new Point(10, 500), area));
        Assert.Equal("right", DropBoxStyle.NearestEdge(new Point(1900, 500), area));
        Assert.Equal("top", DropBoxStyle.NearestEdge(new Point(900, 5), area));
        Assert.Equal("bottom", DropBoxStyle.NearestEdge(new Point(900, 1035), area));
        // Only the two free corners round.
        Assert.Equal((false, true, true, false), DropBoxStyle.EdgeFreeCorners("left"));
        Assert.Equal((true, false, false, true), DropBoxStyle.EdgeFreeCorners("right"));
        Assert.Equal((false, false, true, true), DropBoxStyle.EdgeFreeCorners("top"));
        Assert.Equal((true, true, false, false), DropBoxStyle.EdgeFreeCorners("bottom"));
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
        Assert.Equal("config.json has an error (line 1). CtxDrop uses the default settings and does not save changes until you correct the error.",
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
            Assert.StartsWith("CtxDrop cannot write config.json: ", why);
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
