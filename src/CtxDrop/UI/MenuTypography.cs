using System.Runtime.InteropServices;

namespace CtxDrop.UI;

internal static class MenuTypography
{
    static int _gdiSystemDpi = 96;

    // WinForms' TextRenderer converts points to pixels using the system DPI
    // captured at startup, not the monitor DPI of the control it paints.
    // Capture the same value after the app sets its DPI awareness.
    internal static void CaptureGdiSystemDpi()
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 14393) && GetDpiForSystem() is > 0 and <= 960 and var dpi)
            _gdiSystemDpi = (int)dpi;
    }

    [DllImport("user32.dll")]
    static extern uint GetDpiForSystem();

    internal static Font GdiFont(string family, int devicePixels) =>
        new(family, PointSizeForGdi(devicePixels, _gdiSystemDpi), GraphicsUnit.Point);

    internal static float PointSizeForGdi(int devicePixels, int gdiSystemDpi)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(devicePixels);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(gdiSystemDpi);
        // WinForms rounds up. Leave a fraction of a pixel below the boundary
        // so the round trip cannot add a pixel because of float rounding.
        return (devicePixels - 0.01f) * 72f / gdiSystemDpi;
    }
}
