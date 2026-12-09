using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

/// <summary>
/// The global hotkey's pure rules: each fixed choice maps to the RegisterHotKey
/// arguments Windows expects, the saved value falls back to Ctrl+Alt+D when it is
/// missing or unknown (never to Off), and the setting round-trips through the store.
/// </summary>
public class HotkeyTests
{
    [Theory]
    [InlineData(HotkeyChord.CtrlAltD, HotkeyChord.ModControl | HotkeyChord.ModAlt, 0x44)]
    [InlineData(HotkeyChord.CtrlAltX, HotkeyChord.ModControl | HotkeyChord.ModAlt, 0x58)]
    [InlineData(HotkeyChord.CtrlShiftD, HotkeyChord.ModControl | HotkeyChord.ModShift, 0x44)]
    [InlineData(HotkeyChord.CtrlAltSpace, HotkeyChord.ModControl | HotkeyChord.ModAlt, 0x20)]
    public void Choices_map_to_register_hotkey_arguments(string id, uint modifiers, uint virtualKey)
    {
        var choice = HotkeyChord.For(id);
        Assert.NotNull(choice);
        Assert.Equal(modifiers, choice.Modifiers);
        Assert.Equal(virtualKey, choice.VirtualKey);
    }

    [Fact]
    public void Default_chord_is_ctrl_alt_d_and_off_registers_nothing()
    {
        Assert.Equal(HotkeyChord.CtrlAltD, HotkeyChord.DefaultId);
        Assert.Equal(HotkeyChord.CtrlAltD, HotkeyChord.For(null)?.Id);
        Assert.Null(HotkeyChord.For(HotkeyChord.Off));
        Assert.Equal(4, HotkeyChord.Choices.Count);
        Assert.Equal(5, HotkeyChord.AllIds.Count);
        Assert.Equal(HotkeyChord.AllIds.Count, HotkeyChord.AllIds.Distinct().Count());
    }

    [Theory]
    [InlineData(null, HotkeyChord.CtrlAltD)]
    [InlineData("", HotkeyChord.CtrlAltD)]
    [InlineData("bogus", HotkeyChord.CtrlAltD)]
    [InlineData("ctrl-alt-d", HotkeyChord.CtrlAltD)]
    [InlineData(" CTRL-ALT-X ", HotkeyChord.CtrlAltX)]
    [InlineData("Ctrl-Shift-D", HotkeyChord.CtrlShiftD)]
    [InlineData("off", HotkeyChord.Off)]
    [InlineData("OFF", HotkeyChord.Off)]
    public void Normalize_keeps_known_ids_and_falls_back_to_the_default(string? saved, string expected) =>
        Assert.Equal(expected, HotkeyChord.Normalize(saved));

    [Fact]
    public void Hotkey_setting_round_trips()
    {
        using var d = new TestDir();
        var file = Path.Combine(d.Path, "config.json");
        var (fresh, _) = SettingsStore.Load(file); // creates defaults
        Assert.Equal(HotkeyChord.CtrlAltD, fresh.Hotkey);

        SettingsStore.Update(x => x.Hotkey = HotkeyChord.CtrlAltSpace, file);
        var (again, _) = SettingsStore.Load(file);
        Assert.Equal(HotkeyChord.CtrlAltSpace, again.Hotkey);
        Assert.Contains("\"hotkey\"", File.ReadAllText(file));
    }

    [Fact]
    public void Unknown_saved_hotkey_falls_back_on_load()
    {
        using var d = new TestDir();
        var file = Path.Combine(d.Path, "config.json");
        SettingsStore.Load(file); // creates defaults
        SettingsStore.Update(x => x.Hotkey = "ctrl-alt-q", file); // a chord this build does not offer

        var (again, _) = SettingsStore.Load(file);
        Assert.Equal(HotkeyChord.CtrlAltD, again.Hotkey);
    }
}
