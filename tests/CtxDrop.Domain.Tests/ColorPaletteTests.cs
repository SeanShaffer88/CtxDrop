namespace CtxDrop.Domain.Tests;

public class ColorPaletteTests
{
    [Fact]
    public void Palette_is_deterministic_with_stable_ties_and_shares()
    {
        var colors = ColorPalette.Extract([255, 0, 0, 255, 0, 0, 0, 0, 255, 0, 255, 0], 3);
        Assert.Equal("#FF0000", colors[0].Hex);
        Assert.Equal(.5, colors[0].Share);
        Assert.Equal("#0000FF", colors[1].Hex);
        Assert.Equal("#00FF00", colors[2].Hex);
    }

    [Fact]
    public void Palette_refuses_malformed_and_oversized_buffers()
    {
        Assert.Throws<ArgumentException>(() => ColorPalette.Extract([1, 2]));
        Assert.Throws<ArgumentException>(() => ColorPalette.Extract(new byte[(262144 + 1) * 3]));
    }
}
