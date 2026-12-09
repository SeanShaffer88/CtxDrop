using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace CtxDrop.Core;

/// <summary>The work behind each action. Each writes only to the temp paths it reserved.</summary>
internal static class Handlers
{
    // ── Video ────────────────────────────────────────────────────────────────────

    public static Task Gif(JobContext c, CancellationToken ct, int fps, int width, double? start, double? length)
    {
        var o = c.NewOutput(".gif", "_anim");
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.Gif(c.Item.Path, o.TempPath, fps, width, start, length), c.Progress, ct, length);
    }

    public static Task H264(JobContext c, CancellationToken ct, int crf, int maxDim, string? suffix)
    {
        var o = suffix is null ? c.NewOutput(".mp4", "_h264") : c.NewSuffixed(suffix, ".mp4");
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.H264(c.Item.Path, o.TempPath, crf, maxDim), c.Progress, ct);
    }

    public static Task WebM(JobContext c, CancellationToken ct)
    {
        var o = c.NewOutput(".webm", "_vp9");
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.WebM(c.Item.Path, o.TempPath), c.Progress, ct);
    }

    public static Task Remux(JobContext c, CancellationToken ct)
    {
        var o = c.NewOutput(".mkv", "_remux");
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.Remux(c.Item.Path, o.TempPath), c.Progress, ct);
    }

    public static Task Mute(JobContext c, CancellationToken ct)
    {
        var o = c.NewSuffixed("_muted", c.Item.Ext);
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.Mute(c.Item.Path, o.TempPath), c.Progress, ct);
    }

    public static Task ExtractAudio(JobContext c, CancellationToken ct, string ext)
    {
        var o = c.NewOutput(ext, "_audio");
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.ExtractAudio(c.Item.Path, o.TempPath), c.Progress, ct);
    }

    public static Task TrimVideo(JobContext c, CancellationToken ct)
    {
        var (start, length) = Range(c);
        if (c.Bool("precise"))
        {
            var o = c.NewSuffixed("_trim", ".mp4");
            return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.H264(c.Item.Path, o.TempPath, 20, 0, start, length), c.Progress, ct, length);
        }
        var copy = c.NewSuffixed("_trim", c.Item.Ext);
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.TrimCopy(c.Item.Path, copy.TempPath, start, length), c.Progress, ct, length);
    }

    public static Task Still(JobContext c, CancellationToken ct)
    {
        var at = c.Time("at") ?? 0;
        var o = c.NewSuffixed("_frame", ".png");
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.Still(c.Item.Path, o.TempPath, at), c.Progress, ct);
    }

    public static async Task Frames(JobContext c, CancellationToken ct)
    {
        var o = c.NewFolder("_frames");
        if (c.Str("framesmode") == "every")
        {
            var jpg = c.Str("framesformat") == "jpg";
            var index = await ProbeFirstRealVideoAsync(c, ct).ConfigureAwait(false);
            await Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.FramesEvery(c.Item.Path, o.TempPath, jpg, index), c.Progress, ct).ConfigureAwait(false);
            return;
        }
        var fps = c.Num("fps", 1);
        await Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.Frames(c.Item.Path, o.TempPath, fps), c.Progress, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The index of the file's first real video track, for the every-frame run.
    /// ffprobe ships with FFmpeg; when it cannot be found or cannot read the file,
    /// the first video stream stands (the common shape). A file whose only video
    /// stream is cover art has no track to take frames from.
    /// </summary>
    static async Task<int> ProbeFirstRealVideoAsync(JobContext c, CancellationToken ct)
    {
        var ffprobe = ToolResolver.ResolveSibling(Capability.Ffmpeg, c.Settings, "ffprobe.exe");
        if (ffprobe is null) return 0;
        var lines = new List<string>();
        var result = await ProcessRunner.RunAsync(ffprobe,
            ["-v", "quiet", "-print_format", "json", "-show_streams", c.Item.Path],
            line => { lock (lines) lines.Add(line); }, null, null, ct).ConfigureAwait(false);
        if (result.ExitCode != 0) return 0;
        var index = FrameProbe.FirstRealVideoIndex(string.Join("\n", lines));
        if (index < 0)
            throw new ToolException($"'{c.Item.Name}' has no video track to take frames from.");
        return index;
    }

    static (double Start, double? Length) Range(JobContext c)
    {
        var start = c.Time("start") ?? 0;
        var end = c.Time("end");
        if (end is { } e && e <= start) throw new ToolException("End time must be after the start time.");
        return (start, end - start);
    }

    // ── Audio ────────────────────────────────────────────────────────────────────

    internal static string SameAudioExt(InputItem i) => FfArgs.AudioExts.Contains(i.Ext) ? i.Ext : ".m4a";

    public static Task ConvertAudio(JobContext c, CancellationToken ct, string ext)
    {
        var o = c.NewOutput(ext, "_converted");
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.AudioConvert(c.Item.Path, o.TempPath), c.Progress, ct);
    }

    public static Task Normalize(JobContext c, CancellationToken ct)
    {
        var o = c.NewSuffixed("_normalized", SameAudioExt(c.Item));
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.Normalize(c.Item.Path, o.TempPath), c.Progress, ct);
    }

    public static Task TrimAudio(JobContext c, CancellationToken ct)
    {
        var (start, length) = Range(c);
        var o = c.NewSuffixed("_trim", SameAudioExt(c.Item));
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.AudioConvert(c.Item.Path, o.TempPath, start, length), c.Progress, ct, length);
    }

    // ── Image ────────────────────────────────────────────────────────────────────

    public static async Task ConvertImage(JobContext c, CancellationToken ct, string fmt)
    {
        using var bmp = await ImageOps.LoadAsync(c, ct).ConfigureAwait(false);
        c.Progress.Report(0.5);
        var o = c.NewOutput(ImageOps.ExtFor(fmt), "_converted");
        await ImageOps.SaveAsync(c, bmp, o.TempPath, fmt, ct).ConfigureAwait(false);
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
            c.Skip("Already well compressed; the result wasn't smaller");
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
            File.Copy(item.Path, o.TempPath);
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

    // ── Documents ────────────────────────────────────────────────────────────────

    public static Task OfficeConvert(JobContext c, CancellationToken ct, OfficeTarget target)
    {
        var o = c.NewOutput(target.Ext, "_converted");
        return Office.ConvertAsync(c.OfficeExe, c.Item.Path, target, o.TempPath, c.Progress, ct);
    }

    // ── Text and data ────────────────────────────────────────────────────────────

    static readonly UTF8Encoding Utf8NoBom = new(false);

    static async Task<string> ReadText(JobContext c, CancellationToken ct) =>
        TextOps.Decode(await TextOps.ReadFileAsync(c.Item.Path, ct).ConfigureAwait(false)).Text;

    static Task WriteText(OutputTarget o, string text, CancellationToken ct) => File.WriteAllTextAsync(o.TempPath, text, Utf8NoBom, ct);

    public static async Task SrtToVtt(JobContext c, CancellationToken ct)
    {
        var vtt = Subtitles.SrtToVtt(await ReadText(c, ct).ConfigureAwait(false));
        await WriteText(c.NewOutput(".vtt", "_converted"), vtt, ct).ConfigureAwait(false);
    }

    public static async Task VttToSrt(JobContext c, CancellationToken ct)
    {
        var srt = Subtitles.VttToSrt(await ReadText(c, ct).ConfigureAwait(false));
        await WriteText(c.NewOutput(".srt", "_converted"), srt, ct).ConfigureAwait(false);
    }

    public static async Task Json(JobContext c, CancellationToken ct, bool minify)
    {
        var text = await ReadText(c, ct).ConfigureAwait(false);
        var result = minify ? DataOps.Minify(text) : DataOps.Pretty(text);
        await WriteText(c.NewSuffixed(minify ? ".min" : "_pretty", c.Item.Ext), result, ct).ConfigureAwait(false);
    }

    public static async Task CsvToJson(JobContext c, CancellationToken ct)
    {
        var json = DataOps.CsvToJson(await ReadText(c, ct).ConfigureAwait(false));
        await WriteText(c.NewOutput(".json", "_converted"), json, ct).ConfigureAwait(false);
    }

    public static async Task JsonToCsv(JobContext c, CancellationToken ct)
    {
        var csv = DataOps.JsonToCsv(await ReadText(c, ct).ConfigureAwait(false));
        await WriteText(c.NewOutput(".csv", "_converted"), csv, ct).ConfigureAwait(false);
    }

    public static async Task ToUtf8(JobContext c, CancellationToken ct)
    {
        if (TextStream.IsLarge(c.Item.Path))
        {
            var (_, enc) = TextStream.DetectEncoding(c.Item.Path);
            if (enc == "UTF-8") { c.Skip("Already UTF-8"); return; }
            await TextStream.TranscodeToUtf8Async(c.Item.Path, c.NewSuffixed("_utf8", c.Item.Ext).TempPath, ct).ConfigureAwait(false);
            c.Message = $"Was {enc}";
            return;
        }
        var (text, enc2) = TextOps.Decode(await TextOps.ReadFileAsync(c.Item.Path, ct).ConfigureAwait(false));
        if (enc2 == "UTF-8") { c.Skip("Already UTF-8"); return; }
        await WriteText(c.NewSuffixed("_utf8", c.Item.Ext), text, ct).ConfigureAwait(false);
        c.Message = $"Was {enc2}";
    }

    public static async Task LineEndings(JobContext c, CancellationToken ct, string newline, string suffix)
    {
        var want = newline == "\n" ? "LF" : "CRLF";
        if (TextStream.IsLarge(c.Item.Path))
        {
            var now = await TextStream.DescribeAsync(c.Item.Path, ct).ConfigureAwait(false);
            if (now == want || now == "none") { c.Skip($"Already {want}"); return; }
            await TextStream.ConvertLineEndingsAsync(c.Item.Path, c.NewSuffixed(suffix, c.Item.Ext).TempPath, newline, ct).ConfigureAwait(false);
            return;
        }
        var bytes = await TextOps.ReadFileAsync(c.Item.Path, ct).ConfigureAwait(false);
        var (text, enc) = TextOps.Decode(bytes);
        if (TextOps.Describe(text) is var now2 && (now2 == want || now2 == "none")) { c.Skip($"Already {want}"); return; }
        // Keep the original encoding when it's Unicode; legacy code pages become UTF-8.
        Encoding outEnc = enc switch
        {
            "UTF-8 with BOM" => new UTF8Encoding(true),
            "UTF-16 LE" => new UnicodeEncoding(false, true),
            "UTF-16 BE" => new UnicodeEncoding(true, true),
            _ => Utf8NoBom,
        };
        var o = c.NewSuffixed(suffix, c.Item.Ext);
        await File.WriteAllTextAsync(o.TempPath, TextOps.LineEndings(text, newline), outEnc, ct).ConfigureAwait(false);
    }

    // ── Files ────────────────────────────────────────────────────────────────────

    public static async Task Hash(JobContext c, CancellationToken ct)
    {
        long total = Math.Max(1, c.Items.Sum(i => i.Size)), done = 0;
        var buffer = new byte[1 << 20];
        var sb = new StringBuilder();
        string last = "";
        double reported = 0;
        for (int index = 0; index < c.Items.Count; index++)
        {
            var item = c.Items[index];
            c.ReportBatchProgress(index, item.Name);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using var fs = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                1 << 16, FileOptions.SequentialScan | FileOptions.Asynchronous);
            int n;
            while ((n = await fs.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                sha.AppendData(buffer, 0, n);
                done += n;
                var p = (double)done / total;
                if (p - reported >= 0.01) { reported = p; c.Progress.Report(Math.Min(p, 0.99)); }
            }
            last = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            sb.AppendLine(c.Items.Count == 1 ? last : $"{last}  {item.RelativePath}");
            c.ReportBatchProgress(index + 1, item.Name);
        }
        c.ClipboardText = sb.ToString().TrimEnd();
        c.Message = c.Items.Count == 1 ? $"SHA-256 {last}" : $"{c.Items.Count} hashes";
    }

    static readonly HashSet<string> Precompressed = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".7z", ".rar", ".gz", ".xz", ".bz2", ".mp4", ".mkv", ".mov", ".webm", ".avi", ".mp3", ".m4a",
        ".ogg", ".opus", ".flac", ".jpg", ".jpeg", ".png", ".gif", ".webp", ".heic", ".avif", ".docx", ".xlsx", ".pptx",
    };

    /// <summary>Name for one output covering a batch: the file's stem, the dropped folder's name, or the parent folder's.</summary>
    public static string BatchStem(JobContext c)
    {
        var first = c.Item;
        if (c.Items.Count == 1) return first.Stem;
        var tops = c.Items.Select(i => i.RelativePath.Split(Path.DirectorySeparatorChar)[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        bool oneFolder = tops.Count == 1 && c.Items.All(i => i.RelativePath.Contains(Path.DirectorySeparatorChar));
        return oneFolder ? tops[0] : (Path.GetFileName(first.BaseDir.TrimEnd(Path.DirectorySeparatorChar)) is { Length: > 0 } d ? d : "Archive");
    }

    public static async Task Zip(JobContext c, CancellationToken ct)
    {
        var first = c.Item;
        var o = c.NewOutputIn(first.BaseDir, BatchStem(c), ".zip");
        long total = Math.Max(1, c.Items.Sum(i => i.Size)), done = 0;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var skipped = new List<string>();
        int added = 0;
        await using (var fs = new FileStream(o.TempPath, FileMode.CreateNew, FileAccess.Write))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            for (int index = 0; index < c.Items.Count; index++)
            {
                var item = c.Items[index];
                c.ReportBatchProgress(index, item.Name);
                ct.ThrowIfCancellationRequested();
                await using var src = OpenForArchive(item, skipped);
                if (src is null) { done += item.Size; c.ReportBatchProgress(index + 1, item.Name); continue; }
                var name = item.RelativePath.Replace('\\', '/');
                for (int n = 2; !names.Add(name); n++)
                    name = $"{Path.GetFileNameWithoutExtension(item.RelativePath)} ({n}){item.Ext}";
                var level = Precompressed.Contains(item.Ext) ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
                var entry = zip.CreateEntry(name, level);
                entry.LastWriteTime = ZipTime(File.GetLastWriteTime(item.Path));
                await using (var dst = entry.Open())
                    await CopyAsync(src, dst, n => { done += n; c.Progress.Report(Math.Min(0.99, (double)done / total)); }, ct).ConfigureAwait(false);
                added++;
                c.ReportBatchProgress(index + 1, item.Name);
            }
        }
        c.Message = ArchiveMessage(added, new FileInfo(o.TempPath).Length, skipped);
    }

    /// <summary>
    /// Opens a file to archive, sharing it with programs that have it open (a log being written still reads).
    /// A file that can't be opened (locked, access denied, gone) is listed in <paramref name="skipped"/> and the
    /// archive goes on without it.
    /// </summary>
    internal static FileStream? OpenForArchive(InputItem item, List<string> skipped)
    {
        try
        {
            return new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Info($"Archive: skipped {item.Path}: {ex.Message}");
            skipped.Add(item.RelativePath);
            return null;
        }
    }

    /// <summary>"12 files → 3.4 MB", plus which files were left out. Fails when none could be read.</summary>
    internal static string ArchiveMessage(int added, long size, IReadOnlyList<string> skipped)
    {
        string Names() => string.Join(", ", skipped.Take(3)) + (skipped.Count > 3 ? $" and {skipped.Count - 3} more" : "");
        if (added == 0)
            throw new ToolException($"None of the files could be read (in use by another program or access denied): {Names()}");
        var msg = $"{Fmt.Plural(added, "file")} → {Fmt.Bytes(size)}";
        return skipped.Count == 0 ? msg : $"{msg} · {skipped.Count} left out (in use or access denied): {Names()}";
    }

    /// <summary>Copies in 1 MB steps so a large file reports progress and stops promptly on cancel.</summary>
    internal static async Task CopyAsync(Stream src, Stream dst, Action<int> copied, CancellationToken ct)
    {
        var buffer = new byte[1 << 20];
        int n;
        while ((n = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await dst.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
            copied(n);
        }
    }

    /// <summary>
    /// Joins two or more videos into one MP4, in the order they were dropped. A plain
    /// concat fails on mixed files, so each clip is probed with ffprobe, re-encoded to
    /// one shared shape (the first file sets the canvas; silent clips get a silent
    /// track), and the parts are then joined with a stream copy. The parts live in a
    /// temp folder and are always cleaned up.
    /// </summary>
    public static async Task JoinVideos(JobContext c, CancellationToken ct)
    {
        var ffprobe = ToolResolver.ResolveSibling(Capability.Ffmpeg, c.Settings, "ffprobe.exe")
            ?? throw new ToolException("'Join video files' needs ffprobe, which ships with FFmpeg. Run 'CtxDrop.exe deps' for the guided install.");
        var probes = new List<ProbeInfo>();
        foreach (var item in c.Items)
            probes.Add(await ProbeAsync(ffprobe, item, ct).ConfigureAwait(false));
        var target = VideoJoin.TargetFrom(probes[0]);
        var dir = Path.Combine(Path.GetTempPath(), "CtxDrop", "join-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var parts = new List<string>();
            var span = 1.0 / (c.Items.Count + 1);
            for (var i = 0; i < c.Items.Count; i++)
            {
                var part = Path.Combine(dir, $"part{i}.mp4");
                var offset = i * span;
                var mapped = new Progress<double>(v => c.Progress.Report(offset + v * span));
                await Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.NormalizeForJoin(c.Items[i].Path, part, target, probes[i].HasAudio),
                    mapped, ct, probes[i].Duration > 0 ? probes[i].Duration : null).ConfigureAwait(false);
                parts.Add(part);
            }
            var listFile = Path.Combine(dir, "list.txt");
            await File.WriteAllTextAsync(listFile,
                string.Concat(parts.Select(p => $"file '{p.Replace("'", "'\\''")}'\n")), ct).ConfigureAwait(false);
            var o = c.NewOutput(".mp4", "_joined");
            await Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.ConcatCopies(listFile, o.TempPath), c.Progress, ct).ConfigureAwait(false);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* temp cleanup is best-effort */ }
        }
    }

    static async Task<ProbeInfo> ProbeAsync(string ffprobe, InputItem item, CancellationToken ct)
    {
        var lines = new List<string>();
        var result = await ProcessRunner.RunAsync(ffprobe,
            ["-v", "quiet", "-print_format", "json", "-show_streams", "-show_format", item.Path],
            null, line => { lock (lines) lines.Add(line); }, null, ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new ToolException($"Couldn't read '{item.Name}' as a video file.");
        return VideoJoin.ParseProbe(string.Join("\n", lines), item.Name);
    }

    /// <summary>
    /// Joins two or more audio files into one MP3, in the order they were dropped.
    /// The concat filter decodes every input, so mixed formats are fine.
    /// </summary>
    public static Task JoinAudio(JobContext c, CancellationToken ct)
    {
        var o = c.NewOutput(".mp3", "_joined");
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.JoinAudio([.. c.Items.Select(i => i.Path)], o.TempPath), c.Progress, ct);
    }

    /// <summary>
    /// Extracts a page range from a PDF with Ghostscript (locate-only, like every
    /// optional tool). Page numbers are 1-based; last = 0 keeps every page from the
    /// first page to the end of the document.
    /// </summary>
    public static async Task PdfPages(JobContext c, CancellationToken ct)
    {
        var exe = ToolResolver.Resolve(Capability.Ghostscript, c.Settings)
            ?? throw new ToolException("'Extract pages' needs Ghostscript, which wasn't found on this machine. Run 'CtxDrop.exe deps' for details.");
        var first = Math.Max(1, c.Int("first", 1));
        var last = Math.Max(0, c.Int("last", 0));
        if (last > 0 && last < first)
            throw new ToolException($"The last page ({last}) is before the first page ({first}).");
        var o = c.NewSuffixed("_pages", ".pdf");
        var argv = new List<string>
        {
            "-sDEVICE=pdfwrite", "-dCompatibilityLevel=1.5", "-dNOPAUSE", "-dQUIET", "-dBATCH",
            $"-dFirstPage={first}",
        };
        if (last > 0) argv.Add($"-dLastPage={last}");
        argv.Add($"-sOutputFile={o.TempPath}");
        argv.Add(c.Item.Path);
        var result = await ProcessRunner.RunAsync(exe, argv, null, null, null, ct).ConfigureAwait(false);
        if (result.ExitCode != 0 || !File.Exists(o.TempPath) || new FileInfo(o.TempPath).Length == 0)
        {
            var tail = result.StderrTail.Count > 0 ? string.Join(" ", result.StderrTail.TakeLast(3)) : "no details";
            throw new ToolException($"Ghostscript couldn't extract those pages (exit {result.ExitCode}): {tail}");
        }
    }

    /// <summary>
    /// Joins two or more PDFs into one, in the order they were dropped, with Poppler's
    /// pdfunite (a sibling of pdftotext). Poppler is locate-only, like every optional tool.
    /// </summary>
    public static async Task MergePdfs(JobContext c, CancellationToken ct)
    {
        var exe = ToolResolver.ResolveSibling(Capability.Poppler, c.Settings, "pdfunite.exe")
            ?? throw new ToolException("'Merge PDFs' needs Poppler (pdfunite), which wasn't found on this machine. Run 'CtxDrop.exe deps' for details.");
        var o = c.NewOutput(".pdf", "_merged");
        var argv = new List<string>();
        foreach (var item in c.Items) argv.Add(item.Path);
        argv.Add(o.TempPath);
        var result = await ProcessRunner.RunAsync(exe, argv, null, null, null, ct).ConfigureAwait(false);
        if (result.ExitCode != 0 || !File.Exists(o.TempPath) || new FileInfo(o.TempPath).Length == 0)
        {
            var tail = result.StderrTail.Count > 0 ? string.Join(" ", result.StderrTail.TakeLast(3)) : "no details";
            throw new ToolException($"Poppler couldn't merge these PDFs (exit {result.ExitCode}): {tail}");
        }
    }

    // ── Ebooks ───────────────────────────────────────────────────────────────

    /// <summary>The plain reason a Calibre action gives when Calibre isn't on the machine.</summary>
    static string CalibreMissing(string title)
    {
        var dep = ToolCatalog.For(Capability.Calibre);
        return $"'{title}' needs {dep?.DisplayName ?? "Calibre"}, which wasn't found on this machine. " +
               (dep?.WingetId is { } w ? $"Install it with: winget install {w} — or run 'CtxDrop.exe deps' for all tools." : "Run 'CtxDrop.exe deps' for details.");
    }

    /// <summary>ebook-convert is input-then-output; the output file's extension picks the format.</summary>
    internal static List<string> EbookConvertArgs(string input, string output) => [input, output];

    /// <summary>ebook-meta edits one file in place and takes only the values that were given.</summary>
    internal static List<string> EbookMetaArgs(string file, string title, string author)
    {
        var argv = new List<string> { file };
        if (title.Length > 0) { argv.Add("--title"); argv.Add(title); }
        if (author.Length > 0) { argv.Add("--authors"); argv.Add(author); }
        return argv;
    }

    /// <summary>
    /// Converts one ebook with Calibre's ebook-convert. The target format is a parameter,
    /// so this is a handler, not a descriptor row: a row reserves its output with one fixed
    /// extension before parameters are read, and the chosen format decides the extension.
    /// </summary>
    public static async Task ConvertEbook(JobContext c, CancellationToken ct)
    {
        var exe = ToolResolver.Resolve(Capability.Calibre, c.Settings)
            ?? throw new ToolException(CalibreMissing("Convert ebook"));
        var format = c.Str("bookformat");
        if (format is not ("epub" or "mobi" or "azw3" or "pdf" or "txt")) format = "epub";
        var o = c.NewOutput("." + format, "_converted");
        var result = await ProcessRunner.RunAsync(exe, EbookConvertArgs(c.Item.Path, o.TempPath), null, null, null, ct).ConfigureAwait(false);
        if (result.ExitCode != 0 || !File.Exists(o.TempPath) || new FileInfo(o.TempPath).Length == 0)
        {
            var tail = result.StderrTail.Count > 0 ? string.Join(" ", result.StderrTail.TakeLast(3)) : "no details";
            throw new ToolException($"Calibre couldn't convert this book (exit {result.ExitCode}): {tail}");
        }
    }

    /// <summary>
    /// Writes the book's cover image beside the book. An EPUB is a zip, so the cover comes
    /// out with managed code alone (see <see cref="EpubCover"/>); no tool is needed. A book
    /// that names no cover skips with the reason.
    /// </summary>
    public static async Task ExtractEbookCover(JobContext c, CancellationToken ct)
    {
        try
        {
            using var zip = ZipFile.OpenRead(c.Item.Path);
            var cover = EpubCover.FindCover(zip);
            if (cover is null) { c.Skip("This book has no cover image."); return; }
            var entry = zip.Entries.First(e => string.Equals(e.FullName, cover.EntryPath, StringComparison.OrdinalIgnoreCase));
            var o = c.NewSuffixed("_cover", cover.Extension);
            long done = 0, total = Math.Max(1, entry.Length);
            await using var src = entry.Open();
            await using var dst = new FileStream(o.TempPath, FileMode.CreateNew, FileAccess.Write);
            await CopyAsync(src, dst, n => { done += n; c.Progress.Report(Math.Min(0.99, (double)done / total)); }, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException)
        {
            throw new ToolException($"Couldn't read '{c.Item.Name}' as an EPUB book.");
        }
    }

    /// <summary>
    /// Sets the title and/or author with Calibre's ebook-meta. ebook-meta edits its file in
    /// place, so it runs on a copy the planner reserved — the input is never written, like
    /// every built-in handler. Neither value given: the run skips with the reason.
    /// </summary>
    public static async Task SetEbookMeta(JobContext c, CancellationToken ct)
    {
        var title = c.Str("title").Trim();
        var author = c.Str("author").Trim();
        if (title.Length == 0 && author.Length == 0) { c.Skip("Enter a title or an author."); return; }
        var exe = ToolResolver.ResolveSibling(Capability.Calibre, c.Settings, "ebook-meta.exe")
            ?? throw new ToolException(CalibreMissing("Set title and author"));
        var o = c.NewSuffixed("_meta", c.Item.Ext);
        File.Copy(c.Item.Path, o.TempPath);
        var result = await ProcessRunner.RunAsync(exe, EbookMetaArgs(o.TempPath, title, author), null, null, null, ct).ConfigureAwait(false);
        if (result.ExitCode != 0 || !File.Exists(o.TempPath) || new FileInfo(o.TempPath).Length == 0)
        {
            var tail = result.StderrTail.Count > 0 ? string.Join(" ", result.StderrTail.TakeLast(3)) : "no details";
            throw new ToolException($"Calibre couldn't set the title and author (exit {result.ExitCode}): {tail}");
        }
    }

    /// <summary>Zip dates run from 1980 to 2107.</summary>
    static DateTimeOffset ZipTime(DateTime t) =>
        t.Year < 1980 ? new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero) : t.Year > 2107 ? new DateTimeOffset(2107, 12, 31, 0, 0, 0, TimeSpan.Zero) : t;

    public static Task ExtractZip(JobContext c, CancellationToken ct)
    {
        var o = c.NewFolder("");
        var dest = Path.GetFullPath(o.TempPath) + Path.DirectorySeparatorChar;
        using var zip = ZipFile.OpenRead(c.Item.Path);

        // Sizes come from the zip's directory; .NET also stops an entry that inflates past its stated size.
        long needed = zip.Entries.Sum(e => e.Length);
        if (needed > OutputPlanner.ExtractBudget(dest)) throw OutputPlanner.NoRoomToExtract(dest);

        int i = 0;
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var full = Path.GetFullPath(Path.Combine(dest, entry.FullName));
            if (!full.StartsWith(dest, StringComparison.OrdinalIgnoreCase))
                throw new ToolException($"Blocked unsafe path in archive: {entry.FullName}");
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                Directory.CreateDirectory(full);
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                entry.ExtractToFile(full, overwrite: false);
            }
            c.Progress.Report(Math.Min(0.99, (double)++i / Math.Max(1, zip.Entries.Count)));
        }
        return Task.CompletedTask;
    }

    // ── Custom commands ──────────────────────────────────────────────────────────

    public static async Task Custom(JobContext c, CancellationToken ct, CustomActionDef def)
    {
        var exe = ExeResolver.Resolve(def.Exe) ?? throw new ToolException($"Program not found: {def.Exe}");
        OutputTarget? o = def.OutputExt == ""
            ? null
            : c.NewSuffixed(def.OutputSuffix, string.IsNullOrWhiteSpace(def.OutputExt) ? c.Item.Ext : "." + def.OutputExt.Trim().TrimStart('.'));

        var vars = new Dictionary<string, string>
        {
            ["input"] = c.Item.Path, ["output"] = o?.TempPath ?? "", ["inputDir"] = c.Item.Dir,
            ["name"] = c.Item.Name, ["stem"] = c.Item.Stem, ["ext"] = c.Item.Ext,
        };
        var args = def.Args.Select(a => Template.Expand(a, vars)).ToList();
        var r = await ProcessRunner.RunAsync(exe, args, null, null, null, ct, Path.GetDirectoryName(exe)).ConfigureAwait(false);
        if (r.ExitCode != 0)
            throw new ToolException($"{Path.GetFileName(exe)} exited with code {r.ExitCode}: {string.Join(" · ", r.StderrTail.TakeLast(2))}");
        if (o != null && !File.Exists(o.TempPath))
            throw new ToolException($"{Path.GetFileName(exe)} didn't write the {{output}} file.");
    }
}
