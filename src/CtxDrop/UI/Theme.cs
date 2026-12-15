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
        int Danger, int Success, int Warning, int? Accent, SurfaceDesign Design = SurfaceDesign.Flat, bool IgnoreCustomAccent = false);

    static readonly Palette LightP = new(false, 0xF9F9F9, 0xFFFFFF, 0xEDEDED, 0x1B1B1B, 0x5F5F5F, 0xD2D2D2, 0xC42B1C, 0x0F7B0F, 0x9D5D00, null);
    static readonly Palette DarkP = new(true, 0x202020, 0x2C2C2C, 0x383838, 0xF3F3F3, 0xA6A6A6, 0x454545, 0xFF7A7A, 0x6CCB5F, 0xF2C14E, null);

    /// <summary>
    /// The graphite palette: dark neutral grays with near-white text. The drop
    /// target's optional graphite palette, preserved when explicitly saved or
    /// picked in the Settings window. Its saved id still works and is shown as
    /// Skeuomorphism in the picker; new settings follow Windows.
    /// </summary>
    static readonly Palette GraphiteP = new(true, 0x2B2B2D, 0x353537, 0x3F3F42, 0xF2F2F2, 0xA8A8AD, 0x4A4A4E, 0xFF7A7A, 0x6CCB5F, 0xF2C14E, null, SurfaceDesign.Skeuomorphic);

    /// <summary>Theme ids in menu order; "system" first.</summary>
    public static readonly IReadOnlyList<(string Id, string English)> Names =
    [
        ("system", "Same as Windows"),
        ("glass", "Glass (Windows)"),
        ("skeuomorphism", "Skeuomorphism"), ("flat", "Flat Design"), ("neumorphism", "Neumorphism"),
        ("material", "Material Design"), ("polymorphism", "Polymorphism"), ("neubrutalism", "Neubrutalism"),
    ];

    /// <summary>Maps a saved color-only theme to its style in the picker without rewriting the saved id.</summary>
    internal static string PickerId(string? id) => id switch
    {
        "graphite" or "industrial" => "skeuomorphism",
        "light" or "contrast" => "flat",
        "dark" => "material",
        "amoled" or "neon" => "polymorphism",
        _ => Names.Any(n => n.Id == id) ? id! : "system",
    };

    static bool IsLegacy(string? id) => id is "light" or "dark" or "amoled" or "neon" or "industrial" or "contrast";

    public static Palette For(string? id) => For(id, SystemInformation.HighContrast);

    /// <summary>
    /// The palette for a theme id. With a Windows high-contrast theme on, "system" takes that theme's own
    /// colors (window, text, highlight), so CtxDrop matches the rest of the desktop instead of painting its
    /// light or dark look over it. A look the user picked by name stays as picked.
    /// </summary>
    internal static Palette For(string? id, bool highContrast) => id switch
    {
        "glass" when highContrast => FromSystemColors() with { IgnoreCustomAccent = true },
        "glass" => ReadDark() ? DarkP : LightP,
        "system" or null or "" when highContrast => FromSystemColors(),
        "skeuomorphism" => new(true, 0x282B30, 0x3D4249, 0x454E55, 0xF0F3F8, 0xCBD6DA, 0x829092, 0xFF9E91, 0xA1DAB3, 0xF5CF78, 0x8FCDC9, SurfaceDesign.Skeuomorphic),
        "flat" => new(false, 0xF3F6FA, 0xFFFFFF, 0xE5ECF6, 0x182632, 0x425770, 0x94A5BC, 0xA32020, 0x146638, 0x795400, 0x2563C5),
        "neumorphism" => new(false, 0xE7EAEE, 0xE7EAEE, 0xD4DCE5, 0x22303A, 0x435367, 0x8390A5, 0xA32020, 0x146638, 0x795400, 0x424F90, SurfaceDesign.Neumorphic),
        "material" => new(false, 0xEBE5F6, 0xF9F5FF, 0xE4DBF5, 0x292439, 0x504460, 0x88779E, 0xA32133, 0x176331, 0x775500, 0x6745A4, SurfaceDesign.Material),
        "polymorphism" => new(true, 0x101F2A, 0x1B3445, 0x244653, 0xECF7FC, 0xB6D2DE, 0x6A94A7, 0xFF9B92, 0x9CDDB0, 0xF7D682, 0x74DDCF, SurfaceDesign.Polymorphic),
        "neubrutalism" => new(false, 0xF7CA63, 0xFFF2B7, 0xEAC66E, 0x22221A, 0x4E3F26, 0x242219, 0x831E20, 0x14502D, 0x633700, 0x2D2820, SurfaceDesign.Neubrutalist),
        "light" => LightP,
        "dark" => DarkP with { Design = SurfaceDesign.Material },
        "graphite" => GraphiteP,
        "amoled" => new(true, 0x000000, 0x0A0A0A, 0x1A1A1A, 0xEDEDED, 0x8C8C8C, 0x262626, 0xFF6B6B, 0x5BD16A, 0xF5C451, 0x4DA3FF, SurfaceDesign.Polymorphic),
        "neon" => new(true, 0x0B0A16, 0x15132A, 0x221E40, 0xEAF6FF, 0x9A93C9, 0x3B2F6B, 0xFF4D7A, 0x39FF9E, 0xFFE24D, 0xFF2BD6, SurfaceDesign.Polymorphic),
        "industrial" => new(true, 0x26282A, 0x313437, 0x3C4044, 0xE6E2D8, 0xA29E94, 0x4E5257, 0xE5533C, 0x8DBE5A, 0xF2B33D, 0xFF8C1A, SurfaceDesign.Skeuomorphic),
        "contrast" => new(true, 0x000000, 0x000000, 0x1F1F1F, 0xFFFFFF, 0xFFFF00, 0xFFFFFF, 0xFF6060, 0x3FF23F, 0xFFFF00, 0x1AEBFF),
        _ => (ReadDark() ? DarkP : LightP) with { Design = SurfaceDesign.Skeuomorphic },
    };

    static int ToRgb(Color c) => (c.R << 16) | (c.G << 8) | c.B;

    /// <summary>The active Windows high-contrast colors as a palette. Status colors keep the built-in high
    /// contrast set on a dark window and the light set on a light one, so they stay readable on either.</summary>
    internal static Palette FromSystemColors()
    {
        var bg = SystemColors.Window;
        bool dark = (0.2126 * bg.R + 0.7152 * bg.G + 0.0722 * bg.B) / 255 < 0.5;
        var status = dark ? For("contrast", false) : LightP;
        return new(dark, ToRgb(bg), ToRgb(SystemColors.Window), ToRgb(SystemColors.ButtonFace),
            ToRgb(SystemColors.WindowText), ToRgb(SystemColors.GrayText), ToRgb(SystemColors.WindowText),
            status.Danger, status.Success, status.Warning, ToRgb(SystemColors.Highlight));
    }

    static Palette _p = For("system");
    static Color? _accentOverride;

    /// <summary>The theme id currently applied.</summary>
    public static string Current { get; private set; } = "system";

    /// <summary>Applies a theme id (unknown ids fall back to "system"). New windows pick it up; open ones repaint on their own.</summary>
    public static void Apply(string? id)
    {
        Current = IsLegacy(id) || Names.Any(n => n.Id == id) ? id! : "system";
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
    public static Color AccentFor(Palette p) => (!p.IgnoreCustomAccent ? _accentOverride : null) ?? (p.Accent is { } a ? Rgb(a) : ReadAccent());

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

    /// <summary>The palette the windows currently wear (the drop target wears its own).</summary>
    public static Palette CurrentPalette => _p;

    /// <summary>
    /// A readable text color on a palette's accent: near-black on a light accent,
    /// white on a dark one. Selection rows and primary buttons paint their text
    /// with it, so the accent can carry the words on it in every theme.
    /// </summary>
    public static Color OnAccentFor(Palette p)
    {
        var a = AccentFor(p);
        return Contrast(Color.White, a) >= Contrast(Color.Black, a) ? Color.White : Color.Black;
    }

    internal static Color ReadableForeground(Color preferred, Color background, double minimum = 4.5)
    {
        if (Contrast(preferred, background) >= minimum) return preferred;
        return Contrast(Color.White, background) >= Contrast(Color.Black, background) ? Color.White : Color.Black;
    }

    internal static double Contrast(Color foreground, Color background)
    {
        static double Channel(byte v)
        {
            double s = v / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        static double Luminance(Color c) => 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
        var (a, b) = (Luminance(foreground), Luminance(background));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    internal static void PaintSelection(Graphics g, Rectangle r, int radius, double scale)
    {
        if (SystemInformation.HighContrast)
        {
            using var fill = new SolidBrush(SystemColors.Highlight);
            g.FillRectangle(fill, r);
            return;
        }
        if (_p.Design == SurfaceDesign.Flat)
        {
            FillRounded(g, r, Selection, radius);
            return;
        }
        using var path = Rounded(r, _p.Design == SurfaceDesign.Neubrutalist ? 0 : radius);
        var edge = _p.Design == SurfaceDesign.Neubrutalist ? Border : Blend(Selection, Text, 0.27);
        SurfacePainter.Paint(g, path, r, _p.Design, Selection, edge, Accent, scale);
    }

    /// <summary>Shared treatment for custom controls; high contrast always uses solid OS colors.</summary>
    internal static void PaintControlSurface(Graphics g, Rectangle bounds, Palette palette, Color accent,
        bool selected, bool pressed, double scale, bool highContrast)
    {
        if (bounds.Width < 2 || bounds.Height < 2) return;
        if (highContrast)
        {
            using var fill = new SolidBrush(selected ? SystemColors.Highlight : SystemColors.Control);
            g.FillRectangle(fill, bounds);
            using var edge = new Pen(SystemColors.ControlText);
            g.DrawRectangle(edge, bounds.Left, bounds.Top, bounds.Width - 1, bounds.Height - 1);
            return;
        }
        var color = selected ? Blend(Rgb(palette.Bg), accent, palette.IsDark ? .28 : .16) : Rgb(palette.Surface);
        var inset = new Rectangle(bounds.X + 1, bounds.Y + 1, bounds.Width - 2, bounds.Height - 2);
        using var path = Rounded(inset, palette.Design == SurfaceDesign.Neubrutalist ? 0 : 3);
        SurfacePainter.Paint(g, path, inset, palette.Design, color,
            pressed ? accent : Rgb(palette.Border), accent, scale, emphasized: pressed);
    }

    /// <summary>Paints a control tree with the applied palette (see <see cref="PaintTree(Control, Palette)"/>).</summary>
    public static void PaintTree(Control root) => PaintTree(root, _p);

    /// <summary>
    /// Paints a whole control tree from a palette. Setting a form's own colors is
    /// not enough: stock controls do not follow them. List boxes, combo boxes and
    /// text boxes keep the system window color (white), group box captions are
    /// drawn by the visual styles renderer in a fixed light-theme color, and
    /// buttons render with the light system style — the Settings and Manage
    /// windows shipped that way in v0.20.0, dark forms full of white lists and
    /// unreadable captions. This walk is the one place that knows the mapping:
    /// containers take the background, input controls the surface, buttons go
    /// flat with the surface and the border color, and a button tagged "primary"
    /// takes the accent with its on-accent text. A control tagged "skip" keeps
    /// its own colors (the accent swatch in Settings is one: its face IS a color).
    /// List boxes, text boxes and number spinners also lose their border: the
    /// stock edge is drawn in a fixed light color whatever the palette says —
    /// the white frames around the Chains lists in v0.20.1 — so the surface
    /// color against the background carries the edge instead. Combo boxes
    /// keep theirs: they draw it from the surface colors and already read
    /// right next to the borderless inputs.
    /// </summary>
    public static void PaintTree(Control root, Palette palette)
    {
        var bg = Rgb(palette.Bg);
        var surface = Rgb(palette.Surface);
        var hover = Rgb(palette.Hover);
        var text = Rgb(palette.Text);
        var border = Rgb(palette.Border);
        var accent = AccentFor(palette);
        var onAccent = OnAccentFor(palette);
        foreach (var c in SelfAndDescendants(root))
        {
            if ((c.Tag as string)?.Contains("skip") == true) continue;
            switch (c)
            {
                case Form f:
                    f.BackColor = bg;
                    f.ForeColor = text;
                    break;
                case GroupBox g:
                    g.BackColor = bg;
                    g.ForeColor = text;
                    break;
                case Panel: // TableLayoutPanel and FlowLayoutPanel are Panels
                    c.BackColor = bg;
                    break;
                case ListBox lb:
                    lb.BackColor = surface;
                    lb.ForeColor = text;
                    lb.BorderStyle = BorderStyle.None;
                    break;
                case TextBoxBase tb:
                    tb.BackColor = surface;
                    tb.ForeColor = text;
                    tb.BorderStyle = BorderStyle.None;
                    break;
                case NumericUpDown nud:
                    nud.BackColor = surface;
                    nud.ForeColor = text;
                    nud.BorderStyle = BorderStyle.None;
                    break;
                case ComboBox:
                    c.BackColor = surface;
                    c.ForeColor = text;
                    break;
                case Button b:
                    b.FlatStyle = FlatStyle.Flat;
                    b.UseVisualStyleBackColor = false;
                    b.FlatAppearance.BorderSize = palette.Design == SurfaceDesign.Neubrutalist || b.Focused ? 2 : 1;
                    if ((b.Tag as string)?.Contains("primary") == true)
                    {
                        b.BackColor = accent;
                        b.ForeColor = onAccent;
                        b.FlatAppearance.BorderColor = accent;
                        b.FlatAppearance.MouseOverBackColor = Blend(accent, onAccent, 0.15);
                        b.FlatAppearance.MouseDownBackColor = Blend(accent, onAccent, 0.28);
                    }
                    else
                    {
                        b.BackColor = surface;
                        b.ForeColor = text;
                        b.FlatAppearance.BorderColor = border;
                        b.FlatAppearance.MouseOverBackColor = hover;
                        b.FlatAppearance.MouseDownBackColor = bg;
                    }
                    break;
                case RadioButton or CheckBox:
                    c.BackColor = bg;
                    c.ForeColor = text;
                    break;
                case LinkLabel ll:
                    ll.ForeColor = text;
                    ll.LinkColor = accent;
                    ll.ActiveLinkColor = accent;
                    ll.VisitedLinkColor = accent;
                    break;
                case Label l:
                    l.ForeColor = text;
                    break;
            }
        }
    }

    static IEnumerable<Control> SelfAndDescendants(Control root)
    {
        yield return root;
        foreach (Control child in root.Controls)
            foreach (var c in SelfAndDescendants(child))
                yield return c;
    }

    /// <summary>Makes a list box draw its rows from the applied palette (see <see cref="OwnerDrawList(ListBox, Palette)"/>).</summary>
    public static void OwnerDrawList(ListBox list) => OwnerDrawList(list, _p);

    /// <summary>
    /// Makes a list box draw its own rows from a palette: the surface color at
    /// rest, the accent for the selected row, with on-accent text on it. A stock
    /// list box keeps the system window color and the system selection blue
    /// whatever the window wears, so every list in the Settings and Manage
    /// windows goes through here.
    /// </summary>
    public static void OwnerDrawList(ListBox list, Palette palette)
    {
        list.DrawMode = DrawMode.OwnerDrawFixed;
        var surface = Rgb(palette.Surface);
        var text = Rgb(palette.Text);
        var accent = AccentFor(palette);
        var onAccent = OnAccentFor(palette);
        list.DrawItem += (_, e) =>
        {
            if (e.Index < 0 || e.Index >= list.Items.Count) return;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using var brush = new SolidBrush(selected ? accent : surface);
            e.Graphics.FillRectangle(brush, e.Bounds);
            var rect = new Rectangle(e.Bounds.X + 4, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 6), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, list.Items[e.Index]?.ToString() ?? "", list.Font, rect,
                selected ? onAccent : text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            if (!selected && (e.State & DrawItemState.Focus) != 0)
            {
                using var pen = new Pen(accent);
                e.Graphics.DrawRectangle(pen, e.Bounds.X, e.Bounds.Y, e.Bounds.Width - 1, e.Bounds.Height - 1);
            }
        };
    }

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
        b.LostFocus += (_, _) => { b.FlatAppearance.BorderColor = Border; b.FlatAppearance.BorderSize = _p.Design == SurfaceDesign.Neubrutalist ? 2 : 1; };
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
        Theme.PaintSelection(e.Graphics, r, 3, e.Graphics.DpiX / 96.0);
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

/// <summary>A thin accent progress line. Screen readers see a progress bar with its percentage.</summary>
internal sealed class ThinBar : Control
{
    double _value;

    public ThinBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AccessibleRole = AccessibleRole.ProgressBar;
        AccessibleName = Loc.T("a11y.progress", "Progress");
        TabStop = false;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double Value
    {
        get => _value;
        set
        {
            var v = Math.Clamp(value, 0, 1);
            int before = Percent;
            if (Math.Abs(v - _value) < 0.001) return;
            _value = v;
            Invalidate();
            // Tell screen readers in whole-percent steps, not on every tick.
            if (Percent != before && IsHandleCreated)
                AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
        }
    }

    internal int Percent => (int)Math.Round(_value * 100);

    protected override AccessibleObject CreateAccessibilityInstance() => new BarAccessible(this);

    sealed class BarAccessible(ThinBar bar) : ControlAccessibleObject(bar)
    {
        public override AccessibleRole Role => AccessibleRole.ProgressBar;
        public override string? Value { get => bar.Percent + "%"; set { } }
        public override AccessibleStates State => bar.Visible ? AccessibleStates.ReadOnly : AccessibleStates.Invisible;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Theme.Bg);
        using var b = new SolidBrush(Theme.Accent);
        e.Graphics.FillRectangle(b, 0, 0, (int)(Width * _value), Height);
    }
}
