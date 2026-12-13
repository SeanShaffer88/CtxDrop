using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Text;

namespace CtxDrop.Tests;

/// <summary>Image actions keep a photo's date, camera and exposure in JPG/TIFF results, and never its GPS location.</summary>
public class PhotoInfoTests
{
    const int MakeTag = 0x010F, Model = 0x0110, Orientation = 0x0112, Taken = 0x9003, GpsLatitude = 0x0002,
        BodySerial = 0xA431, MakerNote = 0x927C, FNumber = 0x829D;

    static readonly List<DropAction> Actions = ActionRegistry.Create(Make.Settings());

    static Task<JobResult> Run(string id, InputItem item) =>
        new JobRunner(1).RunAsync(Actions.Single(a => a.Id == id), [item], Make.NoParams, Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);

    static PropertyItem Prop(int id, short type, byte[] value)
    {
        var p = (PropertyItem)RuntimeHelpers.GetUninitializedObject(typeof(PropertyItem));
        p.Id = id; p.Type = type; p.Len = value.Length; p.Value = value;
        return p;
    }

    static PropertyItem Ascii(int id, string s) => Prop(id, 2, Encoding.ASCII.GetBytes(s + "\0"));

    static PropertyItem Rational(int id, uint num, uint den) =>
        Prop(id, 5, [.. BitConverter.GetBytes(num), .. BitConverter.GetBytes(den)]);

    /// <summary>
    /// A 40×20 JPEG photo taken with a camera that recorded where it was, rotated by EXIF. <paramref name="big"/>
    /// makes a noisy 1200×900 one at quality 100, which Compress can shrink.
    /// </summary>
    static string Photo(TestDir d, int orientation = 1, bool big = false)
    {
        var path = Path.Combine(d.Path, "photo.jpg");
        using var bmp = big ? new Bitmap(1200, 900, PixelFormat.Format24bppRgb) : new Bitmap(40, 20, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Blue);
            g.FillRectangle(Brushes.Red, 0, 0, 20, 20);
        }
        if (big)
        {
            var rnd = new Random(1);
            for (int y = 0; y < bmp.Height; y += 2) for (int x = 0; x < bmp.Width; x += 2)
                bmp.SetPixel(x, y, Color.FromArgb(rnd.Next(256), rnd.Next(256), rnd.Next(256)));
        }
        foreach (var p in new[]
                 {
                     Ascii(MakeTag, "Canon"), Ascii(Model, "EOS R6"), Ascii(Taken, "2024:07:04 18:30:15"),
                     Rational(FNumber, 28, 10), Ascii(BodySerial, "SN123456"), Prop(MakerNote, 7, [1, 2, 3, 4]),
                     Prop(GpsLatitude, 5, [.. BitConverter.GetBytes(40u), .. BitConverter.GetBytes(1u),
                                           .. BitConverter.GetBytes(26u), .. BitConverter.GetBytes(1u),
                                           .. BitConverter.GetBytes(46u), .. BitConverter.GetBytes(1u)]),
                     Prop(Orientation, 3, BitConverter.GetBytes((ushort)orientation)),
                 })
            bmp.SetPropertyItem(p);
        using var ep = new EncoderParameters(1);
        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 100L);
        bmp.Save(path, ImageCodecInfo.GetImageEncoders().First(e => e.MimeType == "image/jpeg"), ep);
        return path;
    }

    static (Dictionary<int, byte[]> Props, Size Size) Open(string path)
    {
        using var img = Image.FromFile(path);
        return (img.PropertyItems.ToDictionary(p => p.Id, p => p.Value ?? []), img.Size);
    }

    static string Text(byte[] v) => Encoding.ASCII.GetString(v).TrimEnd('\0');

    [Fact]
    public async Task A_resized_jpg_keeps_the_lens_of_the_source()
    {
        using var d = new TestDir();
        var source = Photo(d);
        File.WriteAllBytes(source, PhotoInfo.JpegWithExif(File.ReadAllBytes(source), PhotoInfo.BuildTiff(
        [
            Ascii(Model, "iPhone 6"), Ascii(0xA433, "Apple"), Ascii(0xA434, "iPhone 6 back camera"),
        ])));

        var result = await Run("image.half", Make.Item(source, d.Path));

        Assert.Equal(JobStatus.Done, result.Status);
        var exif = PhotoInfo.JpegExif(File.ReadAllBytes(result.Outputs[0]));
        var tags = PhotoInfo.ParseTiff(exif!).ToDictionary(p => p.Id, p => Text(p.Value!));
        Assert.Equal("Apple", tags[0xA433]);
        Assert.Equal("iPhone 6 back camera", tags[0xA434]);
    }

    [Fact]
    public void Numbers_in_a_big_endian_block_are_read_correctly()
    {
        // "MM": IFD0 at 8 with one tag, ISO (0x8827), SHORT, 1 value: 100.
        byte[] tiff = [0x4D, 0x4D, 0, 42, 0, 0, 0, 8, 0, 1, 0x88, 0x27, 0, 3, 0, 0, 0, 1, 0, 100, 0, 0, 0, 0, 0, 0];

        var tag = Assert.Single(PhotoInfo.ParseTiff(tiff));

        Assert.Equal(100, BitConverter.ToUInt16(tag.Value!));
    }

    [Fact]
    public void The_test_photo_really_has_gps_and_a_serial_number()
    {
        using var d = new TestDir();
        var (props, _) = Open(Photo(d));
        Assert.Contains(GpsLatitude, props.Keys);
        Assert.Contains(BodySerial, props.Keys);
        Assert.Equal("Canon", Text(props[MakeTag]));
    }

    [Theory]
    [InlineData("image.jpg")]
    [InlineData("image.half")]
    [InlineData("image.compress")]
    [InlineData("image.flip")]
    [InlineData("image.gray")]
    public async Task Jpg_results_keep_date_and_camera_but_not_location(string action)
    {
        using var d = new TestDir();
        var src = Photo(d, big: action == "image.compress"); // compress keeps only a smaller result
        var res = await Run(action, Make.Item(src, d.Path));
        Assert.Equal(JobStatus.Done, res.Status);
        var (props, _) = Open(res.Outputs[0]);
        Assert.Equal("Canon", Text(props[MakeTag]));
        Assert.Equal("EOS R6", Text(props[Model]));
        Assert.Equal("2024:07:04 18:30:15", Text(props[Taken]));
        Assert.Contains(FNumber, props.Keys);
        Assert.DoesNotContain(props.Keys, k => k <= 0x001F); // no GPS tag at all
        Assert.DoesNotContain(BodySerial, props.Keys);
        Assert.DoesNotContain(MakerNote, props.Keys);
    }

    [Fact]
    public async Task Rotated_photo_stays_upright_and_isnt_turned_twice()
    {
        using var d = new TestDir();
        var src = Photo(d, orientation: 6); // "turn 90° clockwise to view"
        var res = await Run("image.jpg", Make.Item(src, d.Path));
        var (props, size) = Open(res.Outputs[0]);
        Assert.Equal(new Size(20, 40), size);                     // the turn is in the pixels
        Assert.DoesNotContain(Orientation, props.Keys);           // so the tag is gone
        Assert.Equal("2024:07:04 18:30:15", Text(props[Taken]));
    }

    [Fact]
    public async Task Strip_metadata_still_removes_everything()
    {
        using var d = new TestDir();
        var src = Photo(d, orientation: 6); // rotated: strip re-encodes instead of cutting segments
        var res = await Run("image.strip", Make.Item(src, d.Path));
        var (props, _) = Open(res.Outputs[0]);
        Assert.DoesNotContain(MakeTag, props.Keys);
        Assert.DoesNotContain(Taken, props.Keys);
        Assert.DoesNotContain(props.Keys, k => k <= 0x001F);
    }

    [Fact]
    public async Task Png_results_keep_date_and_camera_in_an_exif_chunk()
    {
        using var d = new TestDir();
        var res = await Run("image.png", Make.Item(Photo(d), d.Path));
        Assert.Equal(JobStatus.Done, res.Status);
        var bytes = File.ReadAllBytes(res.Outputs[0]);
        // The details ride in the PNG's eXIf chunk as a TIFF block (GDI+ itself can't show them).
        var tiff = PhotoInfo.PngExif(bytes);
        Assert.NotNull(tiff);
        var props = PhotoInfo.ParseTiff(tiff).ToDictionary(p => p.Id, p => p.Value ?? []);
        Assert.Equal("Canon", Text(props[MakeTag]));
        Assert.Equal("EOS R6", Text(props[Model]));
        Assert.Equal("2024:07:04 18:30:15", Text(props[Taken]));
        Assert.Contains(FNumber, props.Keys);
        Assert.DoesNotContain(props.Keys, k => k <= 0x001F); // no GPS tag at all
        Assert.DoesNotContain(BodySerial, props.Keys);
        Assert.DoesNotContain(MakerNote, props.Keys);
        // And PhotoInfo.Read finds them again on the PNG itself.
        var read = PhotoInfo.Read(res.Outputs[0]).ToDictionary(p => p.Id, p => p.Value ?? []);
        Assert.Equal("Canon", Text(read[MakeTag]));
    }

    [Fact]
    public async Task Png_source_details_reach_a_jpg_result()
    {
        using var d = new TestDir();
        // A PNG whose only details are in its eXIf chunk (as other editors write them).
        var pngPath = Path.Combine(d.Path, "shot.png");
        using (var bmp = new Bitmap(40, 20))
        {
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.Green);
            bmp.Save(pngPath, ImageFormat.Png);
        }
        var items = new[] { Ascii(MakeTag, "Canon"), Ascii(Taken, "2024:07:04 18:30:15") };
        File.WriteAllBytes(pngPath, PhotoInfo.PngWithExif(File.ReadAllBytes(pngPath), PhotoInfo.BuildTiff(items)));
        var res = await Run("image.jpg", Make.Item(pngPath, d.Path));
        var (props, _) = Open(res.Outputs[0]);
        Assert.Equal("Canon", Text(props[MakeTag]));
        Assert.Equal("2024:07:04 18:30:15", Text(props[Taken]));
    }

    [Fact]
    public void Tiff_blocks_round_trip_the_kept_tags()
    {
        var items = new[]
        {
            Ascii(MakeTag, "Canon"), Ascii(Model, "EOS R6"), Ascii(Taken, "2024:07:04 18:30:15"),
            Rational(FNumber, 28, 10), Ascii(BodySerial, "SN123456"), Prop(GpsLatitude, 5, [1, 0, 0, 0, 1, 0, 0, 0]),
        };
        var back = PhotoInfo.ParseTiff(PhotoInfo.BuildTiff(items)).ToDictionary(p => p.Id, p => p.Value ?? []);
        Assert.Equal("Canon", Text(back[MakeTag]));
        Assert.Equal("EOS R6", Text(back[Model]));
        Assert.Equal("2024:07:04 18:30:15", Text(back[Taken]));
        Assert.Contains(FNumber, back.Keys);
        Assert.DoesNotContain(BodySerial, back.Keys);   // not a kept tag: never written
        Assert.DoesNotContain(back.Keys, k => k <= 0x001F);
    }

    // ── WebP chunks (unit level: no FFmpeg in the test run, so the chunk surgery is checked directly) ──

    static byte[] WebpChunk(string type, byte[] data)
    {
        var chunk = new byte[8 + data.Length + (data.Length & 1)];
        Encoding.ASCII.GetBytes(type, chunk.AsSpan());
        BitConverter.GetBytes((uint)data.Length).CopyTo(chunk, 4);
        data.CopyTo(chunk, 8);
        return chunk;
    }

    static byte[] MinimalWebp(bool withVp8x)
    {
        // A VP8L chunk for a 40×20 image: signature byte, then width-1 and height-1 in 14 bits each.
        uint bits = (40 - 1) | ((uint)(20 - 1) << 14);
        var vp8l = new byte[9];
        vp8l[0] = 0x2F;
        BitConverter.GetBytes(bits).CopyTo(vp8l, 1);
        var body = withVp8x
            ? [.. WebpChunk("VP8X", new byte[10]), .. WebpChunk("VP8L", vp8l)]
            : WebpChunk("VP8L", vp8l);
        var file = new byte[12 + body.Length];
        Encoding.ASCII.GetBytes("RIFF", file.AsSpan());
        BitConverter.GetBytes((uint)(file.Length - 8)).CopyTo(file, 4);
        Encoding.ASCII.GetBytes("WEBP", file.AsSpan(8));
        body.CopyTo(file, 12);
        return file;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Webp_exif_chunk_round_trips_and_sets_the_vp8x_flag(bool withVp8x)
    {
        var tiff = PhotoInfo.BuildTiff([Ascii(MakeTag, "Canon"), Ascii(Taken, "2024:07:04 18:30:15")]);
        var webp = PhotoInfo.WebpWithExif(MinimalWebp(withVp8x), tiff);
        Assert.Equal(tiff, PhotoInfo.WebpExif(webp));
        Assert.Equal((uint)(webp.Length - 8), BitConverter.ToUInt32(webp, 4)); // RIFF size follows the file
        int vp8x = System.Text.Encoding.ASCII.GetString(webp).IndexOf("VP8X", StringComparison.Ordinal);
        Assert.True(vp8x > 0);
        Assert.True((webp[vp8x + 8] & 0x08) != 0); // EXIF flag
        // Replacing the details doesn't stack a second EXIF chunk.
        var again = PhotoInfo.WebpWithExif(webp, tiff);
        Assert.Equal(tiff, PhotoInfo.WebpExif(again));
        Assert.Equal(webp.Length, again.Length);
    }

    // ── HEIC: a hand-built ISO-BMFF file whose Exif item carries the same photo ──

    static byte[] Box(string type, params byte[][] parts)
    {
        var payload = parts.SelectMany(p => p).ToArray();
        var box = new byte[8 + payload.Length];
        BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(payload.Length + 8)).CopyTo(box, 0);
        Encoding.ASCII.GetBytes(type, box.AsSpan(4));
        payload.CopyTo(box, 8);
        return box;
    }

    static byte[] FullBox(string type, byte version, params byte[][] parts) =>
        Box(type, [[version, 0, 0, 0], .. parts]);

    static byte[] U16(int v) => BitConverter.GetBytes((ushort)System.Net.IPAddress.HostToNetworkOrder((short)v));
    static byte[] U32(int v) => BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(v));

    static string HeicPhoto(TestDir d)
    {
        var items = new[] { Ascii(MakeTag, "Canon"), Ascii(Model, "EOS R6"), Ascii(Taken, "2024:07:04 18:30:15"), Rational(FNumber, 28, 10) };
        var tiff = PhotoInfo.BuildTiff(items);
        var exifItem = new byte[4 + tiff.Length];
        U32(4).CopyTo(exifItem, 0); // the TIFF header starts 4 bytes in
        tiff.CopyTo(exifItem, 4);

        var infe = FullBox("infe", 2, U16(1), U16(0), "Exif"u8.ToArray(), "Exif\0"u8.ToArray());
        var iinf = FullBox("iinf", 0, U16(1), infe);
        byte[] Iloc(int extentOffset) => FullBox("iloc", 1,
            [0x44, 0x00], U16(1), U16(1), U16(0), U16(0), U16(1), U32(extentOffset), U32(exifItem.Length));
        var ftyp = Box("ftyp", "heic"u8.ToArray(), U32(0), "heic"u8.ToArray(), "mif1"u8.ToArray());

        var meta = FullBox("meta", 0, iinf, Iloc(0));
        int exifAt = ftyp.Length + meta.Length;
        meta = FullBox("meta", 0, iinf, Iloc(exifAt)); // same size: the offset field is fixed-width

        var path = Path.Combine(d.Path, "photo.heic");
        File.WriteAllBytes(path, [.. ftyp, .. meta, .. exifItem]);
        return path;
    }

    [Fact]
    public void Heic_details_are_read_from_the_exif_item()
    {
        using var d = new TestDir();
        var path = HeicPhoto(d);
        Assert.NotNull(PhotoInfo.ReadIsobmffExif(path));
        var props = PhotoInfo.Read(path).ToDictionary(p => p.Id, p => p.Value ?? []);
        Assert.Equal("Canon", Text(props[MakeTag]));
        Assert.Equal("EOS R6", Text(props[Model]));
        Assert.Equal("2024:07:04 18:30:15", Text(props[Taken]));
        Assert.Contains(FNumber, props.Keys);
        Assert.DoesNotContain(props.Keys, k => k <= 0x001F);
    }

    [Fact]
    public void HeicAndAvif_probe_metadata_keeps_camera_details_but_not_location_or_serials()
    {
        const string json = """
        {"format":{"tags":{
          "make":"Apple","model":"iPhone","date_time_original":"2025-03-04T12:13:14Z",
          "lens_model":"iPhone back camera","gps_latitude":"47.6","body_serial_number":"private"
        }}}
        """;
        var props = PhotoInfo.ParseProbeJson(json).ToDictionary(p => p.Id, p => p.Value!);
        Assert.Equal("Apple", Text(props[MakeTag]));
        Assert.Equal("iPhone", Text(props[Model]));
        Assert.Equal("2025:03:04 12:13:14", Text(props[Taken]));
        Assert.Equal("iPhone back camera", Text(props[0xA434]));
        Assert.Equal("+00:00", Text(props[0x9011])); // OffsetTimeOriginal: the "Z"
        Assert.DoesNotContain(GpsLatitude, props.Keys);
        Assert.DoesNotContain(BodySerial, props.Keys);
    }

    /// <summary>The clock time is kept as written whatever this computer's time zone; the zone goes in its own tag.</summary>
    [Theory]
    [InlineData("2025-03-04T12:13:14Z", "2025:03:04 12:13:14", "+00:00")]
    [InlineData("2025-03-04T07:13:14-0500", "2025:03:04 07:13:14", "-05:00")]
    [InlineData("2025-03-04T21:13:14+09:00", "2025:03:04 21:13:14", "+09:00")]
    [InlineData("2025-03-04 12:13:14", "2025:03:04 12:13:14", null)]
    [InlineData("2025:03:04 12:13:14", "2025:03:04 12:13:14", null)]
    public void Dates_keep_their_clock_time_and_zone(string value, string date, string? offset)
    {
        Assert.Equal((date, offset), PhotoInfo.ToExifDate(value));
    }

    [Fact]
    public void Garbage_dates_are_left_out() => Assert.Null(PhotoInfo.ToExifDate("not a date"));
}
