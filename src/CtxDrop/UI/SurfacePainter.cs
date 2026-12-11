using System.Drawing.Drawing2D;

namespace CtxDrop.UI;

/// <summary>The shape and depth of a painted surface, independent of its color and layout.</summary>
internal enum SurfaceDesign { Flat, Skeuomorphic, Neumorphic, Material, Polymorphic, Neubrutalist }

/// <summary>Shared surface treatment for the Drop-Box and action menu. Drawing never changes hit targets.</summary>
internal static class SurfacePainter
{
    public static void Paint(Graphics g, GraphicsPath outline, Rectangle bounds, SurfaceDesign design,
        Color fill, Color border, Color accent, double scale, bool emphasized = false)
    {
        if (bounds.Width < 2 || bounds.Height < 2) return;
        int D(double dip) => Math.Max(1, (int)Math.Round(dip * scale));
        int edge = Math.Min(D(3), Math.Max(1, Math.Min(bounds.Width, bounds.Height) / 10));
        var saved = g.Save();
        try
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.SetClip(outline, CombineMode.Intersect);
            if (design == SurfaceDesign.Skeuomorphic)
            {
                using var gradient = new LinearGradientBrush(bounds,
                    Theme.Blend(fill, Color.White, 0.13), Theme.Blend(fill, Color.Black, 0.12), 90f);
                g.FillPath(gradient, outline);
            }
            else
            {
                using var brush = new SolidBrush(fill);
                g.FillPath(brush, outline);
            }

            var (x, y, right, bottom) = (bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
            using var light = new SolidBrush(Theme.Blend(fill, Color.White, 0.42));
            using var shade = new SolidBrush(Theme.Blend(fill, Color.Black, 0.25));
            switch (design)
            {
                case SurfaceDesign.Skeuomorphic:
                    // A narrow rim gives the same silhouette a physical edge.
                    g.FillRectangle(light, x, y + edge, bounds.Width, Math.Max(1, edge / 2));
                    g.FillRectangle(shade, x, bottom - 2 * edge, bounds.Width, edge);
                    break;
                case SurfaceDesign.Neumorphic:
                    // Opposed edges give a soft inset effect without hiding the boundary.
                    g.FillRectangle(light, x, y, bounds.Width, edge);
                    g.FillRectangle(light, x, y, edge, bounds.Height);
                    g.FillRectangle(shade, x, bottom - edge, bounds.Width, edge);
                    g.FillRectangle(shade, right - edge, y, edge, bounds.Height);
                    break;
                case SurfaceDesign.Material:
                    g.FillRectangle(shade, x, bottom - edge, bounds.Width, edge);
                    using (var rail = new SolidBrush(accent))
                        g.FillRectangle(rail, x + 2 * edge, y + edge, Math.Max(1, bounds.Width / 6), Math.Max(1, edge / 2));
                    break;
                case SurfaceDesign.Polymorphic:
                    using (var facet = new SolidBrush(Theme.Blend(fill, accent, 0.19)))
                    {
                        // Facets stay near the corners so they do not obstruct the glyph or label.
                        g.FillPolygon(facet, [new Point(x, y), new Point(x + bounds.Width / 3, y),
                            new Point(x, y + bounds.Height / 3)]);
                        g.FillPolygon(facet, [new Point(right, bottom), new Point(right - bounds.Width / 3, bottom),
                            new Point(right, bottom - bounds.Height / 3)]);
                    }
                    break;
                case SurfaceDesign.Neubrutalist:
                    using (var ink = new SolidBrush(border))
                    {
                        // A hard offset edge, inside the original bounds.
                        g.FillRectangle(ink, x, bottom - edge, bounds.Width, edge);
                        g.FillRectangle(ink, right - edge, y, edge, bounds.Height);
                    }
                    break;
            }
        }
        finally { g.Restore(saved); }

        var width = design == SurfaceDesign.Neubrutalist ? D(2.5) : emphasized ? D(3) : D(1.5);
        using var pen = new Pen(border, width);
        g.DrawPath(pen, outline);
    }
}
