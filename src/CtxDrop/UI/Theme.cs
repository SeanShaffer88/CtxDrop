using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace CtxDrop.UI;

/// <summary>
/// Colors for every window, from one palette at a time. "system" follows the Windows app theme
/// (light/dark) and accent color; the others are fixed looks picked in the Settings window.
/// The drop target wears its own palette (see Settings.TileTheme); every other surface
/// wears the applied one. A custom accent, while set, overrides every palette's accent.
/// </summary>
internal static class Theme
{
    public sealed record Palette(bool IsDark, int Bg, int Surface, int Hover, int Text, int SubText, int Border,
        int Danger, int Success, int Warning, int? Accent);

    static readonly Palette LightP = new(false, 0xF9F9F9, 0xFFFFFF, 0xEDEDED, 0x1B1B1B, 0x5F5F5F, 0xD2D2D2, 0xC42B1C, 0x0F7B0F, 0x9D5D00, null);
    static readonly Palette DarkP = new(true, 0x202020, 0x2C2C2C, 0x383838, 0xF3F3F3, 0xA6A6A6, 0x454545, 0xFF7A7A, 0x6CCB5F, 0xF2C14E, null);

    /// <summary>
    /// The graphite palette: dark neutral grays with near-white text. The drop
    /// target's default palette — the tile wears it until another tile theme is
    /// picked in the Settings window. Not in Names, so the popup theme picker
    /// never offers it; the tile theme picker adds it on its own.
    /// </summary>
    static readonly Palette GraphiteP = new(true, 0x2B2B2D, 0x353537, 0x3F3F42, 0xF2F2F2, 0xA8A8AD, 0x4A4A4E, 0xFF7A7A, 0x6CCB5F, 0xF2C14E, null);

    /// <summary>Theme ids in menu order; "system" first.</summary>
    public static readonly IReadOnlyList<(string Id, string English)> Names =
    [
        ("system", "Same as Windows"), ("light", "Light"), ("dark", "Dark"), ("amoled", "AMOLED black"),
        ("neon", "Neon"), ("industrial", "Industrial"), ("contrast", "High contrast"),
    ];

    public static Palette For(string? id) => id switch
    {
        "light" => LightP,
        "dark" => DarkP,
        "graphite" => GraphiteP,
        "amoled" => new(true, 0x000000, 0x0A0A0A, 0x1A1A1A, 0xEDEDED, 0x8C8C8C, 0x262626, 0xFF6B6B, 0x5BD16A, 0xF5C451, 0x4DA3FF),
        "neon" => new(true, 0x0B0A16, 0x15132A, 0x221E40, 0xEAF6FF, 0x9A93C9, 0x3B2F6B, 0xFF4D7A, 0x39FF9E, 0xFFE24D, 0xFF2BD6),
        "industrial" => new(true, 0x26282A, 0x313437, 0x3C4044, 0xE6E2D8, 0xA29E94, 0x4E5257, 0xE5533C, 0x8DBE5A, 0xF2B33D, 0xFF8C1A),
        "contrast" => new(true, 0x000000, 0x000000, 0x1F1F1F, 0xFFFFFF, 0xFFFF00, 0xFFFFFF, 0xFF6060, 0x3FF23F, 0xFFFF00, 0x1AEBFF),
        _ => ReadDark() ? DarkP : LightP,
    };

    static Palette _p = For("system");
    static Color? _accentOverride;

    /// <summary>The theme id currently applied.</summary>
    public static string Current { get; private set; } = "system";

    /// <summary>Applies a theme id (unknown ids fall back to "system"). New windows pick it up; open ones repaint on their own.</summary>
    public static void Apply(string? id)
    {
        Current = Names.Any(n => n.Id == id) ? id! : "system";
        _p = For(Current);
    }

    /// <summary>
    /// Sets the user's custom accent (a "#RRGGBB" string), or clears it with null
    /// or empty. While set, it is the accent on every surface: the windows and
    /// menus through <see cref="Accent"/>, and the tile through <see cref="AccentFor"/>.
    /// Independent of <see cref="Apply"/>: a theme change never clears it.
    /// </summary>
    public static void SetAccentOverride(string? hex) => _accentOverride = ParseHex(hex);

    /// <summary>The accent a palette paints with: the custom accent while one is set,
    /// else the palette's own accent — or the Windows accent where the palette has none.</summary>
    public static Color AccentFor(Palette p) => _accentOverride ?? (p.Accent is { } a ? Rgb(a) : ReadAccent());

    static Color? ParseHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        var v = hex.Trim();
        if (v.Length != 7 || v[0] != '#') return null;
        return int.TryParse(v.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out int rgb) ? Rgb(rgb) : null;
    }

    /// <summary>The graphite palette (see <see cref="GraphiteP"/>), for the Tile design's resting face.</summary>
    public static Palette Graphite => GraphiteP;

    /// <summary>A palette value as a color, for callers painting from a palette other than the current one.</summary>
    public static Color RgbOf(int v) => Rgb(v);

    public static bool Dark => _p.IsDark;
    public static Color Accent => AccentFor(_p);
    public static Color Bg => Rgb(_p.Bg);
    public static Color Surface => Rgb(_p.Surface);
    public static Color Hover => Rgb(_p.Hover);
    public static Color Selection => Blend(Bg, Accent, Dark ? 0.28 : 0.16);
    public static Color Text => Rgb(_p.Text);
    public static Color SubText => Rgb(_p.SubText);
    public static Color Border => Rgb(_p.Border);
    public static Color Danger => Rgb(_p.Danger);
    public static Color Success => Rgb(_p.Success);
    public static Color Warning => Rgb(_p.Warning);

    public static readonly string IconFont = PickIconFont();
    public const string GlyphDownload = "", GlyphLock = "", GlyphWarning = "";

    static Color Rgb(int v) => Color.FromArgb((v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF);

    public static Color Blend(Color a, Color b, double t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    static bool ReadDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException) { return false; }
    }

    static Color ReadAccent()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (k?.GetValue("AccentColor") is int abgr)
                return Color.FromArgb(abgr & 0xFF, (abgr >> 8) & 0xFF, (abgr >> 16) & 0xFF);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException) { }
        return Color.FromArgb(0x00, 0x67, 0xC0);
    }

    static string PickIconFont()
    {
        foreach (var name in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
        {
            try { using var f = new FontFamily(name); return name; }
            catch (ArgumentException) { }
        }
        return "Segoe UI Symbol";
    }

    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void FillRounded(Graphics g, Rectangle r, Color c, int radius)
    {
        using var path = Rounded(r, radius);
        using var b = new SolidBrush(c);
        var old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.FillPath(b, path);
        g.SmoothingMode = old;
    }

    public static Button MakeButton(string text, Font font, EventHandler onClick)
    {
        var b = new Button
        {
            Text = text, Font = font, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlatStyle = FlatStyle.Flat, BackColor = Surface, ForeColor = Text, TabStop = true,
            UseVisualStyleBackColor = false, Cursor = Cursors.Hand,
        };
        b.FlatAppearance.BorderColor = Border;
        b.FlatAppearance.MouseOverBackColor = Hover;
        // A flat button's own focus cue is easy to miss, so keyboard focus also gets a
        // thicker accent border; mouse hover keeps the plain border.
        b.GotFocus += (_, _) => { b.FlatAppearance.BorderColor = Accent; b.FlatAppearance.BorderSize = 2; };
        b.LostFocus += (_, _) => { b.FlatAppearance.BorderColor = Border; b.FlatAppearance.BorderSize = 1; };
        b.Click += onClick;
        return b;
    }

    public static Icon? AppIcon { get; } = LoadIcon();

    static Icon? LoadIcon()
    {
        try { return Environment.ProcessPath is { } p ? Icon.ExtractAssociatedIcon(p) : null; }
        catch (Exception ex) when (ex is ArgumentException or IOException) { return null; }
    }
}

/// <summary>Context menu colors that follow the app theme.</summary>
internal sealed class ThemedMenuRenderer() : ToolStripProfessionalRenderer(new Colors())
{
    sealed class Colors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Theme.Surface;
        public override Color ImageMarginGradientBegin => Theme.Surface;
        public override Color ImageMarginGradientMiddle => Theme.Surface;
        public override Color ImageMarginGradientEnd => Theme.Surface;
        public override Color MenuBorder => Theme.Border;
        public override Color MenuItemBorder => Theme.Selection;
        public override Color MenuItemSelected => Theme.Selection;
        public override Color SeparatorDark => Theme.Border;
        public override Color SeparatorLight => Theme.Surface;
        public override Color CheckBackground => Theme.Selection;
        public override Color CheckSelectedBackground => Theme.Selection;
        public override Color CheckPressedBackground => Theme.Selection;
    }

    // Painted here rather than by the base renderer, which can fill the hovered item with a system
    // color (seen as white) that the light theme text disappears on.
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.IsOnDropDown || !e.Item.Selected || !e.Item.Enabled) { base.OnRenderMenuItemBackground(e); return; }
        var r = new Rectangle(2, 0, e.Item.Width - 3, e.Item.Height);
        using var b = new SolidBrush(Theme.Selection);
        e.Graphics.FillRectangle(b, r);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = Theme.Text;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var r = e.ImageRectangle;
        using var font = new Font(Theme.IconFont, r.Height * 0.7f, GraphicsUnit.Pixel);
        TextRenderer.DrawText(e.Graphics, "", font, r, Theme.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

/// <summary>A thin accent progress line.</summary>
internal sealed class ThinBar : Control
{
    double _value;

    public ThinBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double Value
    {
        get => _value;
        set { var v = Math.Clamp(value, 0, 1); if (Math.Abs(v - _value) < 0.001) return; _value = v; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Theme.Bg);
        using var b = new SolidBrush(Theme.Accent);
        e.Graphics.FillRectangle(b, 0, 0, (int)(Width * _value), Height);
    }
}
