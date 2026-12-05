using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace CtxDrop.UI;

/// <summary>Follows the Windows app theme (light/dark) and accent color.</summary>
internal static class Theme
{
    public static readonly bool Dark = ReadDark();
    public static readonly Color Accent = ReadAccent();

    public static Color Bg => Dark ? Rgb(0x202020) : Rgb(0xF9F9F9);
    public static Color Surface => Dark ? Rgb(0x2C2C2C) : Rgb(0xFFFFFF);
    public static Color Hover => Dark ? Rgb(0x383838) : Rgb(0xEDEDED);
    public static Color Selection => Blend(Bg, Accent, Dark ? 0.28 : 0.16);
    public static Color Text => Dark ? Rgb(0xF3F3F3) : Rgb(0x1B1B1B);
    public static Color SubText => Dark ? Rgb(0xA6A6A6) : Rgb(0x5F5F5F);
    public static Color Border => Dark ? Rgb(0x454545) : Rgb(0xD2D2D2);
    public static Color Danger => Dark ? Rgb(0xFF7A7A) : Rgb(0xC42B1C);
    public static Color Success => Dark ? Rgb(0x6CCB5F) : Rgb(0x0F7B0F);
    public static Color Warning => Dark ? Rgb(0xF2C14E) : Rgb(0x9D5D00);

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
            FlatStyle = FlatStyle.Flat, BackColor = Surface, ForeColor = Text, TabStop = false,
            UseVisualStyleBackColor = false, Cursor = Cursors.Hand,
        };
        b.FlatAppearance.BorderColor = Border;
        b.FlatAppearance.MouseOverBackColor = Hover;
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
