namespace CtxDrop.Domain;

/// <summary>A logical-pixel size and retained high-resolution wheel fraction.</summary>
public readonly record struct WheelResizeResult(int Width, int Height, int Remainder, bool Changed);

/// <summary>Pure proportional floating-target wheel sizing, shared by both desktop hosts.</summary>
public static class FloatingTargetResize
{
    /// <summary>Each 120 wheel units changes the longest edge by eight logical pixels; smaller edges scale proportionally.</summary>
    public static WheelResizeResult Apply(int width, int height, int delta, int remainder, bool enabled, int minimum, int maximum)
    {
        if (minimum < 1 || maximum < minimum) throw new ArgumentOutOfRangeException(nameof(minimum));
        if (!enabled) return new(width, height, 0, false);
        int originalWidth = width, originalHeight = height;
        width = Math.Clamp(width, minimum, maximum); height = Math.Clamp(height, minimum, maximum);
        long accumulated = (long)delta + Math.Clamp(remainder, -119, 119);
        long notches = accumulated / 120;
        int fraction = (int)(accumulated % 120);
        if (notches != 0)
        {
            double longest = Math.Max(width, height);
            double desired = (longest + notches * 8.0) / longest;
            double smallestScale = (double)minimum / Math.Min(width, height);
            double largestScale = (double)maximum / Math.Max(width, height);
            double scale = Math.Clamp(desired, smallestScale, largestScale);
            width = Math.Clamp((int)Math.Round(width * scale), minimum, maximum);
            height = Math.Clamp((int)Math.Round(height * scale), minimum, maximum);
        }
        return new(width, height, fraction, width != originalWidth || height != originalHeight);
    }
}
