using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json.Nodes;

namespace CtxDrop.Tests;

/// <summary>Images over the pixel limit are refused from their header, before decoding, with a clear message.</summary>
public class ImageLimitTests
{
    /// <summary>A real, tiny PNG file (black, 1 bit per pixel) whose header says <paramref name="w"/>×<paramref name="h"/>.</summary>
    static string HugePng(TestDir d, string name, int w, int h)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, w);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), h);
        ihdr[8] = 1; // bit depth 1, grayscale, no interlace
        Chunk(ms, "IHDR", ihdr);
        using (var raw = new MemoryStream())
        {
            using (var z = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
            {
                var row = new byte[1 + (w + 7) / 8];
                for (int y = 0; y < h; y++) z.Write(row);
            }
            Chunk(ms, "IDAT", raw.ToArray());
        }
        Chunk(ms, "IEND", []);
        return d.File(name, ms.ToArray());
    }

    static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        var body = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(body);
        var crc = new Crc32();
        crc.Append(body);
        var c = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(c, crc.Value);
        s.Write(c);
    }

    static string SmallPng(TestDir d, string name, int w, int h)
    {
        using var bmp = new Bitmap(w, h);
        var path = Path.Combine(d.Path, name);
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        return path;
    }

    static async Task<JsonNode> Run(string action, string[] paths, Dictionary<string, string>? ps = null) =>
        (await Automation.RunAsync(new Automation.RunRequest(action, paths, ps ?? [], null), new Settings(), null, CancellationToken.None))["results"]![0]!;

    [Theory]
    [InlineData("image.half")]
    [InlineData("image.jpg")]
    [InlineData("image.gray")]
    [InlineData("image.thumb")]
    public async Task Huge_images_are_refused_before_decoding(string action)
    {
        using var d = new TestDir();
        var png = HugePng(d, "huge.png", 12_000, 10_000);
        var res = await Run(action, [png]);
        Assert.Equal("failed", (string?)res["status"]);
        Assert.Equal("huge.png is too large (12000×10000 px; the limit is 100 megapixels).", (string?)res["message"]);
    }

    [Fact]
    public async Task Compare_refuses_a_huge_image()
    {
        using var d = new TestDir();
        var res = await Run("image.compare", [SmallPng(d, "a.png", 10, 10), HugePng(d, "huge.png", 12_000, 10_000)]);
        Assert.Equal("failed", (string?)res["status"]);
        Assert.Contains("huge.png is too large", (string?)res["message"]);
    }

    [Fact]
    public async Task Enlarging_past_the_limit_is_refused()
    {
        using var d = new TestDir();
        var png = SmallPng(d, "small.png", 2000, 1000);
        var res = await Run("image.resize", [png], new() { ["percent"] = "1000" });
        Assert.Equal("failed", (string?)res["status"]);
        Assert.Equal("The result would be too large (20000×10000 px; the limit is 100 megapixels).", (string?)res["message"]);
    }

    [Fact]
    public async Task A_wide_image_makes_an_icon_without_a_huge_canvas()
    {
        using var d = new TestDir();
        var res = await Run("image.ico", [SmallPng(d, "wide.png", 20_000, 20)]);
        Assert.Equal("done", (string?)res["status"]);
        var ico = File.ReadAllBytes((string)res["outputs"]![0]!);
        Assert.Equal(IcoWriter.Sizes.Length, BitConverter.ToUInt16(ico, 4)); // every size, 16 to 256 px
        Assert.Equal(0, ico[6 + 16 * (IcoWriter.Sizes.Length - 1)]);       // last entry is 256 px (stored as 0)
    }
}
