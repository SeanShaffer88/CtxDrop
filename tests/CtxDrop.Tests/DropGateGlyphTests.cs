using System.Drawing;
using CtxDrop.UI;
using Xunit;

namespace CtxDrop.Tests;

public class DropGateGlyphTests
{
    [Theory]
    [InlineData(16, true)]
    [InlineData(32, false)]
    [InlineData(64, true)]
    public void The_arrow_cutout_keeps_the_surface_visible(int size, bool lightGlyph)
    {
        using var image = new Bitmap(size, size);
        using var graphics = Graphics.FromImage(image);
        var foreground = lightGlyph ? Color.White : Color.Black;
        var background = lightGlyph ? Color.Black : Color.White;
        graphics.Clear(background);
        DropGateGlyph.Paint(graphics, new Rectangle(0, 0, size, size), size, foreground);
        Assert.Equal(foreground.ToArgb(), image.GetPixel(size / 8, size / 2).ToArgb());
        Assert.Equal(foreground.ToArgb(), image.GetPixel(size * 7 / 8, size / 2).ToArgb());
        Assert.Equal(background.ToArgb(), image.GetPixel(size / 2, size / 2).ToArgb());
    }
}
