using System.ComponentModel;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace CtxDrop.Core;

internal static partial class Handlers
{
    // ── Image ────────────────────────────────────────────────────────────────────

    public static async Task ConvertImage(JobContext c, CancellationToken ct, string fmt)
    {
        using var bmp = await ImageOps.LoadAsync(c, ct).ConfigureAwait(false);
        c.Progress.Report(0.5);
        var o = c.NewOutput(ImageOps.ExtFor(fmt), "_converted");
        int? quality = fmt == "webp" ? Math.Clamp(c.Int("quality", ImageOps.DefaultWebpQuality), 0, 100) : null;
        await ImageOps.SaveAsync(c, bmp, o.TempPath, fmt, ct, quality).ConfigureAwait(false);
    }

    public static async Task Resize(JobContext c, CancellationToken ct, Func<int, int, (int W, int H)> size)
    {
        using var bmp = await ImageOps.LoadAsync(c, ct).ConfigureAwait(false);
        var (w, h) = size(bmp.Width, bmp.Height);
        if (w == bmp.Width && h == bmp.Height) { c.Skip($"Already {w}×{h}, nothing to do"); return; }
        c.Progress.Report(0.4);
        using var resized = ImageOps.Resize(bmp, w, h);
        var o = c.NewSuffixed($"_{w}x{h}", ImageOps.KeepExt(c.Item));
        await ImageOps.SaveAsync(c, resized, o.TempPath, ImageOps.KeepFormat(c.Item), ct).ConfigureAwait(false);
    }

    public static Task ResizeCustom(JobContext c, CancellationToken ct)
    {
        int maxW = c.Int("maxw", 0), maxH = c.Int("maxh", 0);
        double pct = c.Num("percent", 100);
        return Resize(c, ct, (w, h) => maxW > 0 || maxH > 0 ? ImageOps.FitWithin(w, h, maxW, maxH) : ImageOps.ScalePercent(w, h, pct));
    }

    public static async Task CompressImage(JobContext c, CancellationToken ct)
    {
        using var bmp = await ImageOps.LoadAsync(c, ct).ConfigureAwait(false);
        var (w, h) = ImageOps.FitWithin(bmp.Width, bmp.Height, 2560, 2560);
        using var resized = (w, h) == (bmp.Width, bmp.Height) ? null : ImageOps.Resize(bmp, w, h);
        var o = c.NewSuffixed("_small", ".jpg");
        ImageOps.Save(resized ?? bmp, o.TempPath, "jpeg", 75, PhotoInfo.Read(c.Item.Path, c.Tools.Ffmpeg));
        if (new FileInfo(o.TempPath).Length >= c.Item.Size)
        {
            c.Drop(o);
            c.Skip("The file is already small. The result was not smaller");
        }
    }

    /// <summary>
    /// Writes a copy that fits under the size limit the user set. "Keep format" keeps JPEG
    /// as JPEG and PNG as PNG; anything else becomes JPEG. A file already under the limit
    /// in the output format is copied as-is — a re-encode would only cost quality. Otherwise
    /// <see cref="ImageFit"/> searches quality (JPEG/WebP) and scale (all formats) against
    /// real encodes to a scratch file; the winning encode is written to the output and its
    /// size is proven before the run may call itself done, so an over-limit file never
    /// passes as a success. When nothing fits, the job skips with the reason.
    /// </summary>
    public static async Task FitImage(JobContext c, CancellationToken ct)
    {
        long limit = (long)c.Int("maxkb", 500) * 1024;
        string fmt = c.Str("fitformat") switch
        {
            "jpeg" => "jpeg",
            "webp" => "webp",
            _ => c.Item.Format is "jpeg" or "png" ? c.Item.Format : "jpeg",
        };
        // WebP encodes through FFmpeg: fail with the plain reason before any work is done.
        if (fmt == "webp") _ = c.FfmpegExe;

        var item = c.Item;
        var o = c.NewSuffixed("_fitted", fmt == item.Format ? item.Ext : ImageOps.ExtFor(fmt));

        if (item.Size <= limit && fmt == item.Format)
        {
            // The drop recorded an earlier size. Hold the source open for reading and
            // verify the copied bytes, not the old size. Use File.Copy to keep named streams.
            using var source = File.Open(item.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (source.Length > limit)
            {
                c.Drop(o);
                c.Skip("The file is now over the limit. Drop it again to fit its current size.");
                return;
            }
            ct.ThrowIfCancellationRequested();
            File.Copy(item.Path, o.TempPath);
            long copied = new FileInfo(o.TempPath).Length;
            if (copied > limit)
            {
                c.Drop(o);
                c.Skip("The copied file is over the limit. Drop the current file to try again.");
                return;
            }
            c.Message = FitOutput.SizeMessage(copied, limit);
            return;
        }

        using var bmp = await ImageOps.LoadAsync(c, ct).ConfigureAwait(false);
        var scratch = ImageOps.TempFile(ImageOps.ExtFor(fmt));
        try
        {
            async Task<long> Encode(string path, int w, int h, int quality)
            {
                using var frame = (w, h) == (bmp.Width, bmp.Height) ? null : ImageOps.Resize(bmp, w, h);
                // The search encodes to the same scratch path again and again, and
                // ImageOps.Save creates its file new — it refuses a path that exists.
                // Clear the target first, or every encode after the first one fails.
                ImageOps.TryDelete(path);
                await ImageOps.SaveAsync(c, frame ?? bmp, path, fmt, ct, quality: quality).ConfigureAwait(false);
                return new FileInfo(path).Length;
            }

            var fit = await ImageFit.FitAsync(bmp.Width, bmp.Height, limit, fmt != "png",
                (w, h, q) => Encode(scratch, w, h, q), ct).ConfigureAwait(false);
            if (fit is null)
            {
                c.Drop(o);
                c.Skip("Even the smallest copy is over the limit.");
                return;
            }
            c.Progress.Report(0.7);
            long written = await Encode(o.TempPath, fit.Width, fit.Height, fit.Quality).ConfigureAwait(false);
            if (written > limit)
            {
                c.Drop(o);
                c.Skip("Even the smallest copy is over the limit.");
            }
            else c.Message = FitOutput.SizeMessage(written, limit);
        }
        finally { ImageOps.TryDelete(scratch); }
    }

    public static async Task StripMetadata(JobContext c, CancellationToken ct)
    {
        var item = c.Item;
        if (item.Format == "png")
        {
            var o = c.NewSuffixed("_clean", item.Ext);
            await File.WriteAllBytesAsync(o.TempPath, MetadataStripper.StripPng(await File.ReadAllBytesAsync(item.Path, ct)), ct);
            return;
        }
        if (item.Format == "jpeg" && ImageOps.ReadOrientation(item.Path) <= 1)
        {
            var o = c.NewSuffixed("_clean", item.Ext);
            await File.WriteAllBytesAsync(o.TempPath, MetadataStripper.StripJpeg(await File.ReadAllBytesAsync(item.Path, ct)), ct);
            return;
        }
        // Rotated JPEGs and other formats: re-encode with the rotation applied.
        using var bmp = ImageOps.LoadGdi(item.Path);
        var target = c.NewSuffixed("_clean", ImageOps.KeepExt(item));
        await ImageOps.SaveAsync(c, bmp, target.TempPath, ImageOps.KeepFormat(item), ct, quality: 95, keepInfo: false);
        if (item.Format == "jpeg") c.Message = "Re-encoded (quality 95) to keep the photo upright";
    }

    public static async Task Rotate(JobContext c, CancellationToken ct, RotateFlipType how, string suffix)
    {
        using var bmp = await ImageOps.LoadAsync(c, ct).ConfigureAwait(false);
        bmp.RotateFlip(how);
        var o = c.NewSuffixed(suffix, ImageOps.KeepExt(c.Item));
        await ImageOps.SaveAsync(c, bmp, o.TempPath, ImageOps.KeepFormat(c.Item), ct, quality: 95).ConfigureAwait(false);
    }

    /// <summary>
    /// Draws the watermark text at the bottom-right corner: white at partial transparency
    /// over a soft dark shadow, so it reads on light and dark photos alike. The font size
    /// comes from the image width, so the mark reads the same on a thumbnail and a poster.
    /// No text, no run: the job skips with the reason.
    /// </summary>
    public static async Task Watermark(JobContext c, CancellationToken ct)
    {
        var text = c.Str("text")?.Trim() ?? "";
        if (text.Length == 0) { c.Skip("Enter the watermark text."); return; }
        using var bmp = await ImageOps.LoadAsync(c, ct).ConfigureAwait(false);
        var size = Math.Max(14f, bmp.Width * 0.035f);
        using var font = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            var m = g.MeasureString(text, font);
            var pad = size * 0.7f;
            var x = bmp.Width - m.Width - pad;
            var y = bmp.Height - m.Height - pad;
            using var shadow = new SolidBrush(Color.FromArgb(120, 0, 0, 0));
            using var fill = new SolidBrush(Color.FromArgb(175, 255, 255, 255));
            var off = Math.Max(1f, size * 0.05f);
            g.DrawString(text, font, shadow, x + off, y + off);
            g.DrawString(text, font, fill, x, y);
        }
        c.Progress.Report(0.6);
        var o = c.NewSuffixed("_watermarked", ImageOps.KeepExt(c.Item));
        await ImageOps.SaveAsync(c, bmp, o.TempPath, ImageOps.KeepFormat(c.Item), ct, quality: 95).ConfigureAwait(false);
    }

    public static async Task Thumbnail(JobContext c, CancellationToken ct)
    {
        using var bmp = await ImageOps.LoadAsync(c, ct).ConfigureAwait(false);
        var (w, h) = ImageOps.FitWithin(bmp.Width, bmp.Height, 256, 256);
        using var thumb = ImageOps.Resize(bmp, w, h);
        bool alpha = c.Item.Format is "png" or "gif" or "ico" or "webp" or "tiff";
        var o = c.NewSuffixed("_thumb", alpha ? ".png" : ".jpg");
        ImageOps.Save(thumb, o.TempPath, alpha ? "png" : "jpeg", 85);
    }

    public static Task GifToMp4(JobContext c, CancellationToken ct)
    {
        var o = c.NewOutput(".mp4", "_video");
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.GifToMp4(c.Item.Path, o.TempPath), c.Progress, ct);
    }

    /// <summary>
    /// Every image becomes a page, in drop order; saved beside the first image. Pages are written as they
    /// are made (see <see cref="PdfPageWriter"/>), so a batch of large photos holds one image at a time.
    /// </summary>
    public static async Task ImagesToPdf(JobContext c, CancellationToken ct)
    {
        var o = c.Items.Count == 1 ? c.NewOutput(".pdf", "_images") : c.NewOutputIn(c.Item.Dir, c.Item.Stem + "_combined", ".pdf");
        await using (var fs = new FileStream(o.TempPath, FileMode.CreateNew, FileAccess.Write))
        {
            using var pdf = new PdfPageWriter(fs, c.Items.Count);
            for (int i = 0; i < c.Items.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                c.ReportBatchProgress(i, c.Items[i].Name);
                using var bmp = await ImageOps.LoadAsync(c, c.Items[i], ct).ConfigureAwait(false);
                using var flat = ImageOps.Flatten(bmp, Color.White);
                using var ms = new MemoryStream();
                using (var ep = new System.Drawing.Imaging.EncoderParameters(1))
                {
                    ep.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)Math.Clamp(c.Settings.JpegQuality, 1, 100));
                    flat.Save(ms, ImageOps.Codec("image/jpeg"), ep);
                }
                pdf.AddPage(new PdfWriter.Page(ms.ToArray(), flat.Width, flat.Height, bmp.HorizontalResolution, bmp.VerticalResolution));
                c.Progress.Report(0.9 * (i + 1) / c.Items.Count);
                c.ReportBatchProgress(i + 1, c.Items[i].Name);
            }
            pdf.Finish();
        }
        if (c.Items.Count > 1) c.Message = $"{Fmt.Plural(c.Items.Count, "page")} → {Fmt.Bytes(new FileInfo(o.TempPath).Length)}";
    }
}
