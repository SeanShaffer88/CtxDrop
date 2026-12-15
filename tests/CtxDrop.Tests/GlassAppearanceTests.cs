using CtxDrop.UI;

namespace CtxDrop.Tests;

public sealed class GlassAppearanceTests
{
    [Fact]
    public void Native_edit_mutation_sealing_is_requested_and_edit_only()
    {
        // Classification only: these tests do not send input or use the clipboard.
        int[] mutations = [0x0102, 0x0100, 0x0101, 0x000C, 0x0007, 0x0008, 0x0300, 0x0302, 0x0303, 0x0304,
            0x00B1, 0x00C2, 0x00C7, 0x00B7, 0x0201, 0x0202, 0x0203, 0x0114, 0x0115, 0x010F, 0x010E];
        foreach (int message in mutations)
        {
            Assert.True(WindowsGlassSurface.ShouldSealIsland(true, true, message));
            Assert.False(WindowsGlassSurface.ShouldSealIsland(true, false, message));
            Assert.False(WindowsGlassSurface.ShouldSealIsland(false, true, message));
        }
        Assert.False(WindowsGlassSurface.ShouldSealIsland(true, true, 0x0400));
    }

    [Fact]
    public void Only_active_left_button_drag_adds_mouse_movement_sealing()
    {
        Assert.False(WindowsGlassSurface.ShouldSealIsland(true, true, 0x0200));
        Assert.True(WindowsGlassSurface.ShouldSealIsland(true, true, 0x0200, leftButtonDown: true));
        Assert.False(WindowsGlassSurface.ShouldSealIsland(true, false, 0x0200, leftButtonDown: true));
        Assert.False(WindowsGlassSurface.ShouldSealIsland(false, true, 0x0200, leftButtonDown: true));
    }

    [Fact]
    public void Ordinary_paint_sealing_remains_available_to_all_requested_islands()
    {
        Assert.True(WindowsGlassSurface.ShouldSealIsland(true, false, 0x000F));
        Assert.True(WindowsGlassSurface.ShouldSealIsland(true, true, 0x000F));
        Assert.False(WindowsGlassSurface.ShouldSealIsland(false, false, 0x000F));
        Assert.False(WindowsGlassSurface.ShouldSealIsland(false, true, 0x000F));
    }

    sealed class ConfigFixture : IDisposable
    {
        readonly string directory = Path.Combine(AppContext.BaseDirectory, "glass-settings-tests", Guid.NewGuid().ToString("N"));
        internal string Config => Path.Combine(directory, "config.json");
        internal ConfigFixture() => Directory.CreateDirectory(directory);
        public void Dispose() { if (File.Exists(Config)) File.Delete(Config); Directory.Delete(directory); }
    }

    [Fact]
    public void Only_a_missing_config_uses_glass_factory_defaults()
    {
        using var fixture = new ConfigFixture();
        var fresh = SettingsStore.Load(fixture.Config);
        Assert.Null(fresh.Warning); Assert.False(fresh.Settings.LoadFailed);
        Assert.Equal("glass", fresh.Settings.Theme); Assert.Equal("glass", fresh.Settings.TileTheme);
        Assert.Equal(80, fresh.Settings.GlassBackgroundOpacity);
        Assert.Equal("glass", SettingsStore.Load(fixture.Config).Settings.Theme);
        File.WriteAllText(fixture.Config, "{}");
        var old = SettingsStore.Load(fixture.Config).Settings;
        Assert.Equal("system", old.Theme); Assert.Equal("system", old.TileTheme);
        Assert.Equal(80, old.GlassBackgroundOpacity);
        Assert.Equal("system", new Settings().Theme); Assert.Equal("", new Settings().TileTheme);
    }

    [Theory]
    [InlineData("system")]
    [InlineData("graphite")]
    [InlineData("dark")]
    [InlineData("glass")]
    public void Saved_theme_accent_and_legacy_tile_opacity_survive(string theme)
    {
        using var fixture = new ConfigFixture();
        var saved = new Settings { Theme = theme, TileTheme = theme, Accent = "#123456", GlassBackgroundOpacity = 65 };
        saved.DropTarget.Opacity = 42;
        Assert.True(SettingsStore.TrySave(saved, fixture.Config));
        var loaded = SettingsStore.Load(fixture.Config).Settings;
        Assert.Equal(theme, loaded.Theme); Assert.Equal(theme, loaded.TileTheme);
        Assert.Equal("#123456", loaded.Accent); Assert.Equal(42, loaded.DropTarget.Opacity);
        Assert.Equal(65, loaded.GlassBackgroundOpacity);
    }

    [Theory]
    [InlineData("{\"theme\":null,\"tileTheme\":null}")]
    [InlineData("null")]
    public void Existing_null_fields_keep_compatible_defaults(string json)
    {
        using var fixture = new ConfigFixture(); File.WriteAllText(fixture.Config, json);
        var settings = SettingsStore.Load(fixture.Config).Settings;
        Assert.Equal("system", settings.Theme); Assert.Equal("system", settings.TileTheme);
    }

    [Fact]
    public void Malformed_config_remains_read_only_and_preserved()
    {
        using var fixture = new ConfigFixture(); const string malformed = "{\"glassBackgroundOpacity\":\"bad\"}";
        File.WriteAllText(fixture.Config, malformed);
        var loaded = SettingsStore.Load(fixture.Config);
        Assert.True(loaded.Settings.LoadFailed); Assert.NotNull(loaded.Warning);
        Assert.False(SettingsStore.TrySave(loaded.Settings, fixture.Config));
        Assert.Equal(malformed, File.ReadAllText(fixture.Config));
    }

    [Theory]
    [InlineData(-100, 40)] [InlineData(40, 40)] [InlineData(80, 80)] [InlineData(95, 95)] [InlineData(1000, 95)]
    public void Background_opacity_has_independent_bounds(int input, int expected)
    {
        var settings = new Settings { GlassBackgroundOpacity = input }; settings.DropTarget.Opacity = 42; settings.Normalize();
        Assert.Equal(expected, settings.GlassBackgroundOpacity); Assert.Equal(42, settings.DropTarget.Opacity);
        Assert.Equal(expected, GlassAppearancePolicy.BackgroundOpacity(input));
        Assert.Equal(1, GlassAppearancePolicy.WindowOpacity("glass", 42));
        Assert.Equal(0.42, GlassAppearancePolicy.WindowOpacity("system", 42));
    }

    [Fact]
    public void Glass_palette_follows_Windows_and_forces_solid_OS_colors_in_high_contrast()
    {
        Assert.Contains(Theme.Names, item => item.Id == "glass"); Assert.Equal("glass", Theme.PickerId("glass"));
        var glass = Theme.For("glass", false); var system = Theme.For("system", false);
        Assert.Equal(system.Bg, glass.Bg); Assert.Equal(system.Text, glass.Text); Assert.Null(glass.Accent);
        var contrast = Theme.For("glass", true);
        Assert.True(contrast.IgnoreCustomAccent); Assert.Equal(SystemColors.Window.ToArgb() & 0xffffff, contrast.Bg);
        Assert.Equal(SystemColors.Highlight.ToArgb() & 0xffffff, contrast.Accent);
    }

    [Theory]
    [InlineData("system", false, false, null, false, false, "NotRequested")]
    [InlineData("glass", true, true, true, false, true, "Requested")]
    [InlineData("glass", false, true, true, false, true, "Unsupported")]
    [InlineData("glass", true, false, true, false, true, "CompositionUnavailable")]
    [InlineData("glass", true, true, false, false, true, "TransparencyDisabled")]
    [InlineData("glass", true, true, null, false, true, "TransparencyUnknown")]
    [InlineData("glass", false, false, null, true, false, "HighContrast")]
    [InlineData("glass", true, true, true, false, false, "NativeFailure")]
    public void Policy_fails_closed_without_changing_Windows(string theme, bool supported, bool composition, bool? transparency, bool highContrast, bool nativeSucceeded, string expected) =>
        Assert.Equal(expected, GlassAppearancePolicy.Evaluate(theme, supported, composition, transparency, highContrast, nativeSucceeded).ToString());
}
