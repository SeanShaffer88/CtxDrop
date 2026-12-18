using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

public sealed class FileClickGestureTests
{
    [Theory]
    [InlineData(1, 0x73)]
    [InlineData(1, 0x7B)]
    [InlineData(2, 0x7B)]
    [InlineData(3, 0x7B)]
    [InlineData(4, 0x7B)]
    [InlineData(5, 0x7B)]
    [InlineData(6, 0x7B)]
    [InlineData(7, 0x7B)]
    public void ReservedCaptureAndSavedChordsStayDisabled(uint modifiers, uint key)
    {
        Assert.True(FileClickGesture.Reserved(modifiers, key));
        Assert.False(FileClickGesture.Valid(modifiers, key));
        var saved = System.Text.Json.JsonSerializer.Deserialize<FileClickSettings>(
            $"{{\"Enabled\":true,\"Modifiers\":{modifiers},\"VirtualKey\":{key}}}")!;
        Assert.False(FileClickGesture.Matches(saved, modifiers, true));
        saved.Normalize();
        Assert.False(saved.Enabled);
        Assert.True(FileClickGesture.Valid(saved.Modifiers, saved.VirtualKey));
        Assert.True(FileClickGesture.Valid(2, 0x73)); // Ctrl+F4 is outside this narrow OS-reserved guard.
    }
    [Fact] public void DisabledAndExtraModifiersNeverMatch()
    {
        var value = new FileClickSettings { VirtualKey = 0x46 };
        Assert.False(FileClickGesture.Matches(value, 3, true));
        value.Enabled = true;
        Assert.True(FileClickGesture.Matches(value, 3, true));
        Assert.False(FileClickGesture.Matches(value, 7, true));
        Assert.False(FileClickGesture.Matches(value, 3, false));
    }
    [Fact] public void DefaultUsesOnlyCtrlAndAltAndRemainsOptIn()
    {
        var value = new FileClickSettings();
        Assert.Equal("Ctrl + Alt", FileClickGesture.Label(value));
        Assert.False(FileClickGesture.Matches(value, 3, false));
        value.Enabled = true;
        Assert.True(FileClickGesture.Matches(value, 3, false));
        Assert.False(FileClickGesture.Matches(value, 2, false));
        Assert.False(FileClickGesture.Matches(value, 7, false));
        Assert.False(FileClickGesture.Matches(value, 11, false));
        Assert.False(FileClickGesture.Conflicts(value, HotkeyChord.CtrlAltD));
        Assert.False(FileClickGesture.Valid(2, 0));
        Assert.False(FileClickGesture.Valid(1, 0));
    }
    [Fact] public void New_profiles_enable_file_click_without_changing_existing_profiles()
    {
        using var dir = new TestDir();
        var newPath = Path.Combine(dir.Path, "new.json");
        var (fresh, warning) = SettingsStore.Load(newPath);
        Assert.Null(warning);
        Assert.True(fresh.FileClick.Enabled);
        Assert.True(SettingsStore.Load(newPath).Settings.FileClick.Enabled);

        var optedOut = dir.File("opted-out.json", """{"fileClick":{"enabled":false,"modifiers":3,"virtualKey":0}}""");
        var oldProfile = dir.File("old.json", "{}");
        Assert.False(SettingsStore.Load(optedOut).Settings.FileClick.Enabled);
        Assert.False(SettingsStore.Load(oldProfile).Settings.FileClick.Enabled);
    }

    [Fact] public void InvalidSavedChordDisablesRatherThanActivatingFallback()
    {
        var value = new FileClickSettings { Enabled = true, Modifiers = 8, VirtualKey = 0x46 };
        value.Normalize(); Assert.False(value.Enabled);
        Assert.False(FileClickGesture.Valid(0, 0x46));
        Assert.False(FileClickGesture.Valid(2, 0x1B));
        Assert.True(FileClickGesture.Valid(4, 0x87));
    }
    [Fact] public void ChordCollisionAndWrappingDebounceAreDeterministic()
    {
        var value = new FileClickSettings { VirtualKey = 0x44 };
        Assert.True(FileClickGesture.Conflicts(value, HotkeyChord.CtrlAltD));
        Assert.False(FileClickGesture.Conflicts(value, HotkeyChord.Off));
        Assert.True(FileClickGesture.WithinDebounce(uint.MaxValue - 100, 100));
        Assert.False(FileClickGesture.WithinDebounce(100, 450));
        Assert.Equal("Ctrl + Alt + D", FileClickGesture.Label(value));
    }
}
