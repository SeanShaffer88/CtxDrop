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

    /// <summary>
    /// Snaps a window to the work area's edges (and so its corners) when it is within
    /// <paramref name="distance"/> pixels of one; otherwise returns the point unchanged.
    /// </summary>
    public static Point Snap(Point p, Size size, Rectangle area, int distance, int margin)
    {
        int x = p.X, y = p.Y;
        if (Math.Abs(x - area.Left) <= distance) x = area.Left + margin;
        else if (Math.Abs(area.Right - (x + size.Width)) <= distance) x = area.Right - size.Width - margin;
        if (Math.Abs(y - area.Top) <= distance) y = area.Top + margin;
        else if (Math.Abs(area.Bottom - (y + size.Height)) <= distance) y = area.Bottom - size.Height - margin;
        return new Point(x, y);
    }

    /// <summary>Whether a press-and-move counts as a drag (rather than a click) given the system drag threshold.</summary>
    public static bool ExceedsThreshold(Point start, Point now, Size threshold) =>
        Math.Abs(now.X - start.X) > threshold.Width / 2 || Math.Abs(now.Y - start.Y) > threshold.Height / 2;
}
