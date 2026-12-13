using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace CtxDrop.UI;

/// <summary>How the tile stands: at rest, under the mouse, or ready to take a drop.</summary>
internal enum TileState { Idle, Hover, Ready }

/// <summary>The colors one tile face is painted with, resolved by the caller from the theme (or the graphite palette).</summary>
internal readonly record struct TileFaceColors(Color Fill, Color Border, Color Glyph, Color Label, SurfaceDesign Design = SurfaceDesign.Flat);

/// <summary>
/// Paints the drop tile's face: the solid fill, the border ring, the glyph, the
/// label, and the lock mark. One painter for the live tile and any preview of it,
/// so the two can never drift apart. The caller resolves the colors and the state;
/// this class holds only the layout math — fractions of the box, as the tile has
/// always used, so any size keeps the classic proportions. Every design's border
/// is solid; the dashed idle ring of the old styles is gone.
/// </summary>
internal static class TileFace
{
    /// <summary>
    /// A rounded rectangle path with per-corner rounding. An Edge Tab keeps its
    /// docked corners square and rounds only the two free ones.
    /// </summary>
    public static GraphicsPath CornerPath(Rectangle r, float radius, bool topLeft, bool topRight, bool bottomRight, bool bottomLeft)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        if (d <= 0) { p.AddRectangle(r); return p; }
        // Clockwise from the top-left corner; a square corner is just the meeting of its two edges.
        p.AddLine(r.X + (topLeft ? radius : 0), r.Y, r.Right - (topRight ? radius : 0), r.Y);
        if (topRight) p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddLine(r.Right, r.Y + (topRight ? radius : 0), r.Right, r.Bottom - (bottomRight ? radius : 0));
        if (bottomRight) p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddLine(r.Right - (bottomRight ? radius : 0), r.Bottom, r.X + (bottomLeft ? radius : 0), r.Bottom);
        if (bottomLeft) p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.AddLine(r.X, r.Bottom - (bottomLeft ? radius : 0), r.X, r.Y + (topLeft ? radius : 0));
        if (topLeft) p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>
    /// Paints one tile face into <paramref name="bounds"/>. <paramref name="label"/>
    /// is null when the design or the setting shows no label (the glyph then sits
    /// centered). <paramref name="sideBySide"/> lays the glyph and label along a
    /// wide, short face (a top or bottom Edge Tab) instead of stacking them.
    /// </summary>
    public static void Paint(Graphics g, Rectangle bounds, string style, string edge, TileFaceColors colors,
        Color accent, TileState state, string? label, string glyph, bool sideBySide, bool locked,
        double dpiScale, Font glyphFont, Font labelFont, Font lockFont)
    {
        int S(double v) => (int)Math.Round(v * dpiScale);
        var design = DropBoxStyle.Normalize(style);

        g.Clear(colors.Fill);

        // The border ring sits a step inside the face; its radius follows the design's
        // corner radius, less that step. An Edge Tab rounds the ring's free corners only.
        float radius = design == DropBoxStyle.Tile
            ? S(10)
            : Math.Max(0f, DropBoxStyle.CornerRadius(design, bounds.Height, dpiScale) - S(7));
        var zone = Rectangle.Inflate(bounds, -S(7), -S(7));
        var (tl, tr, br, bl) = design == DropBoxStyle.Edge
            ? DropBoxStyle.EdgeFreeCorners(edge)
            : (true, true, true, true);
        if (colors.Design == SurfaceDesign.Neubrutalist) radius = 0;
        if (zone.Width > 1 && zone.Height > 1)
        {
            radius = Math.Min(radius, Math.Min(zone.Width, zone.Height) / 2f);
            using var path = CornerPath(zone, radius, tl, tr, br, bl);
            var border = state == TileState.Ready && Theme.Contrast(accent, colors.Fill) >= 2 ? accent
                : state == TileState.Hover ? Theme.Blend(colors.Border, accent, 0.5)
                : colors.Border;
            SurfacePainter.Paint(g, path, zone, colors.Design, colors.Fill, border, accent, dpiScale, state == TileState.Ready);
        }

        const TextFormatFlags centered = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
        void DrawGlyph(Rectangle rect)
        {
            if (glyph == Theme.GlyphDownload)
                DropGateGlyph.Paint(g, rect, glyphFont.Size, colors.Glyph);
            else
                TextRenderer.DrawText(g, glyph, glyphFont, rect, colors.Glyph, centered);
        }

        if (sideBySide && label != null)
        {
            var glyphRect = new Rectangle(bounds.X, bounds.Y, bounds.Height, bounds.Height);
            DrawGlyph(glyphRect);
            var labelRect = new Rectangle(bounds.X + bounds.Height, bounds.Y, bounds.Width - bounds.Height, bounds.Height);
            DrawLabel(g, label, labelFont, labelRect, colors.Label, S(3));
        }
        else if (label != null)
        {
            var glyphRect = new Rectangle(bounds.X, bounds.Y + (int)Math.Round(bounds.Height * 0.15), bounds.Width, (int)Math.Round(bounds.Height * 0.43));
            DrawGlyph(glyphRect);
            var labelRect = new Rectangle(bounds.X, bounds.Y + (int)Math.Round(bounds.Height * 0.58), bounds.Width, (int)Math.Round(bounds.Height * 0.27));
            DrawLabel(g, label, labelFont, labelRect, colors.Label, S(3));
        }
        else
        {
            DrawGlyph(bounds);
        }

        if (locked && state != TileState.Ready)
        {
            int minSide = Math.Min(bounds.Width, bounds.Height);
            int lockSize = (int)Math.Round(minSide * 0.15);
            var lockRect = new Rectangle(bounds.Right - (int)Math.Round(minSide * 0.26), bounds.Top + (int)Math.Round(minSide * 0.11), lockSize, lockSize);
            TextRenderer.DrawText(g, Theme.GlyphLock, lockFont, lockRect, colors.Label, centered);
        }
    }

    static void DrawLabel(Graphics g, string text, Font font, Rectangle bounds, Color foreground, int margin)
    {
        var labelBounds = Rectangle.Inflate(bounds, -margin, 0);
        if (labelBounds.Width <= 1 || labelBounds.Height <= 1) return;
        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap,
            Trimming = StringTrimming.EllipsisCharacter,
        };
        using var brush = new SolidBrush(foreground);
        var hint = g.TextRenderingHint;
        try
        {
            // GDI text can leave dark edges when the preview is painted through a bitmap.
            // Grayscale antialiasing keeps the real tile and its preview clean on tinted faces.
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.DrawString(text, font, brush, labelBounds, format);
        }
        finally { g.TextRenderingHint = hint; }
    }

}
