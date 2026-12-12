namespace CtxDrop.Tests;

public class BarcodeTests
{
    [Theory]
    [InlineData("qr", "CtxDrop — local ✓")]
    [InlineData("code128", "CTXDROP-1234")]
    [InlineData("ean13", "5901234123457")]
    public void Codes_round_trip_through_raw_pixels_without_graphics_frameworks(string format, string text)
    {
        var image = BarcodeUtilities.Encode(text, format);
        var rgb = new byte[image.Width * image.Height * 3];
        for (int i = 0, j = 0; i < image.Bgra.Length; i += 4, j += 3)
        { rgb[j] = image.Bgra[i + 2]; rgb[j + 1] = image.Bgra[i + 1]; rgb[j + 2] = image.Bgra[i]; }
        Assert.Equal(text, BarcodeUtilities.Decode(rgb, image.Width, image.Height)?.Text);
    }

    [Fact]
    public void Codec_bounds_and_invalid_formats_are_enforced()
    {
        Assert.Throws<ArgumentException>(() => BarcodeUtilities.Encode(new string('a', 2049), "qr"));
        Assert.Throws<ArgumentException>(() => BarcodeUtilities.Encode("text", "ean13"));
        Assert.Throws<ArgumentException>(() => BarcodeUtilities.Decode([1, 2, 3], 2048, 2048));
    }
}
