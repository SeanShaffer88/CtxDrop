using System.Drawing.Drawing2D;
using System.Globalization;
using System.Xml.Linq;

namespace CtxDrop.UI;

/// <summary>The two outer faces of the app mark, in the tile's existing theme color.</summary>
internal static class DropGateGlyph
{
    static readonly PointF[][] Faces = LoadFaces();

    static PointF[][] LoadFaces()
    {
        using var stream = typeof(DropGateGlyph).Assembly.GetManifestResourceStream("CtxDrop.DropGate.svg")
            ?? throw new InvalidOperationException("Missing Drop Gate artwork.");
        var svg = XDocument.Load(stream).Root!;
        return new[] { "left-face", "right-face" }.Select(id =>
            svg.Elements().Single(e => (string?)e.Attribute("id") == id).Attribute("points")!.Value
                .Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(pair =>
                {
                    var xy = pair.Split(',');
                    return new PointF(float.Parse(xy[0], CultureInfo.InvariantCulture),
                        float.Parse(xy[1], CultureInfo.InvariantCulture));
                }).ToArray()).ToArray();
    }

    public static void Paint(Graphics graphics, Rectangle bounds, float glyphSize, Color color)
    {
        float size = Math.Min(Math.Min(bounds.Width, bounds.Height), glyphSize);
        if (size <= 0) return;

        // Artwork spans X=10..86, Y=13..83 and is centered at (48,48).
        // Keep its cut-out transparent so the surface beneath it remains visible.
        float scale = size / 76f;
        using var path = new GraphicsPath();
        foreach (var face in Faces) path.AddPolygon(face);
        using var transform = new Matrix(scale, 0, 0, scale,
            bounds.X + bounds.Width / 2f - 48 * scale, bounds.Y + bounds.Height / 2f - 48 * scale);
        path.Transform(transform);
        using var brush = new SolidBrush(color);
        graphics.FillPath(brush, path);
    }
}
