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

    /// <summary>Where each image lands in a combined picture: the canvas size and one rectangle per image.</summary>
    public sealed record CombinePlan(int Width, int Height, IReadOnlyList<Rectangle> Dests);

    /// <summary>
    /// The geometry of <see cref="Combine"/> from sizes alone — no pixels decoded — so a batch handler can
    /// plan first and then load each image already shrunk to the rectangle it will fill.
    /// </summary>
    public static CombinePlan PlanCombine(IReadOnlyList<(int W, int H)> sizes, string layout, int gap = 0, int cell = 320)
    {
        if (sizes.Count == 0) throw new ArgumentException("No images.");
        const int MaxSide = 8000;
        List<Rectangle> placed = [];
        int width, height;
        switch (layout)
        {
            case "row":
            {
                int hgt = Math.Min(sizes.Max(s => s.H), MaxSide);
                int x = 0;
                foreach (var s in sizes)
                {
                    int w = Math.Max(1, (int)Math.Round(s.W * (double)hgt / s.H));
                    placed.Add(new Rectangle(x, 0, w, hgt));
                    x += w + gap;
                }
                (width, height) = (x - gap, hgt);
                break;
            }
            case "column":
            {
                int wid = Math.Min(sizes.Max(s => s.W), MaxSide);
                int y = 0;
                foreach (var s in sizes)
                {
                    int h = Math.Max(1, (int)Math.Round(s.H * (double)wid / s.W));
                    placed.Add(new Rectangle(0, y, wid, h));
                    y += h + gap;
                }
                (width, height) = (wid, y - gap);
                break;
            }
            default:
            {
                int cols = (int)Math.Ceiling(Math.Sqrt(sizes.Count));
                int rows = (int)Math.Ceiling(sizes.Count / (double)cols);
                for (int i = 0; i < sizes.Count; i++)
                {
                    var (w, h) = ImageOps.FitWithin(sizes[i].W, sizes[i].H, cell, cell);
                    if (w < cell && h < cell) (w, h) = Upscale(sizes[i].W, sizes[i].H, cell);
                    int cx = (i % cols) * (cell + gap), cy = (i / cols) * (cell + gap);
                    placed.Add(new Rectangle(cx + (cell - w) / 2, cy + (cell - h) / 2, w, h));
                }
                (width, height) = (cols * cell + (cols - 1) * gap, rows * cell + (rows - 1) * gap);
                break;
            }
        }
        // Keep the canvas within limits by scaling everything down together.
        double k = Math.Min(1.0, MaxSide / (double)Math.Max(width, height));
        var dests = placed.Select(r => new Rectangle(
            (int)(r.X * k), (int)(r.Y * k), Math.Max(1, (int)(r.Width * k)), Math.Max(1, (int)(r.Height * k)))).ToList();
        return new CombinePlan(Math.Max(1, (int)(width * k)), Math.Max(1, (int)(height * k)), dests);
    }

    /// <summary>
    /// Lays images out "row" (side by side, same height), "column" (stacked, same width) or "grid"
    /// (contact sheet of cells of <paramref name="cell"/> px). Scaling never exceeds 8000 px per side.
    /// </summary>
    public static Bitmap Combine(IReadOnlyList<Bitmap> images, string layout, Color background, int gap = 0, int cell = 320)
    {
        var plan = PlanCombine([.. images.Select(i => (i.Width, i.Height))], layout, gap, cell);
        var dst = new Bitmap(plan.Width, plan.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(dst);
        g.Clear(background);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        for (int i = 0; i < images.Count; i++) g.DrawImage(images[i], plan.Dests[i]);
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
        int gap = layout == "grid" ? 8 : 0;
        // Plan from the headers first, then load each image already shrunk to the rectangle it fills:
        // a contact sheet of phone photos holds one reduced image at a time, not every full-size photo.
        var sizes = new List<(int W, int H)>();
        foreach (var item in c.Items)
            sizes.Add(await ImageOps.ProbeSizeAsync(c, item, ct).ConfigureAwait(false)
                ?? throw new ToolException($"CtxDrop cannot read {item.Name}'s size."));
        var plan = PixelOps.PlanCombine(sizes, layout, gap);
        using var sheet = ImageOps.NewBitmap(plan.Width, plan.Height);
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.White);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            for (int i = 0; i < c.Items.Count; i++)
            {
                var dest = plan.Dests[i];
                using var img = await ImageOps.LoadReducedAsync(c, c.Items[i], ct, dest.Width, dest.Height).ConfigureAwait(false);
                g.DrawImage(img, dest);
                c.Progress.Report(0.8 * (i + 1) / c.Items.Count);
                c.ReportBatchProgress(i + 1, c.Items[i].Name);
            }
        }
        var o = c.NewOutputIn(c.Item.Dir, Handlers.BatchStem(c) + (layout == "grid" ? " contact sheet" : " combined"), ".png");
        ImageOps.Save(sheet, o.TempPath, "png", 0);
        c.Message = $"{sheet.Width}×{sheet.Height}";
    }

    public static async Task ScaleVideo(JobContext c, CancellationToken ct)
    {
        int h = c.Int("height", 720);
        // Never upscales: a video already this size or smaller would only be re-encoded under a misleading name.
        if (await Ffmpeg.VideoHeightAsync(c.FfmpegExe, c.Item.Path, ct).ConfigureAwait(false) is int src && src <= h)
        {
            c.Skip(string.Format(System.Globalization.CultureInfo.InvariantCulture, "The video is already {0}p. CtxDrop does not make it larger", src));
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

    public static Task SpeedVideo(JobContext c, CancellationToken ct)
    {
        var tempo = c.Num("tempo", 1.5);
        var o = c.NewSuffixed("_speed", ".mp4");
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.Speed(c.Item.Path, o.TempPath, tempo), c.Progress, ct);
    }

    public static Task NormalizeVideo(JobContext c, CancellationToken ct)
    {
        var o = c.NewSuffixed("_normalized", ".mp4");
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.NormalizeVideo(c.Item.Path, o.TempPath), c.Progress, ct);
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
