using System.ComponentModel;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace CtxDrop.Core;

internal static partial class Handlers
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
            throw new ToolException("'Change subtitle times' does not support ASS files. Convert the file to SRT first. Then change the times.");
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
            throw new ToolException("ffprobe is not available, so CtxDrop cannot read the subtitle tracks.");
        var lines = new List<string>();
        var result = await ProcessRunner.RunAsync(ffprobe,
            ["-v", "quiet", "-print_format", "json", "-show_streams", c.Item.Path],
            line => { lock (lines) lines.Add(line); }, null, null, ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new ToolException($"CtxDrop cannot read '{c.Item.Name}' as a video file.");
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
            ?? throw new ToolException("'Join video files' needs ffprobe, which is part of FFmpeg. Run 'CtxDrop.exe deps' for the guided install.");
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
            throw new ToolException($"CtxDrop cannot read '{item.Name}' as a video file.");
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
            ?? throw new ToolException("'Shrink to a set size' needs ffprobe, which is part of FFmpeg. Run 'CtxDrop.exe deps' for the guided install.");
        var probe = await ProbeAsync(ffprobe, c.Item, ct).ConfigureAwait(false);
        if (probe.Duration <= 0)
            throw new ToolException($"CtxDrop cannot find the length of '{c.Item.Name}', so it cannot make a copy under the size limit.");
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
}
