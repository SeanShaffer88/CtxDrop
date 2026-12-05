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

    public static Bitmap LoadGdi(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Image img;
        try { img = Image.FromStream(fs, useEmbeddedColorManagement: true, validateImageData: true); }
        catch (Exception ex) when (ex is ArgumentException or OutOfMemoryException or ExternalException)
        {
            throw new ToolException("Couldn't decode this image (unsupported or corrupt).");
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
            return LoadGdi(tmp);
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
        var dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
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

    public static void Save(Bitmap bmp, string path, string fmt, int jpegQuality)
    {
        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        switch (fmt)
        {
            case "jpeg":
                using (var flat = Flatten(bmp, Color.White))
                using (var ep = new EncoderParameters(1))
                {
                    ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)Math.Clamp(jpegQuality, 1, 100));
                    flat.Save(fs, Codec("image/jpeg"), ep);
                }
                break;
            case "png": bmp.Save(fs, ImageFormat.Png); break;
            case "bmp": bmp.Save(fs, ImageFormat.Bmp); break;
            case "gif": bmp.Save(fs, ImageFormat.Gif); break;
            case "tiff": bmp.Save(fs, ImageFormat.Tiff); break;
            default: throw new ArgumentException($"GDI+ can't write {fmt}");
        }
    }

    public static async Task SaveAsync(JobContext c, Bitmap bmp, string path, string fmt, CancellationToken ct, int? quality = null)
    {
        switch (fmt)
        {
            case "webp":
                var tmp = TempFile(".png");
                try
                {
                    Save(bmp, tmp, "png", 0);
                    await Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.EncodeWebp(tmp, path, quality ?? 85), null, ct).ConfigureAwait(false);
                }
                finally { TryDelete(tmp); }
                break;
            case "ico":
                IcoWriter.Write(bmp, path);
                break;
            default:
                Save(bmp, path, fmt, quality ?? c.Settings.JpegQuality);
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
        int side = Math.Max(src.Width, src.Height);
        using var square = new Bitmap(side, side, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(square))
        {
            g.Clear(Color.Transparent);
            g.DrawImage(src, new Rectangle((side - src.Width) / 2, (side - src.Height) / 2, src.Width, src.Height));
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
