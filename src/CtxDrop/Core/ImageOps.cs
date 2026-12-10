using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace CtxDrop.Core;

/// <summary>
/// Image work through GDI+ (built into Windows, no extra binaries). Formats GDI+ can't read
/// (WebP, HEIC, AVIF) are decoded by FFmpeg to a temp PNG first, so every operation works on them.
/// </summary>
public static class ImageOps
{
    const int OrientationTag = 0x0112;

    /// <summary>
    /// Largest image opened or made, in pixels. Each is held as 32-bit pixels (400 MB at the limit), often twice
    /// during an operation; beyond this GDI+ fails with "Parameter is not valid" or the process runs out of memory.
    /// </summary>
    public const long MaxPixels = 100_000_000;

    static string Megapixels => $"{MaxPixels / 1_000_000} megapixels";

    /// <summary>A new 32-bit (or <paramref name="format"/>) bitmap, refused with a clear message when it would pass <see cref="MaxPixels"/>.</summary>
    public static Bitmap NewBitmap(int w, int h, PixelFormat format = PixelFormat.Format32bppArgb)
    {
        if ((long)w * h > MaxPixels)
            throw new ToolException(string.Format(CultureInfo.InvariantCulture,
                "The result would be too large ({0}×{1} px; the limit is {2}).", w, h, Megapixels));
        return new Bitmap(w, h, format);
    }

    /// <param name="name">The name shown in messages (the input's, when <paramref name="path"/> is a temp file).</param>
    public static Bitmap LoadGdi(string path, string? name = null)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        // Read the size from the header before decoding, so a huge image is refused without allocating it.
        try
        {
            using var probe = Image.FromStream(fs, useEmbeddedColorManagement: false, validateImageData: false);
            if ((long)probe.Width * probe.Height > MaxPixels)
                throw new ToolException(string.Format(CultureInfo.InvariantCulture, "{0} is too large ({1}×{2} px; the limit is {3}).",
                    name ?? Path.GetFileName(path), probe.Width, probe.Height, Megapixels));
        }
        catch (Exception ex) when (ex is ArgumentException or OutOfMemoryException or ExternalException)
        {
            throw new ToolException("CtxDrop cannot decode this image (unsupported or corrupt).");
        }
        fs.Position = 0;
        Image img;
        try { img = Image.FromStream(fs, useEmbeddedColorManagement: true, validateImageData: true); }
        catch (Exception ex) when (ex is ArgumentException or OutOfMemoryException or ExternalException)
        {
            throw new ToolException("CtxDrop cannot decode this image (unsupported or corrupt).");
        }

        using (img)
        {
            var bmp = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb);
            if (img.HorizontalResolution > 0 && img.VerticalResolution > 0)
                bmp.SetResolution(img.HorizontalResolution, img.VerticalResolution);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImage(img, new Rectangle(0, 0, img.Width, img.Height));
            }
            // Bake in EXIF orientation so phone photos stay upright after metadata is dropped.
            bmp.RotateFlip(ToRotateFlip(Orientation(img)));
            return bmp;
        }
    }

    /// <summary>
    /// Loads an image with its frames intact, so an animated GIF stays animated
    /// when a control shows it. <see cref="LoadGdi"/> cannot serve here: it draws
    /// onto a fresh bitmap, which keeps one frame only. The file bytes are read
    /// first, so the file itself is never locked. The memory stream must outlive
    /// the image (GDI+ reads from it as frames are shown), so it is deliberately
    /// left undisposed: a stream over a byte array holds no system resources and
    /// is collected with the image.
    /// </summary>
    public static Image LoadAnimated(string path, string? name = null)
    {
        if (TryProbeSize(path) is { } s && (long)s.W * s.H > MaxPixels)
            throw new ToolException(string.Format(CultureInfo.InvariantCulture, "{0} is too large ({1}×{2} px; the limit is {3}).",
                name ?? Path.GetFileName(path), s.W, s.H, Megapixels));
        var bytes = File.ReadAllBytes(path);
        try { return Image.FromStream(new MemoryStream(bytes), useEmbeddedColorManagement: false, validateImageData: true); }
        catch (Exception ex) when (ex is ArgumentException or OutOfMemoryException or ExternalException)
        {
            throw new ToolException("CtxDrop cannot decode this image (unsupported or corrupt).");
        }
    }

    /// <summary>An image's size from its header alone (no pixel decode); null when it can't be read that way.</summary>
    public static (int W, int H)? TryProbeSize(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var probe = Image.FromStream(fs, useEmbeddedColorManagement: false, validateImageData: false);
            return (probe.Width, probe.Height);
        }
        catch (Exception ex) when (ex is ArgumentException or OutOfMemoryException or ExternalException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// An item's displayed size: from the header for GDI+ formats (EXIF orientation applied, as
    /// <see cref="LoadGdi"/> applies it), from <c>ffmpeg -i</c> for the rest.
    /// </summary>
    public static async Task<(int W, int H)?> ProbeSizeAsync(JobContext c, InputItem item, CancellationToken ct)
    {
        if (item.GdiDecodable)
        {
            var s = TryProbeSize(item.Path);
            return s is { } v && ReadOrientation(item.Path) is >= 5 and <= 8 ? (v.H, v.W) : s;
        }
        return c.Tools.Ffmpeg is { } exe ? await Ffmpeg.ProbeSizeAsync(exe, item.Path, ct).ConfigureAwait(false) : null;
    }

    /// <summary>
    /// Loads an image already shrunk to fit (maxW, maxH) when it is larger than that, so batch work over
    /// many large photos never holds a full-size copy it doesn't need. Formats FFmpeg decodes (HEIC, AVIF,
    /// WebP…) are decoded at the reduced size outright; GDI+ formats have no reduced decode, so they take
    /// one full decode — one image at a time — and an immediate resize. Never upscales.
    /// </summary>
    public static async Task<Bitmap> LoadReducedAsync(JobContext c, InputItem item, CancellationToken ct, int maxW, int maxH)
    {
        var size = await ProbeSizeAsync(c, item, ct).ConfigureAwait(false);
        if (size is not { } s || s.W <= maxW && s.H <= maxH) return await LoadAsync(c, item, ct).ConfigureAwait(false);
        if (!item.GdiDecodable && c.Tools.Ffmpeg is { } exe)
        {
            var tmp = TempFile(".png");
            try
            {
                await Ffmpeg.RunAsync(exe, FfArgs.DecodeImageScaled(item.Path, tmp, maxW, maxH), null, ct).ConfigureAwait(false);
                return LoadGdi(tmp, item.Name);
            }
            catch (ToolException) { /* e.g. a format FFmpeg dislikes: decode fully below */ }
            finally { TryDelete(tmp); }
        }
        using var full = await LoadAsync(c, item, ct).ConfigureAwait(false);
        var (w, h) = FitWithin(full.Width, full.Height, maxW, maxH);
        return Resize(full, w, h);
    }

    public static Task<Bitmap> LoadAsync(JobContext c, CancellationToken ct) => LoadAsync(c, c.Item, ct);

    public static async Task<Bitmap> LoadAsync(JobContext c, InputItem item, CancellationToken ct)
    {
        if (item.GdiDecodable)
        {
            try { return LoadGdi(item.Path); }
            catch (ToolException) when (c.Tools.Ffmpeg != null) { /* e.g. CMYK JPEG: let FFmpeg try */ }
        }
        var tmp = TempFile(".png");
        try
        {
            await Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.DecodeImage(item.Path, tmp), null, ct).ConfigureAwait(false);
            return LoadGdi(tmp, item.Name);
        }
        finally { TryDelete(tmp); }
    }

    public static int ReadOrientation(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var img = Image.FromStream(fs, false, false);
            return Orientation(img);
        }
        catch (Exception ex) when (ex is ArgumentException or OutOfMemoryException or ExternalException or IOException)
        {
            return 1;
        }
    }

    static int Orientation(Image img)
    {
        if (Array.IndexOf(img.PropertyIdList, OrientationTag) < 0) return 1;
        var v = img.GetPropertyItem(OrientationTag)?.Value;
        return v is { Length: >= 2 } ? BitConverter.ToUInt16(v, 0) : 1;
    }

    public static RotateFlipType ToRotateFlip(int orientation) => orientation switch
    {
        2 => RotateFlipType.RotateNoneFlipX,
        3 => RotateFlipType.Rotate180FlipNone,
        4 => RotateFlipType.Rotate180FlipX,
        5 => RotateFlipType.Rotate90FlipX,
        6 => RotateFlipType.Rotate90FlipNone,
        7 => RotateFlipType.Rotate270FlipX,
        8 => RotateFlipType.Rotate270FlipNone,
        _ => RotateFlipType.RotateNoneFlipNone,
    };

    /// <summary>Fits (w,h) inside (maxW,maxH) keeping aspect; never upscales. 0 means unbounded.</summary>
    public static (int W, int H) FitWithin(int w, int h, int maxW, int maxH)
    {
        double s = 1;
        if (maxW > 0) s = Math.Min(s, (double)maxW / w);
        if (maxH > 0) s = Math.Min(s, (double)maxH / h);
        return (Math.Max(1, (int)Math.Round(w * s)), Math.Max(1, (int)Math.Round(h * s)));
    }

    public static (int W, int H) ScalePercent(int w, int h, double percent) =>
        (Math.Max(1, (int)Math.Round(w * percent / 100)), Math.Max(1, (int)Math.Round(h * percent / 100)));

    public static Bitmap Resize(Bitmap src, int w, int h)
    {
        var dst = NewBitmap(w, h);
        if (src.HorizontalResolution > 0) dst.SetResolution(src.HorizontalResolution, src.VerticalResolution);
        using var g = Graphics.FromImage(dst);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.SmoothingMode = SmoothingMode.HighQuality;
        using var wrap = new ImageAttributes();
        wrap.SetWrapMode(WrapMode.TileFlipXY); // avoids dark fringes at the edges
        g.DrawImage(src, new Rectangle(0, 0, w, h), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, wrap);
        return dst;
    }

    public static Bitmap Flatten(Bitmap src, Color background)
    {
        var dst = new Bitmap(src.Width, src.Height, PixelFormat.Format24bppRgb);
        if (src.HorizontalResolution > 0) dst.SetResolution(src.HorizontalResolution, src.VerticalResolution);
        using var g = Graphics.FromImage(dst);
        g.Clear(background);
        g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height));
        return dst;
    }

    /// <summary>The format "keep format" operations write: the input's own when GDI+ can encode it, otherwise PNG.</summary>
    public static string KeepFormat(InputItem i) => i.Format is "png" or "jpeg" or "bmp" or "gif" or "tiff" ? i.Format : "png";

    public static string KeepExt(InputItem i) => KeepFormat(i) == i.Format ? i.Ext : ".png";

    public static string ExtFor(string fmt) => fmt switch
    {
        "png" => ".png", "jpeg" => ".jpg", "webp" => ".webp", "bmp" => ".bmp",
        "gif" => ".gif", "tiff" => ".tif", "ico" => ".ico",
        _ => throw new ArgumentException($"Unknown image format {fmt}"),
    };

    /// <param name="info">Photo details to write (see <see cref="PhotoInfo"/>): JPEG and TIFF through their
    /// encoders, PNG as an eXIf chunk. WebP takes its EXIF chunk in <see cref="SaveAsync"/>, after FFmpeg.</param>
    public static void Save(Bitmap bmp, string path, string fmt, int jpegQuality, IReadOnlyList<PropertyItem>? info = null)
    {
        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        switch (fmt)
        {
            case "jpeg":
                using (var flat = Flatten(bmp, Color.White))
                using (var ep = new EncoderParameters(1))
                {
                    PhotoInfo.Apply(flat, info);
                    ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)Math.Clamp(jpegQuality, 1, 100));
                    flat.Save(fs, Codec("image/jpeg"), ep);
                }
                break;
            case "png":
                if (info is { Count: > 0 })
                {
                    using var ms = new MemoryStream();
                    bmp.Save(ms, ImageFormat.Png);
                    fs.Write(PhotoInfo.PngWithExif(ms.ToArray(), PhotoInfo.BuildTiff(info)));
                }
                else bmp.Save(fs, ImageFormat.Png);
                break;
            case "bmp": bmp.Save(fs, ImageFormat.Bmp); break;
            case "gif": bmp.Save(fs, ImageFormat.Gif); break;
            case "tiff": PhotoInfo.Apply(bmp, info); bmp.Save(fs, ImageFormat.Tiff); break;
            default: throw new ArgumentException($"GDI+ can't write {fmt}");
        }
    }

    /// <summary>
    /// Saves the result of a one-image action. JPG, TIFF, PNG and WebP results keep the source's photo details
    /// (date taken, camera, exposure; never GPS) unless <paramref name="keepInfo"/> is false. The details are
    /// read from the source whatever container holds them — including HEIC/AVIF, whose pixels FFmpeg decoded.
    /// </summary>
    public static async Task SaveAsync(JobContext c, Bitmap bmp, string path, string fmt, CancellationToken ct, int? quality = null, bool keepInfo = true)
    {
        switch (fmt)
        {
            case "webp":
                var tmp = TempFile(".png");
                try
                {
                    Save(bmp, tmp, "png", 0);
                    await Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.EncodeWebp(tmp, path, quality ?? 85), null, ct).ConfigureAwait(false);
                    // FFmpeg encoded from a bare PNG, so the details go in as the WebP's EXIF chunk afterwards.
                    if (keepInfo && PhotoInfo.Read(c.Item.Path) is { Count: > 0 } webpInfo)
                    {
                        var bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
                        await File.WriteAllBytesAsync(path, PhotoInfo.WebpWithExif(bytes, PhotoInfo.BuildTiff(webpInfo)), ct).ConfigureAwait(false);
                    }
                }
                finally { TryDelete(tmp); }
                break;
            case "ico":
                IcoWriter.Write(bmp, path);
                break;
            default:
                var info = keepInfo && fmt is "jpeg" or "tiff" or "png" ? PhotoInfo.Read(c.Item.Path, c.Tools.Ffmpeg) : null;
                Save(bmp, path, fmt, quality ?? c.Settings.JpegQuality, info);
                break;
        }
    }

    internal static ImageCodecInfo Codec(string mime) =>
        ImageCodecInfo.GetImageEncoders().First(e => e.MimeType == mime);

    public static string TempFile(string ext)
    {
        Directory.CreateDirectory(AppPaths.TempDir);
        return Path.Combine(AppPaths.TempDir, Guid.NewGuid().ToString("N") + ext);
    }

    public static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>Writes a multi-size .ico with PNG-compressed entries (supported since Windows Vista).</summary>
public static class IcoWriter
{
    public static readonly int[] Sizes = [16, 24, 32, 48, 64, 128, 256];

    public static void Write(Bitmap src, string path)
    {
        // The largest icon is 256 px: shrink first, so a wide panorama doesn't become a huge square canvas.
        var (fitW, fitH) = ImageOps.FitWithin(src.Width, src.Height, 256, 256);
        int side = Math.Max(fitW, fitH);
        using var square = new Bitmap(side, side, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(square))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(src, new Rectangle((side - fitW) / 2, (side - fitH) / 2, fitW, fitH));
        }

        var sizes = Sizes.Where(s => s <= Math.Max(side, 16)).ToList();
        var pngs = sizes.Select(s =>
        {
            using var r = ImageOps.Resize(square, s, s);
            using var ms = new MemoryStream();
            r.Save(ms, ImageFormat.Png);
            return ms.ToArray();
        }).ToList();

        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        using var w = new BinaryWriter(fs);
        w.Write((ushort)0);
        w.Write((ushort)1);
        w.Write((ushort)sizes.Count);
        int offset = 6 + 16 * sizes.Count;
        for (int i = 0; i < sizes.Count; i++)
        {
            byte dim = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
            w.Write(dim); w.Write(dim);
            w.Write((byte)0); w.Write((byte)0);
            w.Write((ushort)1); w.Write((ushort)32);
            w.Write((uint)pngs[i].Length);
            w.Write((uint)offset);
            offset += pngs[i].Length;
        }
        foreach (var png in pngs) w.Write(png);
    }
}
