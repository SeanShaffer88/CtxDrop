namespace CtxDrop.Core;

/// <summary>Window placement math, kept free of UI types beyond System.Drawing so it can be unit-tested.</summary>
public static class Placement
{
    /// <summary>Moves a window of the given size so it sits fully inside the area (with a margin).</summary>
    public static Point Clamp(Point p, Size size, Rectangle area, int margin)
    {
        int x = Math.Min(p.X, area.Right - size.Width - margin);
        int y = Math.Min(p.Y, area.Bottom - size.Height - margin);
        x = Math.Max(x, area.Left + margin);
        y = Math.Max(y, area.Top + margin);
        return new Point(x, y);
    }

    /// <summary>Default spot for the floating drop target: bottom-right of the primary work area.</summary>
    public static Point DefaultTarget(Size size, Rectangle primaryArea, int margin) =>
        new(primaryArea.Right - size.Width - margin, primaryArea.Bottom - size.Height - margin);

    /// <summary>
    /// Restores a saved position if at least a usable part of the window would be on some screen
    /// (monitors get unplugged and resolutions change); otherwise returns null.
    /// </summary>
    public static Point? RestoreSaved(int? x, int? y, Size size, IEnumerable<Rectangle> areas)
    {
        if (x is null || y is null) return null;
        var rect = new Rectangle(x.Value, y.Value, size.Width, size.Height);
        foreach (var a in areas)
        {
            var hit = Rectangle.Intersect(a, rect);
            if (hit.Width >= size.Width / 2 && hit.Height >= size.Height / 2)
                return Clamp(rect.Location, size, a, 0);
        }
        return null;
    }

    /// <summary>Places a menu beside an anchor (the drop target): left of it if there is room, else right.</summary>
    public static Point BesideAnchor(Rectangle anchor, Size size, Rectangle area, int gap)
    {
        int x = anchor.Left - size.Width - gap;
        if (x < area.Left) x = anchor.Right + gap;
        return Clamp(new Point(x, anchor.Top), size, area, gap);
    }

    /// <summary>Gaps kept between a snapped window and each edge of the work area.</summary>
    public readonly record struct Gaps(int Left, int Top, int Right, int Bottom)
    {
        public static Gaps All(int g) => new(g, g, g, g);
    }

    /// <summary>
    /// Snaps a window to its resting spot by each work-area edge (and so the corners) when it is within
    /// <paramref name="distance"/> pixels of that spot or past it; otherwise returns the point unchanged.
    /// </summary>
    public static Point Snap(Point p, Size size, Rectangle area, int distance, Gaps gap)
    {
        int left = area.Left + gap.Left, right = area.Right - size.Width - gap.Right;
        int top = area.Top + gap.Top, bottom = area.Bottom - size.Height - gap.Bottom;
        int x = p.X, y = p.Y;
        if (x <= left + distance) x = left;
        else if (x >= right - distance) x = right;
        if (y <= top + distance) y = top;
        else if (y >= bottom - distance) y = bottom;
        return new Point(x, y);
    }

    /// <summary>
    /// Gaps for a screen: <paramref name="gap"/> on every edge, <paramref name="taskbarGap"/> on the edge(s)
    /// where the taskbar takes space (where the work area is smaller than the screen), so the taskbar's own
    /// tooltips (such as "Show desktop") don't cover the window.
    /// </summary>
    public static Gaps GapsFor(Rectangle bounds, Rectangle area, int gap, int taskbarGap) => new(
        area.Left > bounds.Left ? taskbarGap : gap,
        area.Top > bounds.Top ? taskbarGap : gap,
        area.Right < bounds.Right ? taskbarGap : gap,
        area.Bottom < bounds.Bottom ? taskbarGap : gap);

    /// <summary>Whether a press-and-move counts as a drag (rather than a click) given the system drag threshold.</summary>
    public static bool ExceedsThreshold(Point start, Point now, Size threshold) =>
        Math.Abs(now.X - start.X) > threshold.Width / 2 || Math.Abs(now.Y - start.Y) > threshold.Height / 2;
}
