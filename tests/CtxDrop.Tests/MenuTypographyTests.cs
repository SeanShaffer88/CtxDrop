using CtxDrop.UI;
using Xunit;

namespace CtxDrop.Tests;

public class MenuTypographyTests
{
    [Theory]
    [InlineData(16, 96, 96, 16)]
    [InlineData(16, 168, 168, 28)]
    [InlineData(16, 168, 96, 28)]
    [InlineData(16, 96, 168, 16)]
    [InlineData(12, 168, 168, 21)]
    [InlineData(14, 144, 120, 21)]
    [InlineData(11, 144, 192, 16)]
    public void Gdi_font_uses_the_monitor_size_once(int logicalPixels, int monitorDpi, int startupDpi, int expectedPixels)
    {
        var devicePixels = (int)Math.Round(logicalPixels * monitorDpi / 96.0);
        var points = MenuTypography.PointSizeForGdi(devicePixels, startupDpi);

        // This is the conversion TextRenderer's font cache applies.
        Assert.Equal(expectedPixels, (int)Math.Ceiling(startupDpi * points / 72));
    }
}
