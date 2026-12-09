namespace CtxDrop.Core;

/// <summary>
/// The drop box's three designs and their geometry rules. A design sets the window's
/// shape and size; the theme owns the colors (the Tile design rests on the graphite
/// palette until a drop is ready — see Theme). Every design draws a solid border;
/// none is ever dashed. Kept free of UI types beyond plain values so the rules can
/// be unit-tested.
/// </summary>
public static class DropBoxStyle
{
    public const string Tile = "tile";
    public const string Edge = "edge";
    public const string Minimal = "minimal";

    /// <summary>Design ids in menu order, with their English menu names (the &amp; marks the menu key).</summary>
    public static readonly IReadOnlyList<(string Id, string English)> Names =
        [(Tile, "&Tile"), (Edge, "&Edge Tab"), (Minimal, "&Minimal")];

    /// <summary>The classic box size, in logical (96-DPI) pixels.</summary>
    public const int DefaultSize = 92;
    /// <summary>Smallest box edge, in logical pixels.</summary>
    public const int MinSize = 64;
    /// <summary>
    /// Largest stored edge, in logical pixels. This is a sanity cap for the saved value;
    /// the form also clamps the live size to the screen's working area.
    /// </summary>
    public const int MaxSize = 1024;

    /// <summary>The Minimal design's resting edge, in logical (96-DPI) pixels: a small glyph-only square.</summary>
    public const int MinimalSize = 44;

    /// <summary>An Edge Tab's thinnest and thickest cross size, in logical (96-DPI) pixels.</summary>
    public const int EdgeMinThickness = 28;
    public const int EdgeMaxThickness = 40;

    /// <summary>The screen edges an Edge Tab can dock to.</summary>
    public static readonly IReadOnlyList<string> Edges = ["left", "right", "top", "bottom"];

    /// <summary>
    /// A stored design value, trimmed and lower-cased. The old style set maps to its
    /// nearest design — classic, rounded and pill become tile; ghost becomes minimal —
    /// and anything missing or unknown becomes tile, the default design.
    /// </summary>
    public static string Normalize(string? id) => id?.Trim().ToLowerInvariant() switch
    {
        Tile => Tile,
        Edge => Edge,
        Minimal => Minimal,
        "classic" or "rounded" or "pill" => Tile,
        "ghost" => Minimal,
        _ => Tile,
    };

    /// <summary>Clamps a stored logical size into the allowed range.</summary>
    public static int ClampSize(int logical) => Math.Clamp(logical, MinSize, MaxSize);

    /// <summary>
    /// Corner radius in physical pixels for a box of the given physical height.
    /// Tile and Edge keep the long-standing 14-unit radius; Minimal uses a smaller one.
    /// </summary>
    public static float CornerRadius(string? style, int heightPx, double dpiScale) => Normalize(style) switch
    {
        Minimal => (float)(8 * dpiScale),
        _ => (float)(14 * dpiScale),
    };

    /// <summary>
    /// Whether the design paints its label when the label setting is on. Minimal never
    /// paints it: the resting tile is glyph-only at any setting.
    /// </summary>
    public static bool ShowsLabel(string? style, bool showLabel) =>
        showLabel && Normalize(style) != Minimal;

    // ── Edge Tab geometry ───────────────────────────────────────────────────────

    /// <summary>A stored edge value, trimmed and lower-cased; right when missing or unknown.</summary>
    public static string NormalizeEdge(string? edge) =>
        Edges.Contains(edge?.Trim().ToLowerInvariant() ?? "") ? edge!.Trim().ToLowerInvariant() : "right";

    /// <summary>Whether the tab runs down a side edge, so its length is vertical.</summary>
    public static bool EdgeIsVertical(string? edge) => NormalizeEdge(edge) is "left" or "right";

    /// <summary>An Edge Tab's thickness in logical pixels: the saved cross size, held to a tab-like 28–40.</summary>
    public static int EdgeThickness(int logical) => Math.Clamp(logical, EdgeMinThickness, EdgeMaxThickness);

    /// <summary>
    /// The Edge Tab's rectangle inside a working area (all values in the area's pixels):
    /// it hugs the named edge, runs <paramref name="length"/> px along it, and sits
    /// <paramref name="offset"/> px from the area's top (side edges) or left (top and
    /// bottom edges). A negative offset centers the tab; any offset is clamped so the
    /// tab stays fully on its edge.
    /// </summary>
    public static Rectangle EdgeBounds(Rectangle area, string? edge, int length, int thickness, int offset)
    {
        length = Math.Max(1, length);
        thickness = Math.Max(1, thickness);
        var name = NormalizeEdge(edge);
        if (name is "left" or "right")
        {
            int len = Math.Min(length, area.Height);
            int along = offset < 0 ? (area.Height - len) / 2
                : Math.Clamp(offset, 0, Math.Max(0, area.Height - len));
            int x = name == "left" ? area.Left : area.Right - thickness;
            return new Rectangle(x, area.Top + along, thickness, len);
        }
        int lenH = Math.Min(length, area.Width);
        int alongH = offset < 0 ? (area.Width - lenH) / 2
            : Math.Clamp(offset, 0, Math.Max(0, area.Width - lenH));
        int y = name == "top" ? area.Top : area.Bottom - thickness;
        return new Rectangle(area.Left + alongH, y, lenH, thickness);
    }

    /// <summary>
    /// The tab's offset along its edge for a window at <paramref name="location"/>:
    /// the distance from the area's top for side edges, from its left for top and
    /// bottom edges. The form stores this (in physical pixels) so the tab comes
    /// back to the same spot on its edge.
    /// </summary>
    public static int EdgeOffsetFor(string? edge, Point location, Rectangle area) =>
        EdgeIsVertical(edge) ? location.Y - area.Top : location.X - area.Left;

    /// <summary>
    /// The screen edge nearest to a point: the smallest distance to an edge of the
    /// area wins, and ties go in left, right, top, bottom order. A dragged Edge Tab
    /// re-docks to this edge when it is dropped.
    /// </summary>
    public static string NearestEdge(Point p, Rectangle area)
    {
        string best = "left";
        int bd = Math.Abs(p.X - area.Left);
        int dr = Math.Abs(p.X - area.Right);
        if (dr < bd) { best = "right"; bd = dr; }
        int dt = Math.Abs(p.Y - area.Top);
        if (dt < bd) { best = "top"; bd = dt; }
        int db = Math.Abs(p.Y - area.Bottom);
        if (db < bd) { best = "bottom"; bd = db; }
        return best;
    }

    /// <summary>
    /// Which corners an Edge Tab rounds: the two away from its docked edge. The
    /// docked side stays square, flush with the screen edge.
    /// </summary>
    public static (bool TopLeft, bool TopRight, bool BottomRight, bool BottomLeft) EdgeFreeCorners(string? edge) =>
        NormalizeEdge(edge) switch
        {
            "left" => (false, true, true, false),
            "right" => (true, false, false, true),
            "top" => (false, false, true, true),
            _ => (true, true, false, false), // bottom
        };
}
