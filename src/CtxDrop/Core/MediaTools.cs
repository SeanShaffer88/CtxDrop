using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace CtxDrop.Core;

/// <summary>Pixel operations on bitmaps (GDI+ only, no FFmpeg). Each returns a new 32-bpp ARGB bitmap.</summary>
public static class PixelOps
{
    public static Bitmap To32(Bitmap src)
    {
        var dst = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
        if (src.HorizontalResolution > 0) dst.SetResolution(src.HorizontalResolution, src.VerticalResolution);
        using var g = Graphics.FromImage(dst);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height));
        return dst;
    }

    /// <summary>All pixels as ARGB ints, row by row.</summary>
    public static int[] Read(Bitmap bmp32)
    {
        var px = new int[bmp32.Width * bmp32.Height];
        var data = bmp32.LockBits(new Rectangle(0, 0, bmp32.Width, bmp32.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < bmp32.Height; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, px, y * bmp32.Width, bmp32.Width);
        }
        finally { bmp32.UnlockBits(data); }
        return px;
    }

    static void Write(Bitmap bmp32, int[] px)
    {
        var data = bmp32.LockBits(new Rectangle(0, 0, bmp32.Width, bmp32.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < bmp32.Height; y++)
                Marshal.Copy(px, y * bmp32.Width, data.Scan0 + y * data.Stride, bmp32.Width);
        }
        finally { bmp32.UnlockBits(data); }
    }

    static Bitmap Map(Bitmap src, Func<int, int> f)
    {
        var bmp = To32(src);
        var px = Read(bmp);
        for (int i = 0; i < px.Length; i++) px[i] = f(px[i]);
        Write(bmp, px);
        return bmp;
    }

    /// <summary>Rec. 709 luma; alpha kept.</summary>
    public static Bitmap Grayscale(Bitmap src) => Map(src, p =>
    {
        int r = (p >> 16) & 0xFF, g = (p >> 8) & 0xFF, b = p & 0xFF;
        int l = (int)Math.Round(0.2126 * r + 0.7152 * g + 0.0722 * b);
        return (int)(p & 0xFF000000) | (l << 16) | (l << 8) | l;
    });

    /// <summary>Inverts color; alpha kept.</summary>
    public static Bitmap Invert(Bitmap src) => Map(src, p => (int)(p & 0xFF000000) | (~p & 0x00FFFFFF));

    /// <summary>
    /// The smallest rectangle holding everything that differs from the top-left pixel's color
    /// (by more than <paramref name="tolerance"/> per channel). Null when the whole image is that color.
    /// </summary>
    public static Rectangle? ContentBounds(Bitmap src, int tolerance = 12)
    {
        using var bmp = To32(src);
        var px = Read(bmp);
        int w = bmp.Width, h = bmp.Height, bg = px[0];
        bool Same(int p)
        {
            int da = Math.Abs(((p >> 24) & 0xFF) - ((bg >> 24) & 0xFF));
            if (((p >> 24) & 0xFF) == 0 && ((bg >> 24) & 0xFF) == 0) return true; // both transparent
            return da <= tolerance
                && Math.Abs(((p >> 16) & 0xFF) - ((bg >> 16) & 0xFF)) <= tolerance
                && Math.Abs(((p >> 8) & 0xFF) - ((bg >> 8) & 0xFF)) <= tolerance
                && Math.Abs((p & 0xFF) - (bg & 0xFF)) <= tolerance;
        }
        int top = 0, bottom = h - 1, left = 0, right = w - 1;
        bool RowSame(int y) { for (int x = 0; x < w; x++) if (!Same(px[y * w + x])) return false; return true; }
        bool ColSame(int x, int y0, int y1) { for (int y = y0; y <= y1; y++) if (!Same(px[y * w + x])) return false; return true; }
        while (top < h && RowSame(top)) top++;
        if (top == h) return null;
        while (bottom > top && RowSame(bottom)) bottom--;
        while (left < right && ColSame(left, top, bottom)) left++;
        while (right > left && ColSame(right, top, bottom)) right--;
        return Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
    }

    public static Bitmap Crop(Bitmap src, Rectangle r)
    {
        using var full = To32(src);
        return full.Clone(r, PixelFormat.Format32bppArgb);
    }

    /// <summary>Centers the image on a square canvas of <paramref name="background"/>.</summary>
    public static Bitmap PadSquare(Bitmap src, Color background)
    {
        int side = Math.Max(src.Width, src.Height);
        var dst = ImageOps.NewBitmap(side, side);
        if (src.HorizontalResolution > 0) dst.SetResolution(src.HorizontalResolution, src.VerticalResolution);
        using var g = Graphics.FromImage(dst);
        g.Clear(background);
        g.DrawImage(src, new Rectangle((side - src.Width) / 2, (side - src.Height) / 2, src.Width, src.Height));
        return dst;
    }

    /// <summary>
    /// Lays images out "row" (side by side, same height), "column" (stacked, same width) or "grid"
    /// (contact sheet of cells of <paramref name="cell"/> px). Scaling never exceeds 8000 px per side.
    /// </summary>
    public static Bitmap Combine(IReadOnlyList<Bitmap> images, string layout, Color background, int gap = 0, int cell = 320)
    {
        if (images.Count == 0) throw new ArgumentException("No images.");
        const int MaxSide = 8000;
        List<(Bitmap Img, Rectangle Dest)> placed = [];
        int width, height;
        switch (layout)
        {
            case "row":
            {
                int hgt = Math.Min(images.Max(i => i.Height), MaxSide);
                int x = 0;
                foreach (var img in images)
                {
                    int w = Math.Max(1, (int)Math.Round(img.Width * (double)hgt / img.Height));
                    placed.Add((img, new Rectangle(x, 0, w, hgt)));
                    x += w + gap;
                }
                (width, height) = (x - gap, hgt);
                break;
            }
            case "column":
            {
                int wid = Math.Min(images.Max(i => i.Width), MaxSide);
                int y = 0;
                foreach (var img in images)
                {
                    int h = Math.Max(1, (int)Math.Round(img.Height * (double)wid / img.Width));
                    placed.Add((img, new Rectangle(0, y, wid, h)));
                    y += h + gap;
                }
                (width, height) = (wid, y - gap);
                break;
            }
            default:
            {
                int cols = (int)Math.Ceiling(Math.Sqrt(images.Count));
                int rows = (int)Math.Ceiling(images.Count / (double)cols);
                for (int i = 0; i < images.Count; i++)
                {
                    var (w, h) = ImageOps.FitWithin(images[i].Width, images[i].Height, cell, cell);
                    if (w < cell && h < cell) (w, h) = Upscale(images[i].Width, images[i].Height, cell);
                    int cx = (i % cols) * (cell + gap), cy = (i / cols) * (cell + gap);
                    placed.Add((images[i], new Rectangle(cx + (cell - w) / 2, cy + (cell - h) / 2, w, h)));
                }
                (width, height) = (cols * cell + (cols - 1) * gap, rows * cell + (rows - 1) * gap);
                break;
            }
        }
        // Keep the canvas within limits by scaling everything down together.
        double k = Math.Min(1.0, MaxSide / (double)Math.Max(width, height));
        var dst = new Bitmap(Math.Max(1, (int)(width * k)), Math.Max(1, (int)(height * k)), PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(dst);
        g.Clear(background);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        foreach (var (img, r) in placed)
            g.DrawImage(img, new Rectangle((int)(r.X * k), (int)(r.Y * k), Math.Max(1, (int)(r.Width * k)), Math.Max(1, (int)(r.Height * k))));
        return dst;
    }

    static (int W, int H) Upscale(int w, int h, int box) =>
        w >= h ? (box, Math.Max(1, (int)Math.Round(h * (double)box / w))) : (Math.Max(1, (int)Math.Round(w * (double)box / h)), box);
}

/// <summary>Handlers for the extra image, video and audio actions.</summary>
internal static class MediaHandlers
{
    static bool KeepsAlpha(InputItem i) => ImageOps.KeepFormat(i) is "png" or "gif" or "tiff";

    static async Task Edit(JobContext c, CancellationToken ct, string suffix, Func<Bitmap, Bitmap?> f, string? skipWhy = null)
    {
        using var bmp = await ImageOps.LoadAsync(c, ct).ConfigureAwait(false);
        c.Progress.Report(0.4);
        using var result = f(bmp);
        if (result is null) { c.Skip(skipWhy ?? "Nothing to change"); return; }
        var o = c.NewSuffixed(suffix, ImageOps.KeepExt(c.Item));
        await ImageOps.SaveAsync(c, result, o.TempPath, ImageOps.KeepFormat(c.Item), ct, quality: 95).ConfigureAwait(false);
    }

    public static Task Grayscale(JobContext c, CancellationToken ct) => Edit(c, ct, "_bw", PixelOps.Grayscale);

    public static Task Invert(JobContext c, CancellationToken ct) => Edit(c, ct, "_inverted", PixelOps.Invert);

    public static Task TrimBorders(JobContext c, CancellationToken ct) => Edit(c, ct, "_trimmed", bmp =>
        PixelOps.ContentBounds(bmp) is { } r && r.Size != bmp.Size ? PixelOps.Crop(bmp, r) : null, "No border to trim");

    public static Task Square(JobContext c, CancellationToken ct) => Edit(c, ct, "_square", bmp =>
        bmp.Width == bmp.Height ? null : PixelOps.PadSquare(bmp, KeepsAlpha(c.Item) ? Color.Transparent : Color.White), "Already square");

    public static async Task Combine(JobContext c, CancellationToken ct)
    {
        var layout = c.Str("layout") is { Length: > 0 } s ? s : "grid";
        var images = new List<Bitmap>();
        try
        {
            for (int i = 0; i < c.Items.Count; i++)
            {
                c.ReportBatchProgress(i, c.Items[i].Name);
                images.Add(await ImageOps.LoadAsync(c, c.Items[i], ct).ConfigureAwait(false));
                c.Progress.Report(0.8 * (i + 1) / c.Items.Count);
                c.ReportBatchProgress(i + 1, c.Items[i].Name);
            }
            using var sheet = PixelOps.Combine(images, layout, Color.White, gap: layout == "grid" ? 8 : 0);
            var o = c.NewOutputIn(c.Item.Dir, Handlers.BatchStem(c) + (layout == "grid" ? " contact sheet" : " combined"), ".png");
            ImageOps.Save(sheet, o.TempPath, "png", 0);
            c.Message = $"{sheet.Width}×{sheet.Height}";
        }
        finally { foreach (var b in images) b.Dispose(); }
    }

    public static async Task ScaleVideo(JobContext c, CancellationToken ct)
    {
        int h = c.Int("height", 720);
        // Never upscales: a video already this size or smaller would only be re-encoded under a misleading name.
        if (await Ffmpeg.VideoHeightAsync(c.FfmpegExe, c.Item.Path, ct).ConfigureAwait(false) is int src && src <= h)
        {
            c.Skip(string.Format(System.Globalization.CultureInfo.InvariantCulture, "Already {0}p; it isn't enlarged", src));
            return;
        }
        var o = c.NewSuffixed($"_{h}p", ".mp4");
        await Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.ScaleHeight(c.Item.Path, o.TempPath, h), c.Progress, ct).ConfigureAwait(false);
    }

    public static Task RotateVideo(JobContext c, CancellationToken ct)
    {
        var how = c.Str("rotate") is { Length: > 0 } s ? s : "cw";
        var o = c.NewSuffixed("_rotated", ".mp4");
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.Rotate(c.Item.Path, o.TempPath, how), c.Progress, ct);
    }

    public static Task Mono(JobContext c, CancellationToken ct)
    {
        var o = c.NewSuffixed("_mono", Handlers.SameAudioExt(c.Item));
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.Mono(c.Item.Path, o.TempPath), c.Progress, ct);
    }

    public static Task Waveform(JobContext c, CancellationToken ct)
    {
        var o = c.NewSuffixed("_waveform", ".png");
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.Waveform(c.Item.Path, o.TempPath), c.Progress, ct);
    }
}
