using System.ComponentModel;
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

    // ── Subtitles ────────────────────────────────────────────────────────────

    public static Task ConvertSubtitles(JobContext c, CancellationToken ct)
    {
        var target = "." + c.Str("subformat");
        if (string.Equals(target, c.Item.Ext, StringComparison.OrdinalIgnoreCase))
        {
            c.Skip($"Already a {target} file; nothing to convert.");
            return Task.CompletedTask;
        }
        var o = c.NewOutput(target, "_converted");
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.SubConvert(c.Item.Path, o.TempPath), c.Progress, ct);
    }

    /// <summary>
    /// Moves every cue by the offset, in pure text: SRT and WebVTT parse exactly, so
    /// no FFmpeg run is needed. ASS timing lines carry style fields this does not
    /// rewrite, so an ASS file fails with the limit named instead of a bent copy.
    /// </summary>
    public static async Task ShiftSubtitles(JobContext c, CancellationToken ct)
    {
        if (c.Item.Ext == ".ass")
            throw new ToolException("Timing shift doesn't support ASS files. Convert the file to SRT first, then shift it.");
        var offset = c.Num("offset", 1);
        if (Math.Abs(offset) < 0.0005) { c.Skip("The offset is zero; nothing moves."); return; }
        var text = await ReadText(c, ct).ConfigureAwait(false);
        var r = c.Item.Ext == ".vtt" ? Subtitles.ShiftVtt(text, offset) : Subtitles.ShiftSrt(text, offset);
        if (r.Kept == 0) { c.Skip("Every cue ends before the new start; nothing is left."); return; }
        var o = c.NewSuffixed("_shifted", c.Item.Ext);
        await WriteText(o, r.Text, ct).ConfigureAwait(false);
        if (r.Dropped > 0)
            c.Message = r.Dropped == 1
                ? "1 cue fell before zero and was dropped."
                : $"{r.Dropped} cues fell before zero and were dropped.";
    }

    public static async Task ExtractSubtitles(JobContext c, CancellationToken ct)
    {
        var streams = await ProbeSubtitleStreamsAsync(c, ct).ConfigureAwait(false);
        if (streams.Count == 0) { c.Skip($"'{c.Item.Name}' has no subtitle tracks."); return; }
        var (files, skipped) = SubtitleProbe.Plan(streams, c.Item.Stem);
        if (files.Count == 0)
        {
            c.Skip($"The subtitle tracks in '{c.Item.Name}' ({string.Join(", ", skipped.Distinct())}) have no file form.");
            return;
        }
        var folder = c.NewFolder("_subs");
        var targets = files.Select(f => (f.Stream.SubIndex, Path.Combine(folder.TempPath, f.FileName))).ToList();
        await Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.ExtractSubs(c.Item.Path, targets), c.Progress, ct).ConfigureAwait(false);
        if (skipped.Count > 0)
            c.Message = $"{Fmt.Plural(skipped.Count, "track")} skipped (no file form): {string.Join(", ", skipped.Distinct())}";
    }

    /// <summary>The file's subtitle streams, probed with the ffprobe that ships with FFmpeg.</summary>
    static async Task<IReadOnlyList<SubStream>> ProbeSubtitleStreamsAsync(JobContext c, CancellationToken ct)
    {
        var ffprobe = ToolResolver.ResolveSibling(Capability.Ffmpeg, c.Settings, "ffprobe.exe");
        if (ffprobe is null)
            throw new ToolException("ffprobe isn't available, so the subtitle tracks can't be read.");
        var lines = new List<string>();
        var result = await ProcessRunner.RunAsync(ffprobe,
            ["-v", "quiet", "-print_format", "json", "-show_streams", c.Item.Path],
            line => { lock (lines) lines.Add(line); }, null, null, ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new ToolException($"Couldn't read '{c.Item.Name}' as a video file.");
        return SubtitleProbe.ParseStreams(string.Join("\n", lines), c.Item.Name);
    }

    public static async Task EmbedSubtitles(JobContext c, CancellationToken ct)
    {
        var video = c.Items.First(i => i.Kind == FileKind.Video);
        var subs = c.Items.First(i => i.Ext is ".srt" or ".vtt" or ".ass");
        var o = c.NewOutputIn(video.Dir, video.Stem + "_subbed", ".mp4");
        await Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.EmbedSubs(video.Path, subs.Path, o.TempPath), c.Progress, ct).ConfigureAwait(false);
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

    /// <summary>
    /// Splits one audiobook into one file per embedded chapter, in a new folder.
    /// The chapters come from ffprobe; a file with none skips with the reason.
    /// Formats that carry over unchanged (the house audio set, plus M4B) are
    /// stream-copied; anything else re-encodes its chapter ranges with the house
    /// audio settings, the same fallback the other audio tools use.
    /// </summary>
    public static async Task SplitChapters(JobContext c, CancellationToken ct)
    {
        var ffprobe = ToolResolver.ResolveSibling(Capability.Ffmpeg, c.Settings, "ffprobe.exe")
            ?? throw new ToolException("'Split into chapters' needs ffprobe, which ships with FFmpeg. Run 'CtxDrop.exe deps' for the guided install.");
        var chapters = AudiobookChapters.ParseChapters(await ProbeBookAsync(ffprobe, c.Item, ct).ConfigureAwait(false), c.Item.Name);
        if (chapters.Count == 0) { c.Skip($"'{c.Item.Name}' has no chapters to split by."); return; }
        var copy = FfArgs.AudioExts.Contains(c.Item.Ext) || c.Item.Ext == ".m4b";
        var ext = copy ? c.Item.Ext : SameAudioExt(c.Item);
        var o = c.NewFolder("_chapters");
        var span = 1.0 / chapters.Count;
        for (var i = 0; i < chapters.Count; i++)
        {
            var ch = chapters[i];
            var dest = Path.Combine(o.TempPath, AudiobookChapters.FileName(ch, ext));
            double? length = ch.End > ch.Start ? ch.End - ch.Start : null;
            var offset = i * span;
            var mapped = new Progress<double>(v => c.Progress.Report(offset + v * span));
            var args = copy
                ? FfArgs.ChapterSlice(c.Item.Path, dest, ch.Start, length)
                : FfArgs.AudioConvert(c.Item.Path, dest, ch.Start, length);
            await Ffmpeg.RunAsync(c.FfmpegExe, args, mapped, ct, length).ConfigureAwait(false);
        }
        c.Message = Fmt.Plural(chapters.Count, "chapter");
    }

    public static Task SetTags(JobContext c, CancellationToken ct)
    {
        string P(string key) => c.Str(key)?.Trim() ?? "";
        var tags = new AudioTags(P("title"), P("artist"), P("album"), P("year"), P("track"), P("genre"));
        var clear = c.Bool("clear");
        if (!tags.AnySet && !clear) { c.Skip("Set at least one tag."); return Task.CompletedTask; }
        var o = c.NewSuffixed("_tagged", c.Item.Ext);
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.TagAudio(c.Item.Path, o.TempPath, tags, clear), c.Progress, ct);
    }

    public static async Task FadeAudio(JobContext c, CancellationToken ct)
    {
        var fadeIn = c.Num("fadein", 2);
        var fadeOut = c.Num("fadeout", 2);
        if (fadeIn <= 0 && fadeOut <= 0) { c.Skip("Set a fade length first."); return; }
        var duration = await ProbeDurationAsync(c, ct).ConfigureAwait(false);
        var span = FadePlan.Plan(duration, fadeIn, fadeOut);
        if (span is null)
            throw new ToolException($"Couldn't read '{c.Item.Name}' to place the fade.");
        var o = c.NewSuffixed("_faded", SameAudioExt(c.Item));
        await Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.Fade(c.Item.Path, o.TempPath, span), c.Progress, ct, duration).ConfigureAwait(false);
    }

    public static Task RemoveSilence(JobContext c, CancellationToken ct)
    {
        var o = c.NewSuffixed("_nosilence", SameAudioExt(c.Item));
        return Ffmpeg.RunAsync(c.FfmpegExe,
            FfArgs.RemoveSilence(c.Item.Path, o.TempPath, c.Str("silencemode") == "all", c.Num("threshold", -50)),
            c.Progress, ct);
    }

    public static Task DenoiseAudio(JobContext c, CancellationToken ct)
    {
        var o = c.NewSuffixed("_denoised", SameAudioExt(c.Item));
        return Ffmpeg.RunAsync(c.FfmpegExe,
            FfArgs.Denoise(c.Item.Path, o.TempPath, c.Num("strength", 12)), c.Progress, ct);
    }

    /// <summary>The clip length from the ffprobe beside FFmpeg; 0 when the probe is
    /// missing or cannot read the file. ffprobe writes its JSON to stdout.</summary>
    /// <summary>The formats whose audio stream can be copied into a part unchanged.
    /// Anything else is re-encoded through the convert route.</summary>
    static readonly string[] CueCopyExts = [".mp3", ".ogg", ".flac", ".m4a", ".m4b"];

    /// <summary>
    /// Splits one audio file into its tracks, read from the cue sheet that sits
    /// beside it (same folder, same base name). House formats are cut without
    /// re-encoding; the parts land in a folder beside the input.
    /// </summary>
    public static async Task SplitByCue(JobContext c, CancellationToken ct)
    {
        var cuePath = Path.Combine(c.Item.Dir, c.Item.Stem + ".cue");
        if (!File.Exists(cuePath))
        {
            c.Skip($"'{c.Item.Stem}.cue' is not beside '{c.Item.Name}', so there is no sheet to split by.");
            return;
        }
        var sheet = CueSheet.Parse(await File.ReadAllTextAsync(cuePath, ct).ConfigureAwait(false));
        var duration = await ProbeDurationAsync(c, ct).ConfigureAwait(false);
        var parts = CueSheet.BuildParts(sheet.Tracks, duration);
        if (parts.Count == 0)
            throw new ToolException("The cue sheet's tracks leave no part to cut.");

        var copy = CueCopyExts.Contains(c.Item.Ext);
        var ext = copy ? c.Item.Ext : SameAudioExt(c.Item);
        var o = c.NewFolder("_tracks");
        for (var i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            var dest = Path.Combine(o.TempPath, p.FileName(ext));
            var args = copy
                ? FfArgs.CueSlice(c.Item.Path, dest, p.Start, p.Length)
                : FfArgs.AudioConvert(c.Item.Path, dest, p.Start, p.Length);
            var offset = (double)i / parts.Count;
            var mapped = new Progress<double>(v => c.Progress.Report(offset + v / parts.Count));
            await Ffmpeg.RunAsync(c.FfmpegExe, args, mapped, ct, p.Length).ConfigureAwait(false);
        }
        c.Progress.Report(1);
        c.Message = $"Split into {Fmt.Plural(parts.Count, "track")}";
    }

    /// <summary>
    /// The file's length in seconds, for the last cue part's end. ffprobe ships
    /// with FFmpeg; when it cannot be found or cannot read the file, 0 stands
    /// and the last part simply runs to the end of the file.
    /// </summary>
    static async Task<double> ProbeDurationAsync(JobContext c, CancellationToken ct)
    {
        var ffprobe = ToolResolver.ResolveSibling(Capability.Ffmpeg, c.Settings, "ffprobe.exe");
        if (ffprobe is null) return 0;
        var lines = new List<string>();
        var result = await ProcessRunner.RunAsync(ffprobe,
            ["-v", "quiet", "-print_format", "json", "-show_format", c.Item.Path],
            line => { lock (lines) lines.Add(line); }, null, null, ct).ConfigureAwait(false);
        if (result.ExitCode != 0) return 0;
        return AudioProbe.ParseDuration(string.Join("\n", lines));
    }

    /// <summary>
    /// Splits one audio file into parts in a folder, in order. By length, each part
    /// runs the set number of minutes; at silence, a decode pass finds the quiet
    /// stretches and the cuts land mid-silence (see <see cref="AudioSplit"/>). MP3,
    /// OGG, FLAC, M4A and M4B parts stream-copy with no re-encode; other formats
    /// re-encode each part. The message names the part count.
    /// </summary>
    public static async Task SplitAudio(JobContext c, CancellationToken ct)
    {
        List<(double Start, double Length)> spans;
        if (c.Str("splitmode") == "silence")
        {
            var lines = new List<string>();
            var result = await ProcessRunner.RunAsync(c.FfmpegExe,
                ["-hide_banner", "-nostdin", .. FfArgs.SilenceDetect(c.Item.Path, c.Num("splitdb", -50))],
                null, line => { lock (lines) lines.Add(line); }, null, ct).ConfigureAwait(false);
            if (result.ExitCode != 0) throw new ToolException(Ffmpeg.Summarize(result.StderrTail));
            var duration = 0.0;
            foreach (var line in lines)
                if (Ffmpeg.TryParseDuration(line, out var d)) { duration = d; break; }
            if (duration <= 0)
                throw new ToolException($"Couldn't read the length of '{c.Item.Name}'.");
            var silences = AudioSplit.ParseSilences(lines);
            if (silences.Count == 0) { c.Skip("No silence found to split at."); return; }
            spans = AudioSplit.SilencePlan(duration, silences);
        }
        else
        {
            var duration = await Ffmpeg.ProbeDurationAsync(c.FfmpegExe, c.Item.Path, ct).ConfigureAwait(false)
                ?? throw new ToolException($"Couldn't read the length of '{c.Item.Name}'.");
            spans = AudioSplit.LengthPlan(duration, c.Num("splitminutes", 10) * 60);
        }

        var copy = AudioSplit.StreamCopies(c.Item.Ext);
        var outExt = copy ? c.Item.Ext : SameAudioExt(c.Item);
        var o = c.NewFolder("_parts");
        for (var i = 0; i < spans.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (start, length) = spans[i];
            var part = Path.Combine(o.TempPath, $"{i + 1:00}{outExt}");
            var offset = (double)i / spans.Count;
            var mapped = new Progress<double>(v => c.Progress.Report(offset + v / spans.Count));
            var args = copy
                ? FfArgs.AudioSliceCopy(c.Item.Path, part, start, length)
                : FfArgs.AudioConvert(c.Item.Path, part, start, length);
            await Ffmpeg.RunAsync(c.FfmpegExe, args, mapped, ct, length).ConfigureAwait(false);
        }
        c.Message = Fmt.Plural(spans.Count, "part");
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

    /// <summary>One .m3u8 that lists the dropped media files in drop order.</summary>
    public static async Task BuildPlaylist(JobContext c, CancellationToken ct)
    {
        var text = Playlist.Build(c.Items.Select(i => i.Path).ToList());
        var o = c.NewOutputIn(c.Item.BaseDir, BatchStem(c) + "_playlist", ".m3u8");
        await WriteText(o, text, ct).ConfigureAwait(false);
        c.Message = Fmt.Plural(c.Items.Count, "file");
        c.ReportBatchProgress(c.Items.Count);
    }

    /// <summary>Copies every file a playlist names into one folder; missing names and web links are reported, never fetched.</summary>
    public static async Task CopyPlaylist(JobContext c, CancellationToken ct)
    {
        var plan = Playlist.Plan(c.Item.Dir, Playlist.ParseEntries(await ReadText(c, ct).ConfigureAwait(false)));
        if (plan.Found.Count == 0) { c.Skip("No files from this playlist are on this machine."); return; }
        var o = c.NewFolder("_playlist-files");
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < plan.Found.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var src = plan.Found[i];
            File.Copy(src, Path.Combine(o.TempPath, FreeName(used, Path.GetFileName(src))), overwrite: false);
            c.Progress.Report(Math.Min(0.99, (double)(i + 1) / plan.Found.Count));
        }
        var parts = new List<string> { $"Copied {Fmt.Plural(plan.Found.Count, "file")}" };
        if (plan.Missing.Count > 0)
            parts.Add("not found: " + string.Join(", ", plan.Missing.Take(5)) + (plan.Missing.Count > 5 ? $", and {plan.Missing.Count - 5} more" : ""));
        if (plan.UrlCount > 0)
            parts.Add($"{Fmt.Plural(plan.UrlCount, "web link")} skipped");
        c.Message = string.Join("; ", parts);
    }

    /// <summary>A name not yet used in the copy folder; repeats gain _2, _3, … like planner outputs.</summary>
    static string FreeName(HashSet<string> used, string name)
    {
        if (used.Add(name)) return name;
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        for (int n = 2; ; n++)
        {
            var candidate = $"{stem}_{n}{ext}";
            if (used.Add(candidate)) return candidate;
        }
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

    /// <summary>
    /// Checks the files a .sha256/.sha512/.md5 file names against their recorded hashes.
    /// Produces no outputs: a clean run ends Done with the per-file report (also copied);
    /// any bad or missing file fails the run with the same report as the reason.
    /// </summary>
    public static async Task VerifyChecksum(JobContext c, CancellationToken ct)
    {
        var algo = ChecksumFile.AlgorithmForExtension(c.Item.Ext)
            ?? throw new ToolException($"'{c.Item.Name}' isn't a checksum file CtxDrop can read.");
        var entries = ChecksumFile.Parse(
            await File.ReadAllTextAsync(c.Item.Path, ct).ConfigureAwait(false), algo);
        if (entries.Count == 0)
            throw new ToolException($"No {algo.ToUpperInvariant()} checksums found in '{c.Item.Name}'.");
        var lines = new List<ChecksumLine>();
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var target = ChecksumFile.TargetPath(entry, c.Item.Path);
            string? actual = File.Exists(target)
                ? await FileTools.HashFileAsync(target, algo, null, ct).ConfigureAwait(false)
                : null;
            lines.Add(ChecksumFile.Judge(ChecksumFile.DisplayName(entry, c.Item.Path), entry.Hash, actual));
            c.Progress.Report((double)(i + 1) / entries.Count);
        }
        var report = ChecksumFile.Report(lines);
        if (!ChecksumFile.AllOk(lines)) throw new ToolException(report);
        c.Message = report;
        c.ClipboardText = report;
    }

    /// Renames the file itself: find and replace in the stem, the extension untouched.
    /// The new name goes through the planner (a taken name gets the _2 treatment), the
    /// file moves to the reserved temp name, and the normal verify → commit step lands
    /// it on the new name. The action may touch its input, so the runner has already
    /// copied the original into the run's backup batch: undo puts the old name back.
    /// </summary>
    public static Task Rename(JobContext c, CancellationToken ct)
    {
        var r = FileRename.Transform(c.Item.Stem, c.Str("find"), c.Str("replace"));
        if (!r.Ok) { c.Skip(r.SkipReason!); return Task.CompletedTask; }
        var o = c.NewOutputIn(c.Item.Dir, r.NewStem!, c.Item.Ext);
        File.Move(c.Item.Path, o.TempPath);
        c.Message = $"{c.Item.Name} → {Path.GetFileName(o.FinalPath)}";
        return Task.CompletedTask;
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
    /// Builds one .cbz from the dropped images, in drop order. The entries are named
    /// page-001, page-002… so every reader shows the pages in the order the user
    /// dropped. Page formats are already compressed, so they are stored as they are.
    /// </summary>
    public static async Task BuildComic(JobContext c, CancellationToken ct)
    {
        var first = c.Item;
        var o = c.NewOutputIn(first.BaseDir, BatchStem(c), ".cbz");
        long total = Math.Max(1, c.Items.Sum(i => i.Size)), done = 0;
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
                var level = Precompressed.Contains(item.Ext) ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
                var entry = zip.CreateEntry($"page-{added + 1:D3}{item.Ext}", level);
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
        // ffprobe writes its JSON to stdout. The collector must sit on onStdout:
        // on onStderr it stays empty and ParseProbe gets no data. Named arguments
        // pin the wiring so a positional slip shows in review.
        var result = await ProcessRunner.RunAsync(ffprobe,
            ["-v", "quiet", "-print_format", "json", "-show_streams", "-show_format", item.Path],
            onStdout: line => { lock (lines) lines.Add(line); }, onStderr: null, stallTimeout: null, ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new ToolException($"Couldn't read '{item.Name}' as a video file.");
        return VideoJoin.ParseProbe(string.Join("\n", lines), item.Name);
    }

    /// <summary>
    /// Shrinks one video to a set file size: probe the clip, plan the bitrate with
    /// <see cref="VideoFit"/>, then run a two-pass libx264 encode at that bitrate
    /// (pass 1 gathers statistics, pass 2 writes the MP4; each pass reports its
    /// half of the progress). A clip whose plan falls under the picture floor
    /// skips before any work. The encoded file is measured before the run may
    /// call itself done: the output verifier proves a file decodes, but the size
    /// is this handler's own check, so an over-limit result is dropped and the
    /// run skips — it never passes as a success.
    /// </summary>
    public static async Task FitVideo(JobContext c, CancellationToken ct)
    {
        long limit = (long)(c.Num("maxmb", 25) * 1024 * 1024);
        var ffprobe = ToolResolver.ResolveSibling(Capability.Ffmpeg, c.Settings, "ffprobe.exe")
            ?? throw new ToolException("'Shrink to a set size' needs ffprobe, which ships with FFmpeg. Run 'CtxDrop.exe deps' for the guided install.");
        var probe = await ProbeAsync(ffprobe, c.Item, ct).ConfigureAwait(false);
        if (probe.Duration <= 0)
            throw new ToolException($"Couldn't tell how long '{c.Item.Name}' runs, so it can't be shrunk to a set size.");
        var plan = VideoFit.Plan(probe.Duration, probe.HasAudio, limit);
        if (plan is null)
        {
            c.Skip("Even the smallest copy is over the limit.");
            return;
        }
        var o = c.NewSuffixed("_fitted", ".mp4");
        var dir = Path.Combine(Path.GetTempPath(), "CtxDrop", "fit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var logPrefix = Path.Combine(dir, "pass");
            var first = new Progress<double>(v => c.Progress.Report(v * 0.5));
            await Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.FitPass1(c.Item.Path, logPrefix, plan.VideoBitrate),
                first, ct, probe.Duration).ConfigureAwait(false);
            var second = new Progress<double>(v => c.Progress.Report(0.5 + v * 0.5));
            await Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.FitPass2(c.Item.Path, o.TempPath, logPrefix, plan.VideoBitrate, plan.AudioBitrate),
                second, ct, probe.Duration).ConfigureAwait(false);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* temp cleanup is best-effort */ }
        }
        if (new FileInfo(o.TempPath).Length > limit)
        {
            c.Drop(o);
            c.Skip("Even the smallest copy is over the limit.");
        }
    }

    /// <summary>
    /// ffprobe JSON for one audio file, with its chapters and its length: the raw
    /// text the audiobook plan parses (AudiobookChapters). The collector rides the
    /// stdout callback, the stream ffprobe writes its JSON to — the same shape as
    /// ProbeFirstRealVideoAsync.
    /// </summary>
    static async Task<string> ProbeBookAsync(string ffprobe, InputItem item, CancellationToken ct)
    {
        var lines = new List<string>();
        var result = await ProcessRunner.RunAsync(ffprobe,
            ["-v", "quiet", "-print_format", "json", "-show_chapters", "-show_format", item.Path],
            line => { lock (lines) lines.Add(line); }, null, null, ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new ToolException($"Couldn't read '{item.Name}' as an audio file.");
        return string.Join("\n", lines);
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
    /// Merges two or more audio files into one M4B audiobook, in the order they were
    /// dropped, with one chapter per file titled from the file's name. Every part is
    /// probed for its length first — a part with no readable length fails the run
    /// before any encoding starts, because its chapter could not be placed. The
    /// chapter block is built as FFMETADATA in a temp folder that is always cleaned up.
    /// </summary>
    public static async Task MergeAudiobook(JobContext c, CancellationToken ct)
    {
        var ffprobe = ToolResolver.ResolveSibling(Capability.Ffmpeg, c.Settings, "ffprobe.exe")
            ?? throw new ToolException("'Merge into audiobook' needs ffprobe, which ships with FFmpeg. Run 'CtxDrop.exe deps' for the guided install.");
        var parts = new List<(string Title, double Duration)>();
        foreach (var item in c.Items)
        {
            var duration = AudiobookChapters.ParseDuration(await ProbeBookAsync(ffprobe, item, ct).ConfigureAwait(false));
            if (duration <= 0)
                throw new ToolException($"'{item.Name}' has no readable length, so its chapter can't be placed.");
            parts.Add((item.Stem, duration));
        }
        var dir = Path.Combine(Path.GetTempPath(), "CtxDrop", "merge-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var metaFile = Path.Combine(dir, "chapters.txt");
            await File.WriteAllTextAsync(metaFile, AudiobookChapters.BuildMetadata(parts), ct).ConfigureAwait(false);
            var o = c.NewOutput(".m4b", "_merged");
            await Ffmpeg.RunAsync(c.FfmpegExe,
                FfArgs.MergeAudiobook([.. c.Items.Select(i => i.Path)], metaFile, o.TempPath),
                c.Progress, ct, parts.Sum(p => p.Duration)).ConfigureAwait(false);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* temp cleanup is best-effort */ }
        }
    }

    /// Sends this job's one file to the default printer, once per copy, through the
    /// shell print verb. Print runs per file: a bulk drop is one job per file in drop
    /// order, so a file that cannot print fails its own job with the plain reason and
    /// the rest still print. The run makes no output file — nothing to verify, commit
    /// or undo — so the message is the record, like the clipboard actions.
    /// </summary>
    public static Task Print(JobContext c, CancellationToken ct)
    {
        var plan = PrintPlan.Build([c.Item], c.Int("copies", 1));
        for (int n = 0; n < plan.Count; n++)
        {
            ct.ThrowIfCancellationRequested();
            try { PlatformServices.Current.PrintFile(plan[n].Item.Path); }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1155) // no program is associated with the file type
            {
                throw new ToolException($"No program is set to print '{c.Item.Name}'.");
            }
            catch (Exception ex)
            {
                throw new ToolException($"'{c.Item.Name}' couldn't be printed: {ex.Message}");
            }
            c.Progress.Report((double)(n + 1) / plan.Count);
        }
        c.Message = plan.Count == 1 ? "Sent to the default printer" : $"Sent to the default printer · {plan.Count} copies";
        return Task.CompletedTask;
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

    /// <summary>
    /// Reads the text in a PDF into one text file: Poppler's pdftoppm renders each
    /// page to an image and Tesseract reads each image, in page order. Two tools in
    /// sequence, so no descriptor row can drive it. The declared capability is Poppler
    /// (pre-flight resolves it); Tesseract is resolved here, and a missing one fails
    /// with the plain tool reason before any page is rendered. The rendered pages
    /// are scratch and are removed on every exit path.
    /// </summary>
    public static async Task OcrPdf(JobContext c, CancellationToken ct)
    {
        var pdftoppm = ToolResolver.ResolveSibling(Capability.Poppler, c.Settings, "pdftoppm.exe")
            ?? throw new ToolException("'OCR PDF' needs Poppler (pdftoppm), which wasn't found on this machine. Run 'CtxDrop.exe deps' for details.");
        var tesseract = ToolResolver.Resolve(Capability.Tesseract, c.Settings)
            ?? throw new ToolException("'OCR PDF' needs Tesseract, which wasn't found on this machine. Run 'CtxDrop.exe deps' for details.");
        var lang = c.Str("lang");
        if (lang.Length == 0) lang = "eng";

        var dir = Path.Combine(AppPaths.TempDir, "ocr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var render = await ProcessRunner.RunAsync(pdftoppm, PdfOcr.RenderArgs(c.Item.Path, Path.Combine(dir, "page")), null, null, null, ct).ConfigureAwait(false);
            var pages = PdfOcr.PageOrder(Directory.EnumerateFiles(dir, "page-*.png"));
            if (render.ExitCode != 0 || pages.Count == 0)
            {
                var tail = render.StderrTail.Count > 0 ? string.Join(" ", render.StderrTail.TakeLast(3)) : "no details";
                throw new ToolException($"Poppler couldn't render this PDF (exit {render.ExitCode}): {tail}");
            }
            var texts = new List<string>();
            for (int i = 0; i < pages.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var stem = Path.Combine(dir, $"text{i}");
                var ocr = await ProcessRunner.RunAsync(tesseract, PdfOcr.OcrArgs(pages[i], stem, lang), null, null, null, ct).ConfigureAwait(false);
                var txt = stem + ".txt";
                if (ocr.ExitCode != 0 || !File.Exists(txt))
                {
                    var tail = ocr.StderrTail.Count > 0 ? string.Join(" ", ocr.StderrTail.TakeLast(3)) : "no details";
                    throw new ToolException($"Tesseract couldn't read page {i + 1} (exit {ocr.ExitCode}): {tail}");
                }
                texts.Add(await File.ReadAllTextAsync(txt, ct).ConfigureAwait(false));
                c.Progress.Report(0.9 * (i + 1) / pages.Count);
            }
            var joined = PdfOcr.JoinPages(texts);
            if (joined.Length == 0) { c.Skip("No readable text found in this PDF."); return; }
            var o = c.NewOutput(".txt", "_ocr");
            await File.WriteAllTextAsync(o.TempPath, joined + "\n", Utf8NoBom, ct).ConfigureAwait(false);
            c.Message = Fmt.Plural(pages.Count, "page");
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* temp cleanup is best-effort */ }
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

    /// <summary>
    /// Pulls the page images out of a .cbz into a new folder, in reading order. Entries
    /// that are not pages (notes, ComicInfo.xml, system junk) stay in the archive, and
    /// the message counts them. Page names are flattened to bare file names, so an
    /// entry path can never escape the output folder.
    /// </summary>
    public static Task ExtractComic(JobContext c, CancellationToken ct)
    {
        using var zip = ZipFile.OpenRead(c.Item.Path);
        var byName = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in zip.Entries) byName.TryAdd(e.FullName, e);
        var (pages, skipped) = ComicArchive.Plan(byName.Keys);
        if (pages.Count == 0) { c.Skip("No page images in this comic file."); return Task.CompletedTask; }

        var o = c.NewFolder("_pages");
        var dest = Path.GetFullPath(o.TempPath) + Path.DirectorySeparatorChar;
        // Sizes come from the zip's directory; .NET also stops an entry that inflates past its stated size.
        long needed = pages.Sum(p => byName[p].Length);
        if (needed > OutputPlanner.ExtractBudget(dest)) throw OutputPlanner.NoRoomToExtract(dest);

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < pages.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var raw = ComicArchive.FileName(pages[i]);
            var name = OutputPlanner.SafeStem(Path.GetFileNameWithoutExtension(raw)) + Path.GetExtension(raw);
            if (!used.Add(name))
            {
                var stem = Path.GetFileNameWithoutExtension(name);
                var ext = Path.GetExtension(name);
                for (int n = 2; ; n++)
                {
                    var candidate = $"{stem} ({n}){ext}";
                    if (used.Add(candidate)) { name = candidate; break; }
                }
            }
            byName[pages[i]].ExtractToFile(Path.Combine(dest, name), overwrite: false);
            c.Progress.Report(Math.Min(0.99, (double)(i + 1) / pages.Count));
        }
        c.Message = skipped == 0
            ? $"{Fmt.Plural(pages.Count, "page")} extracted"
            : $"{Fmt.Plural(pages.Count, "page")} extracted · {skipped} left out (not images)";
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
