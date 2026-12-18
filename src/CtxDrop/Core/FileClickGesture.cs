namespace CtxDrop.Core;

/// <summary>Configurable held chord for the native Windows file-click entry point.</summary>
public sealed class FileClickSettings
{
    public bool Enabled { get; set; }
    public uint Modifiers { get; set; } = 3;
    public uint VirtualKey { get; set; }
    public void Normalize()
    {
        if (!FileClickGesture.Valid(Modifiers, VirtualKey)) { Enabled = false; Modifiers = 3; VirtualKey = 0; }
    }
    public FileClickSettings Copy() => new() { Enabled = Enabled, Modifiers = Modifiers, VirtualKey = VirtualKey };
}

/// <summary>Pure gesture validation. Modifier bits match RegisterHotKey; Windows chords are excluded.</summary>
public static class FileClickGesture
{
    public static bool Valid(uint modifiers, uint key) => modifiers is > 0 and <= 7 &&
        !Reserved(modifiers, key) &&
        ((modifiers == 3 && key == 0) || key is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A or >= 0x70 and <= 0x87);
    /// <summary>F12 is reserved for the Windows debugger; Alt+F4 closes the current window.</summary>
    public static bool Reserved(uint modifiers, uint key) => key == 0x7B || (modifiers == 1 && key == 0x73);
    public static bool Matches(FileClickSettings settings, uint modifiers, bool keyDown) =>
        settings.Enabled && Valid(settings.Modifiers, settings.VirtualKey) && (settings.VirtualKey == 0 || keyDown) && settings.Modifiers == modifiers;
    public static bool Conflicts(FileClickSettings settings, string toggleId) => HotkeyChord.For(toggleId) is { } toggle &&
        settings.Modifiers == toggle.Modifiers && settings.VirtualKey == toggle.VirtualKey;
    public static string Label(FileClickSettings settings)
    {
        var parts = new List<string>();
        if ((settings.Modifiers & 2) != 0) parts.Add("Ctrl");
        if ((settings.Modifiers & 1) != 0) parts.Add("Alt");
        if ((settings.Modifiers & 4) != 0) parts.Add("Shift");
        if (settings.VirtualKey != 0) parts.Add(settings.VirtualKey is >= 0x70 and <= 0x87 ? $"F{settings.VirtualKey - 0x6F}" : ((char)settings.VirtualKey).ToString());
        return string.Join(" + ", parts);
    }
    public static bool WithinDebounce(uint previous, uint current) => unchecked(current - previous) < 350;
}
