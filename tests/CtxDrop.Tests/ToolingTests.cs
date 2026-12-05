namespace CtxDrop.Tests;

public class FfmpegTests
{
    [Theory]
    [InlineData("90", 90)]
    [InlineData("1:30", 90)]
    [InlineData("01:02:03.5", 3723.5)]
    [InlineData(" 12.25 ", 12.25)]
    public void ParsesTimes(string text, double expected)
    {
        Assert.True(Ffmpeg.TryParseTime(text, out var s));
        Assert.Equal(expected, s, 3);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("1:2:3:4")]
    public void RejectsBadTimes(string text) => Assert.False(Ffmpeg.TryParseTime(text, out _));

    [Fact]
    public void ParsesDurationAndProgress()
    {
        Assert.True(Ffmpeg.TryParseDuration("  Duration: 00:01:02.50, start: 0.000000, bitrate: 1205 kb/s", out var d));
        Assert.Equal(62.5, d, 3);
        Assert.False(Ffmpeg.TryParseDuration("  Duration: N/A, start: 0", out _));
        Assert.True(Ffmpeg.TryParseOutTime("out_time_us=31250000", out var t));
        Assert.Equal(31.25, t, 3);
        Assert.True(Ffmpeg.TryParseOutTime("out_time_ms=1000000", out t));
        Assert.Equal(1, t, 3);
        Assert.False(Ffmpeg.TryParseOutTime("out_time=00:00:01.000000", out _));
    }

    [Fact]
    public void Summaries_AreFriendly()
    {
        Assert.Equal("This file has no audio track.", Ffmpeg.Summarize(["Stream map '0:a:0' matches no streams."]));
        Assert.Contains("full build", Ffmpeg.Summarize(["Unknown encoder 'libx264'"]));
    }

    [Fact]
    public void GifArgs_UsePaletteAndLimits()
    {
        var a = FfArgs.Gif(@"C:\in.mp4", @"C:\out.gif", 15, 480, 2, 5);
        Assert.Equal(["-ss", "2", "-i", @"C:\in.mp4", "-t", "5", "-vf"], a.Take(7));
        Assert.Contains("palettegen", a[7]);
        Assert.Contains("scale='min(480,iw)'", a[7]);
        Assert.Equal(@"C:\out.gif", a[^1]);
    }

    [Fact]
    public void Args_KeepPathsAsSingleArguments()
    {
        // Paths go into argv untouched: no quoting, no shell, so odd names can't inject options.
        var evil = @"C:\x\a"" -y & del *.*.mp4";
        var a = FfArgs.H264(evil, @"C:\o.mp4", 23, 1280);
        Assert.Contains(evil, a);
        Assert.Contains(a, x => x.Contains("force_original_aspect_ratio=decrease"));
        Assert.Equal(["-c:a", "libmp3lame", "-b:a", "192k"], FfArgs.AudioCodec(".MP3"));
    }
}

public class TemplateAndExeTests
{
    [Fact]
    public void ExpandsPlaceholders()
    {
        var vars = new Dictionary<string, string> { ["input"] = @"C:\a b.png", ["stem"] = "a b" };
        Assert.Equal(@"C:\a b.png", Template.Expand("{input}", vars));
        Assert.Equal("--name=a b.out", Template.Expand("--name={stem}.out", vars));
        Assert.Equal("{unknown} {stem}", Template.Expand("{unknown} {{stem}}", vars));
    }

    [Fact]
    public void ResolvesOnlyAbsoluteOrPathPrograms()
    {
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        Assert.Equal(cmd, ExeResolver.Resolve(cmd));
        Assert.NotNull(ExeResolver.Resolve("cmd"));
        Assert.Null(ExeResolver.Resolve(@"tools\thing.exe"));
        Assert.Null(ExeResolver.Resolve(@"C:\nope\missing.exe"));
    }

    [Fact]
    public void CustomAppliesTo_MatchesKindsAndExtensions()
    {
        var png = new InputItem { Path = @"C:\a.png", BaseDir = @"C:\", Kind = FileKind.Image, Format = "png" };
        Assert.True(CustomActions.Matches([], png));
        Assert.True(CustomActions.Matches(["image"], png));
        Assert.True(CustomActions.Matches([".PNG"], png));
        Assert.False(CustomActions.Matches(["video", ".jpg"], png));
    }
}

public class MetadataTests
{
    static byte[] Seg(byte marker, byte[] payload)
    {
        int len = payload.Length + 2;
        return [0xFF, marker, (byte)(len >> 8), (byte)len, .. payload];
    }

    [Fact]
    public void Jpeg_DropsExifCommentsMpf_KeepsIccAdobeAndScan()
    {
        byte[] jfif = Seg(0xE0, "JFIF\0"u8.ToArray());
        byte[] exif = Seg(0xE1, "Exif\0\0GPS-SECRET"u8.ToArray());
        byte[] icc = Seg(0xE2, "ICC_PROFILE\0data"u8.ToArray());
        byte[] mpf = Seg(0xE2, "MPF\0offsets"u8.ToArray());
        byte[] adobe = Seg(0xEE, "Adobe"u8.ToArray());
        byte[] comment = Seg(0xFE, "my comment"u8.ToArray());
        byte[] sos = Seg(0xDA, [1, 1, 0, 0, 63, 0]);
        byte[] scan = [0x12, 0xFF, 0x00, 0x34, 0xFF, 0xD3, 0x56]; // stuffing + restart marker inside the scan
        byte[] trailer = "THUMB-WITH-EXIF"u8.ToArray();
        byte[] src = [0xFF, 0xD8, .. jfif, .. exif, .. icc, .. mpf, .. adobe, .. comment, .. sos, .. scan, 0xFF, 0xD9, .. trailer];

        byte[] expected = [0xFF, 0xD8, .. jfif, .. icc, .. adobe, .. sos, .. scan, 0xFF, 0xD9];
        Assert.Equal(expected, MetadataStripper.StripJpeg(src));
    }

    [Fact]
    public void Png_DropsTextChunks()
    {
        using var d = new TestDir();
        var p = d.Png("a.png", 3, 3);
        var bytes = File.ReadAllBytes(p);
        // Insert a tEXt chunk after IHDR (8-byte signature + 25-byte IHDR chunk).
        byte[] text = [0, 0, 0, 5, .. "tEXt"u8.ToArray(), .. "a\0bcd"u8.ToArray(), 0, 0, 0, 0];
        byte[] withText = [.. bytes[..33], .. text, .. bytes[33..]];

        var stripped = MetadataStripper.StripPng(withText);
        Assert.Equal(bytes, stripped);
        using var ms = new MemoryStream(stripped);
        using var img = Image.FromStream(ms);
        Assert.Equal(3, img.Width);
    }

    [Fact]
    public void RealJpeg_StaysDecodable()
    {
        using var d = new TestDir();
        using (var bmp = new Bitmap(40, 30)) { using var g = Graphics.FromImage(bmp); g.Clear(Color.Orange); bmp.Save(Path.Combine(d.Path, "a.jpg"), System.Drawing.Imaging.ImageFormat.Jpeg); }
        var stripped = MetadataStripper.StripJpeg(File.ReadAllBytes(Path.Combine(d.Path, "a.jpg")));
        using var ms = new MemoryStream(stripped);
        using var img = Image.FromStream(ms);
        Assert.Equal(new Size(40, 30), img.Size);
    }
}

public class ImageOpsTests
{
    [Theory]
    [InlineData(4000, 3000, 1920, 1920, 1920, 1440)]
    [InlineData(3000, 4000, 1920, 1920, 1440, 1920)]
    [InlineData(800, 600, 1920, 1920, 800, 600)]   // never upscales
    [InlineData(1000, 500, 0, 100, 200, 100)]      // 0 = unbounded
    public void FitWithin(int w, int h, int mw, int mh, int ew, int eh) =>
        Assert.Equal((ew, eh), ImageOps.FitWithin(w, h, mw, mh));

    [Fact]
    public void Orientation_MapsAllEightExifValues()
    {
        Assert.Equal(RotateFlipType.Rotate90FlipNone, ImageOps.ToRotateFlip(6));
        Assert.Equal(RotateFlipType.Rotate270FlipNone, ImageOps.ToRotateFlip(8));
        Assert.Equal(RotateFlipType.RotateNoneFlipNone, ImageOps.ToRotateFlip(1));
        Assert.Equal(8, Enumerable.Range(1, 8).Select(ImageOps.ToRotateFlip).Distinct().Count());
    }

    [Fact]
    public void IcoWriter_WritesAllSizesUpToSource()
    {
        using var d = new TestDir();
        using var src = new Bitmap(64, 40);
        var path = Path.Combine(d.Path, "x.ico");
        IcoWriter.Write(src, path);
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(5, BitConverter.ToUInt16(bytes, 4)); // 16,24,32,48,64
        using var icon = new Icon(path, 32, 32);
        Assert.Equal(32, icon.Width);
    }
}
