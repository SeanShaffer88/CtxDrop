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

    public static Task Frames(JobContext c, CancellationToken ct)
    {
        var fps = c.Num("fps", 1);
        var o = c.NewFolder("_frames");
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.Frames(c.Item.Path, o.TempPath, fps), c.Progress, ct);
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
        ImageOps.Save(resized ?? bmp, o.TempPath, "jpeg", 75);
        if (new FileInfo(o.TempPath).Length >= c.Item.Size)
        {
            c.Drop(o);
            c.Skip("Already well compressed; the result wasn't smaller");
        }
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
        await ImageOps.SaveAsync(c, bmp, target.TempPath, ImageOps.KeepFormat(item), ct, quality: 95);
        if (item.Format == "jpeg") c.Message = "Re-encoded (quality 95) to keep the photo upright";
    }

    public static async Task Rotate(JobContext c, CancellationToken ct, RotateFlipType how, string suffix)
    {
        using var bmp = await ImageOps.LoadAsync(c, ct).ConfigureAwait(false);
        bmp.RotateFlip(how);
        var o = c.NewSuffixed(suffix, ImageOps.KeepExt(c.Item));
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

    /// <summary>Every image becomes a page, in drop order; saved beside the first image.</summary>
    public static async Task ImagesToPdf(JobContext c, CancellationToken ct)
    {
        var pages = new List<PdfWriter.Page>();
        for (int i = 0; i < c.Items.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            using var bmp = await ImageOps.LoadAsync(c, c.Items[i], ct).ConfigureAwait(false);
            using var flat = ImageOps.Flatten(bmp, Color.White);
            using var ms = new MemoryStream();
            using (var ep = new System.Drawing.Imaging.EncoderParameters(1))
            {
                ep.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)Math.Clamp(c.Settings.JpegQuality, 1, 100));
                flat.Save(ms, ImageOps.Codec("image/jpeg"), ep);
            }
            pages.Add(new PdfWriter.Page(ms.ToArray(), flat.Width, flat.Height, bmp.HorizontalResolution, bmp.VerticalResolution));
            c.Progress.Report(0.9 * (i + 1) / c.Items.Count);
        }
        var o = c.Items.Count == 1 ? c.NewOutput(".pdf", "_images") : c.NewOutputIn(c.Item.Dir, c.Item.Stem + "_combined", ".pdf");
        await using (var fs = new FileStream(o.TempPath, FileMode.CreateNew, FileAccess.Write))
            PdfWriter.Write(fs, pages);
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
        TextOps.Decode(await File.ReadAllBytesAsync(c.Item.Path, ct).ConfigureAwait(false)).Text;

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
        var (text, enc) = TextOps.Decode(await File.ReadAllBytesAsync(c.Item.Path, ct).ConfigureAwait(false));
        if (enc == "UTF-8") { c.Skip("Already UTF-8"); return; }
        await WriteText(c.NewSuffixed("_utf8", c.Item.Ext), text, ct).ConfigureAwait(false);
        c.Message = $"Was {enc}";
    }

    public static async Task LineEndings(JobContext c, CancellationToken ct, string newline, string suffix)
    {
        var bytes = await File.ReadAllBytesAsync(c.Item.Path, ct).ConfigureAwait(false);
        var (text, enc) = TextOps.Decode(bytes);
        var want = newline == "\n" ? "LF" : "CRLF";
        if (TextOps.Describe(text) is var now && (now == want || now == "none")) { c.Skip($"Already {want}"); return; }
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
        foreach (var item in c.Items)
        {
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
        await using (var fs = new FileStream(o.TempPath, FileMode.CreateNew, FileAccess.Write))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            foreach (var item in c.Items)
            {
                ct.ThrowIfCancellationRequested();
                var name = item.RelativePath.Replace('\\', '/');
                for (int n = 2; !names.Add(name); n++)
                    name = $"{Path.GetFileNameWithoutExtension(item.RelativePath)} ({n}){item.Ext}";
                var level = Precompressed.Contains(item.Ext) ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
                zip.CreateEntryFromFile(item.Path, name, level);
                done += item.Size;
                c.Progress.Report(Math.Min(0.99, (double)done / total));
            }
        }
        c.Message = $"{Fmt.Plural(c.Items.Count, "file")} → {Fmt.Bytes(new FileInfo(o.TempPath).Length)}";
    }

    public static Task ExtractZip(JobContext c, CancellationToken ct)
    {
        var o = c.NewFolder("");
        var dest = Path.GetFullPath(o.TempPath) + Path.DirectorySeparatorChar;
        using var zip = ZipFile.OpenRead(c.Item.Path);

        long needed = zip.Entries.Sum(e => e.Length);
        var root = Path.GetPathRoot(dest);
        if (!string.IsNullOrEmpty(root) && !root.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var free = new DriveInfo(root).AvailableFreeSpace;
            if (needed > free) throw new ToolException($"Needs {Fmt.Bytes(needed)} but only {Fmt.Bytes(free)} is free.");
        }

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
