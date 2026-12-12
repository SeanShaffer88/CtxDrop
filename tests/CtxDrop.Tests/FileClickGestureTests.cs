using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

public sealed class FileClickGestureTests
{
    [Fact] public void DisabledAndExtraModifiersNeverMatch()
    {
        var value = new FileClickSettings();
        Assert.False(FileClickGesture.Matches(value, 3, true));
        value.Enabled = true;
        Assert.True(FileClickGesture.Matches(value, 3, true));
        Assert.False(FileClickGesture.Matches(value, 7, true));
        Assert.False(FileClickGesture.Matches(value, 3, false));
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
