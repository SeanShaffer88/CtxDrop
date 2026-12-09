namespace CtxDrop.Core;

/// <summary>
/// The drop box's visual styles and size rules. A style changes the window's shape, its
/// border, and its idle opacity — the theme still owns the colors. Kept free of UI types
/// beyond plain values so the mapping can be unit-tested.
/// </summary>
public static class DropBoxStyle
{
    public const string Classic = "classic";
    public const string Rounded = "rounded";
    public const string Pill = "pill";
    public const string Ghost = "ghost";

    /// <summary>Style ids in menu order, with their English menu names (the &amp; marks the menu key).</summary>
    public static readonly IReadOnlyList<(string Id, string English)> Names =
        [(Classic, "&Classic"), (Rounded, "&Rounded"), (Pill, "&Pill"), (Ghost, "&Ghost")];

    /// <summary>The classic box size, in logical (96-DPI) pixels.</summary>
    public const int DefaultSize = 92;
    /// <summary>Smallest box edge, in logical pixels.</summary>
    public const int MinSize = 64;
    /// <summary>
    /// Largest stored edge, in logical pixels. This is a sanity cap for the saved value;
    /// the form also clamps the live size to the screen's working area.
    /// </summary>
    public const int MaxSize = 1024;

    /// <summary>A stored style value, trimmed and lower-cased; Classic when missing or unknown.</summary>
    public static string Normalize(string? id) =>
        Names.Any(n => n.Id == id?.Trim().ToLowerInvariant()) ? id!.Trim().ToLowerInvariant() : Classic;

    /// <summary>Clamps a stored logical size into the allowed range.</summary>
    public static int ClampSize(int logical) => Math.Clamp(logical, MinSize, MaxSize);

    /// <summary>
    /// Corner radius in physical pixels for a box of the given physical height.
    /// Classic keeps the long-standing 14-unit radius; Pill rounds by half the height.
    /// </summary>
    public static float CornerRadius(string? style, int heightPx, double dpiScale) => Normalize(style) switch
    {
        Rounded => (float)(24 * dpiScale),
        Pill => Math.Max(0, heightPx) / 2f,
        Ghost => 0f,
        _ => (float)(14 * dpiScale),
    };

    /// <summary>Whether the style draws no border at all (Ghost).</summary>
    public static bool Borderless(string? style) => Normalize(style) == Ghost;

    /// <summary>Opacity factor while the box sits idle: Ghost rests at 70 %; the rest stay as set.</summary>
    public static double IdleOpacityFactor(string? style) => Normalize(style) == Ghost ? 0.7 : 1.0;
}
