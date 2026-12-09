namespace CtxDrop.Core;

/// <summary>
/// The global hotkey's fixed choices. One chord shows or hides the drop box from any
/// app. The user picks from this list (or Off) in the drop box menu; there is no
/// free-form chord capture. Kept free of UI types so the id ↔ (modifiers, virtual key)
/// mapping and the saved-value fallback can be unit-tested.
/// </summary>
public static class HotkeyChord
{
    // user32 fsModifiers flags for RegisterHotKey.
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    /// <summary>RegisterHotKey flag: holding the chord does not repeat the message.</summary>
    public const uint ModNoRepeat = 0x4000;

    // Virtual-key codes.
    const uint VkD = 0x44, VkX = 0x58, VkSpace = 0x20;

    public const string CtrlAltD = "ctrl-alt-d";
    public const string CtrlAltX = "ctrl-alt-x";
    public const string CtrlShiftD = "ctrl-shift-d";
    public const string CtrlAltSpace = "ctrl-alt-space";
    /// <summary>The saved value that turns the hotkey off.</summary>
    public const string Off = "off";

    /// <summary>The chord a fresh install (or an unknown saved value) uses.</summary>
    public const string DefaultId = CtrlAltD;

    /// <summary>One choice: its saved id, its plain-text label (key names are the same in
    /// every language, like the opacity percentages), and the RegisterHotKey arguments.</summary>
    public sealed record Choice(string Id, string Label, uint Modifiers, uint VirtualKey);

    /// <summary>The registerable chords, in menu order. Off is not here; it is <see cref="Off"/>.</summary>
    public static readonly IReadOnlyList<Choice> Choices =
    [
        new(CtrlAltD, "Ctrl+Alt+D", ModControl | ModAlt, VkD),
        new(CtrlAltX, "Ctrl+Alt+X", ModControl | ModAlt, VkX),
        new(CtrlShiftD, "Ctrl+Shift+D", ModControl | ModShift, VkD),
        new(CtrlAltSpace, "Ctrl+Alt+Space", ModControl | ModAlt, VkSpace),
    ];

    /// <summary>Every value the setting may hold: the four chords, then Off.</summary>
    public static readonly IReadOnlyList<string> AllIds = [CtrlAltD, CtrlAltX, CtrlShiftD, CtrlAltSpace, Off];

    /// <summary>A stored value, trimmed and lower-cased; the default chord when missing or unknown.</summary>
    public static string Normalize(string? id)
    {
        var n = id?.Trim().ToLowerInvariant();
        return n != null && AllIds.Contains(n) ? n : DefaultId;
    }

    /// <summary>The choice for a saved value, or null when the hotkey is off.
    /// Unknown values resolve to the default chord, never to Off.</summary>
    public static Choice? For(string? id)
    {
        var n = Normalize(id);
        return n == Off ? null : Choices.First(c => c.Id == n);
    }
}
