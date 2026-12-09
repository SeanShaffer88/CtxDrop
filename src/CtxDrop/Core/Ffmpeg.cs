namespace CtxDrop.Core;

public static class FfmpegLocator
{
    /// <summary>Configured path, then beside the exe, then the tools cache, then PATH and common package-manager spots.</summary>
    public static string? Find(Settings s)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string?[] candidates =
        [
            string.IsNullOrWhiteSpace(s.FfmpegPath) ? null : Environment.ExpandEnvironmentVariables(s.FfmpegPath),
            Path.Combine(AppPaths.ExeDir, "ffmpeg.exe"),
            Path.Combine(AppPaths.ExeDir, "ffmpeg", "bin", "ffmpeg.exe"),
            Path.Combine(AppPaths.ToolsDir, "ffmpeg.exe"),
            Path.Combine(AppPaths.ToolsDir, "bin", "ffmpeg.exe"),
            ExeResolver.FromPath("ffmpeg.exe"),
            Path.Combine(local, "Microsoft", "WinGet", "Links", "ffmpeg.exe"),
            @"C:\ProgramData\chocolatey\bin\ffmpeg.exe",
            Path.Combine(profile, "scoop", "shims", "ffmpeg.exe"),
        ];
        return candidates.FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(p));
    }

    /// <summary>True when the file runs and identifies itself as FFmpeg.</summary>
    public static bool Validate(string path)
    {
        try
        {
            var psi = new ProcessStartInfo(path, "-hide_banner -version")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                WorkingDirectory = Path.GetDirectoryName(path)!,
            };
            using var p = Process.Start(psi);
            if (p is null) return false;
            var first = p.StandardOutput.ReadLine() ?? "";
            if (!p.WaitForExit(5000)) { p.Kill(true); return false; }
            return first.StartsWith("ffmpeg version", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
    }
}

public static partial class Ffmpeg
{
    static readonly string[] Prefix = ["-hide_banner", "-nostdin", "-y", "-progress", "pipe:1", "-nostats"];

    sealed class Box { public double Value; }

    /// <summary>Runs ffmpeg, reporting progress from -progress output against the input duration (or knownDuration).</summary>
    public static async Task RunAsync(string exe, IReadOnlyList<string> args, IProgress<double>? progress,
        CancellationToken ct, double? knownDuration = null)
    {
        var total = new Box { Value = knownDuration ?? 0 };
        var result = await ProcessRunner.RunAsync(exe, Prefix.Concat(args),
            onStdout: line =>
            {
                if (progress is null || !TryParseOutTime(line, out var sec)) return;
                var d = Volatile.Read(ref total.Value);
                if (d > 0) progress.Report(Math.Clamp(sec / d, 0, 0.99));
            },
            onStderr: line =>
            {
                if (Volatile.Read(ref total.Value) <= 0 && TryParseDuration(line, out var d))
                    Volatile.Write(ref total.Value, d);
            },
            stallTimeout: TimeSpan.FromMinutes(2), ct, Path.GetDirectoryName(exe)).ConfigureAwait(false);

        if (result.Stalled) throw new ToolException("FFmpeg stopped responding (no output for 2 minutes).");
        if (result.ExitCode != 0) throw new ToolException(Summarize(result.StderrTail));
    }

    /// <summary>
    /// The first video stream's height as displayed (a 90° rotation flag swaps width and height), read from
    /// <c>ffmpeg -i</c>; null when it can't be told.
    /// </summary>
    public static async Task<int?> VideoHeightAsync(string exe, string input, CancellationToken ct) =>
        (await ProbeSizeAsync(exe, input, ct).ConfigureAwait(false))?.H;

    /// <summary>
    /// The first stream's displayed size (width, height), read from <c>ffmpeg -i</c> without decoding it;
    /// null when it can't be told. Works for still images too (HEIC/AVIF/WebP included).
    /// </summary>
    public static async Task<(int W, int H)?> ProbeSizeAsync(string exe, string input, CancellationToken ct)
    {
        int w = 0, h = 0;
        bool quarterTurn = false;
        await ProcessRunner.RunAsync(exe, ["-hide_banner", "-i", input], null, line =>
        {
            if (h == 0 && TryParseVideoSize(line, out var ww, out var hh)) { w = ww; h = hh; }
            else if (h > 0 && line.Contains("rotation of", StringComparison.Ordinal)
                     && (line.Contains("90.00", StringComparison.Ordinal) || line.Contains("270.00", StringComparison.Ordinal)))
                quarterTurn = true;
        }, TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
        return h == 0 ? null : quarterTurn ? (h, w) : (w, h);
    }

    /// <summary>"Stream #0:0…: Video: h264 …, yuv420p, 1920x1080 [SAR 1:1 DAR 16:9], …" → 1920, 1080.</summary>
    public static bool TryParseVideoSize(string line, out int width, out int height)
    {
        width = height = 0;
        if (!line.Contains("Stream #", StringComparison.Ordinal)) return false;
        var m = VideoSizeRegex().Match(line);
        return m.Success && int.TryParse(m.Groups[1].ValueSpan, out width) && int.TryParse(m.Groups[2].ValueSpan, out height);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@": Video: .*?[ ,](\d{2,5})x(\d{2,5})(?=[\s,\[]|$)", System.Text.RegularExpressions.RegexOptions.None, 1000)]
    private static partial System.Text.RegularExpressions.Regex VideoSizeRegex();

    public static bool TryParseDuration(string line, out double seconds)
    {
        seconds = 0;
        var i = line.IndexOf("Duration:", StringComparison.Ordinal);
        if (i < 0) return false;
        var rest = line[(i + 9)..].TrimStart();
        var end = rest.IndexOf(',');
        return TryParseTime(end >= 0 ? rest[..end] : rest, out seconds) && seconds > 0;
    }

    public static bool TryParseOutTime(string line, out double seconds)
    {
        seconds = 0;
        // out_time_ms is (despite its name) microseconds, same as out_time_us.
        if (line.StartsWith("out_time_us=", StringComparison.Ordinal) || line.StartsWith("out_time_ms=", StringComparison.Ordinal))
        {
            if (!long.TryParse(line.AsSpan(12), NumberStyles.Integer, CultureInfo.InvariantCulture, out var us) || us < 0) return false;
            seconds = us / 1_000_000.0;
            return true;
        }
        return false;
    }

    /// <summary>Parses "90", "1:30", "1:02:03.5" or "83.25" into seconds.</summary>
    public static bool TryParseTime(string? text, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Trim().Split(':');
        if (parts.Length > 3) return false;
        double acc = 0;
        foreach (var part in parts)
        {
            if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || v < 0 || double.IsInfinity(v))
                return false;
            acc = acc * 60 + v;
        }
        seconds = acc;
        return true;
    }

    public static string Summarize(IReadOnlyList<string> stderr)
    {
        var lines = stderr.Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        string[] keys = ["error", "invalid", "unknown encoder", "no such file", "not found", "matches no streams", "does not contain", "unsupported", "permission denied", "could not"];
        var relevant = lines.Where(l => keys.Any(k => l.Contains(k, StringComparison.OrdinalIgnoreCase))).TakeLast(3).ToList();
        if (relevant.Count == 0) relevant = lines.TakeLast(2).ToList();
        var msg = relevant.Count == 0 ? "FFmpeg failed without an error message." : string.Join(" · ", relevant);

        if (msg.Contains("matches no streams", StringComparison.OrdinalIgnoreCase))
            return "This file has no audio track.";
        if (msg.Contains("Unknown encoder", StringComparison.OrdinalIgnoreCase) || msg.Contains("Encoder not found", StringComparison.OrdinalIgnoreCase))
            return msg + " — this FFmpeg build lacks that encoder; install a full build (e.g. winget install Gyan.FFmpeg).";
        return "FFmpeg: " + msg;
    }
}

/// <summary>Argument lists for each FFmpeg operation. Pure functions, so they're unit-tested.</summary>
public static class FfArgs
{
    public const string EvenScale = "scale=trunc(iw/2)*2:trunc(ih/2)*2";

    static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    static List<string> In(string input, double? start, double? length)
    {
        var a = new List<string>();
        if (start is > 0) { a.Add("-ss"); a.Add(F(start.Value)); }
        a.Add("-i"); a.Add(input);
        if (length is > 0) { a.Add("-t"); a.Add(F(length.Value)); }
        return a;
    }

    /// <summary>One-pass palette generation + dithering: far better GIF quality than ffmpeg's default palette.</summary>
    public static List<string> Gif(string input, string output, int fps, int width, double? start, double? length)
    {
        var a = In(input, start, length);
        var scale = width > 0 ? $"scale='min({width},iw)':-1:flags=lanczos" : "scale=iw:-1:flags=lanczos";
        a.AddRange([
            "-vf", $"fps={fps},{scale},split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle",
            "-loop", "0", output,
        ]);
        return a;
    }

    public static List<string> H264(string input, string output, int crf, int maxDim, double? start = null, double? length = null)
    {
        var a = In(input, start, length);
        var vf = maxDim > 0
            ? $"scale=w='min({maxDim},iw)':h='min({maxDim},ih)':force_original_aspect_ratio=decrease:force_divisible_by=2"
            : EvenScale;
        a.AddRange([
            "-map", "0:v:0", "-map", "0:a?", "-vf", vf,
            "-c:v", "libx264", "-preset", "medium", "-crf", crf.ToString(CultureInfo.InvariantCulture), "-pix_fmt", "yuv420p",
            "-c:a", "aac", "-b:a", "160k", "-movflags", "+faststart", output,
        ]);
        return a;
    }

    public static List<string> WebM(string input, string output) =>
    [
        "-i", input, "-map", "0:v:0", "-map", "0:a?", "-vf", EvenScale,
        "-c:v", "libvpx-vp9", "-crf", "32", "-b:v", "0", "-row-mt", "1", "-deadline", "good", "-cpu-used", "4",
        "-c:a", "libopus", "-b:a", "128k", output,
    ];

    public static List<string> Remux(string input, string output) => ["-i", input, "-map", "0", "-c", "copy", output];

    public static List<string> Mute(string input, string output) => ["-i", input, "-map", "0", "-map", "-0:a", "-c", "copy", output];

    public static List<string> ExtractAudio(string input, string output) =>
        ["-i", input, "-map", "0:a:0", "-vn", .. AudioCodec(Path.GetExtension(output)), output];

    public static List<string> Frames(string input, string folder, double fps) =>
        ["-i", input, "-vf", $"fps={F(fps)}", Path.Combine(folder, "frame_%05d.png")];

    /// <summary>
    /// Every frame of one video track, in display order, with no frame-rate
    /// conversion: frame sync is passthrough, so nothing is dropped or duplicated.
    /// The track is picked by its index among the file's video streams (see
    /// FrameProbe) so cover art is never the source. JPG writes at q:v 2.
    /// </summary>
    public static List<string> FramesEvery(string input, string folder, bool jpg, int videoIndex)
    {
        var a = new List<string> { "-i", input, "-map", $"0:v:{videoIndex}", "-fps_mode", "passthrough" };
        if (jpg) { a.Add("-q:v"); a.Add("2"); }
        a.Add(Path.Combine(folder, jpg ? "frame_%09d.jpg" : "frame_%09d.png"));
        return a;
    }

    public static List<string> Still(string input, string output, double at)
    {
        var a = In(input, at, null);
        a.AddRange(["-frames:v", "1", "-update", "1", output]);
        return a;
    }

    public static List<string> TrimCopy(string input, string output, double start, double? length)
    {
        var a = In(input, start, length);
        a.AddRange(["-map", "0", "-c", "copy", "-avoid_negative_ts", "make_zero", output]);
        return a;
    }

    public static List<string> AudioConvert(string input, string output, double? start = null, double? length = null)
    {
        var a = In(input, start, length);
        a.AddRange(["-map", "0:a:0", "-vn", "-map_metadata", "0", .. AudioCodec(Path.GetExtension(output)), output]);
        return a;
    }

    public static List<string> Normalize(string input, string output) =>
    [
        "-i", input, "-map", "0:a:0", "-vn", "-af", "loudnorm=I=-16:TP=-1.5:LRA=11", "-ar", "48000",
        .. AudioCodec(Path.GetExtension(output)), output,
    ];

    /// <summary>The same loudness target for a video: the picture is re-encoded with the
    /// house H.264 settings (the source codec rarely fits an MP4 unchanged), the audio
    /// goes through loudnorm.</summary>
    public static List<string> NormalizeVideo(string input, string output) =>
    [
        "-i", input, "-map", "0:v:0", "-map", "0:a:0", "-af", "loudnorm=I=-16:TP=-1.5:LRA=11", "-ar", "48000",
        .. H264Out, output,
    ];

    /// <summary>Joins audio files end to end. Every input is decoded and joined with the
    /// concat filter, so mixed formats, sample rates and bitrates are all fine.</summary>
    public static List<string> JoinAudio(IReadOnlyList<string> inputs, string output)
    {
        var a = new List<string>();
        foreach (var input in inputs) { a.Add("-i"); a.Add(input); }
        var filter = string.Concat(inputs.Select((_, i) => $"[{i}:a:0]")) + $"concat=n={inputs.Count}:v=0:a=1[a]";
        a.AddRange(["-filter_complex", filter, "-map", "[a]", .. AudioCodec(Path.GetExtension(output)), output]);
        return a;
    }

    /// <summary>One chapter of an audio file, stream-copied: the same codec in the same
    /// container, cut on packet boundaries. Used when the input format carries over
    /// unchanged; other formats re-encode the chapter range through AudioConvert.</summary>
    public static List<string> ChapterSlice(string input, string output, double start, double? length)
    {
        var a = In(input, start, length);
        a.AddRange(["-map", "0:a:0", "-vn", "-map_metadata", "0", "-c", "copy", output]);
        return a;
    }

    /// <summary>
    /// Joins audio parts into one M4B with a chapter per part. Like JoinAudio, every
    /// input is decoded and joined with the concat filter; the chapter block rides in
    /// as one more input (an FFMETADATA file, see AudiobookChapters.BuildMetadata)
    /// and is mapped onto the result.
    /// </summary>
    public static List<string> MergeAudiobook(IReadOnlyList<string> inputs, string metadataFile, string output)
    {
        var a = new List<string>();
        foreach (var input in inputs) { a.Add("-i"); a.Add(input); }
        a.Add("-i"); a.Add(metadataFile);
        var filter = string.Concat(inputs.Select((_, i) => $"[{i}:a:0]")) + $"concat=n={inputs.Count}:v=0:a=1[a]";
        a.AddRange(["-filter_complex", filter, "-map", "[a]",
            "-map_metadata", inputs.Count.ToString(CultureInfo.InvariantCulture),
            .. AudioCodec(Path.GetExtension(output)), "-movflags", "+faststart", output]);
        return a;
    }

    /// <summary>Re-encodes one clip to the join target shape: scaled and padded to the
    /// target frame, the target frame rate, house H.264, and AAC stereo at 48 kHz. A
    /// clip with no audio track gets a silent track, so every part has the same streams
    /// and the final join can stream-copy.</summary>
    public static List<string> NormalizeForJoin(string input, string output, JoinTarget target, bool hasAudio)
    {
        var fps = target.Fps.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        var vf = $"scale={target.Width}:{target.Height}:force_original_aspect_ratio=decrease," +
                 $"pad={target.Width}:{target.Height}:(ow-iw)/2:(oh-ih)/2,setsar=1,fps={fps},format=yuv420p";
        if (hasAudio)
            return ["-i", input, "-vf", vf, "-af", "aresample=48000",
                "-c:v", "libx264", "-preset", "medium", "-crf", "23",
                "-c:a", "aac", "-b:a", "160k", "-ac", "2", "-video_track_timescale", "90000", output];
        return ["-f", "lavfi", "-i", "anullsrc=channel_layout=stereo:sample_rate=48000", "-i", input,
            "-vf", vf, "-map", "1:v:0", "-map", "0:a:0", "-shortest",
            "-c:v", "libx264", "-preset", "medium", "-crf", "23",
            "-c:a", "aac", "-b:a", "160k", "-ac", "2", "-video_track_timescale", "90000", output];
    }

    /// <summary>Joins same-shape parts with the concat demuxer. The parts share codec
    /// and stream layout by construction, so the join stream-copies.</summary>
    public static List<string> ConcatCopies(string listFile, string output) =>
        ["-f", "concat", "-safe", "0", "-i", listFile, "-c", "copy", "-movflags", "+faststart", output];

    static readonly string[] H264Out =
        ["-c:v", "libx264", "-preset", "medium", "-crf", "23", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "160k", "-movflags", "+faststart"];

    /// <summary>Scales down to <paramref name="height"/> lines (never up), width even and in proportion.</summary>
    public static List<string> ScaleHeight(string input, string output, int height) =>
        ["-i", input, "-map", "0:v:0", "-map", "0:a?", "-vf", $"scale=-2:'min({height},ih)':flags=lanczos", .. H264Out, output];

    public static List<string> Rotate(string input, string output, string how) =>
        ["-i", input, "-map", "0:v:0", "-map", "0:a?", "-vf", how switch
        {
            "ccw" => "transpose=2",
            "180" => "transpose=1,transpose=1",
            _ => "transpose=1",
        }, .. H264Out, output];

    public static List<string> Mono(string input, string output) =>
        ["-i", input, "-map", "0:a:0", "-vn", "-map_metadata", "0", "-ac", "1", .. AudioCodec(Path.GetExtension(output)), output];

    /// <summary>
    /// Plays the video at <paramref name="tempo"/>× speed: frame timestamps are scaled by the
    /// inverse factor and the audio is tempo-shifted (pitch preserved). The audio map is
    /// optional, so a silent video just gets faster pictures.
    /// </summary>
    public static List<string> Speed(string input, string output, double tempo) =>
        ["-i", input, "-map", "0:v:0", "-map", "0:a?", "-vf", $"setpts={F(1.0 / tempo)}*PTS",
         "-af", $"atempo={F(tempo)}", .. H264Out, output];

    public static List<string> Waveform(string input, string output) =>
        ["-i", input, "-filter_complex", "aformat=channel_layouts=mono,showwavespic=s=1920x360:colors=0x3A86FF", "-frames:v", "1", output];

    public static List<string> DecodeImage(string input, string pngOutput) =>
        ["-i", input, "-frames:v", "1", "-update", "1", pngOutput];

    /// <summary>Decodes one frame to PNG, scaled to fit (maxW, maxH) — the PNG written is the small one.</summary>
    public static List<string> DecodeImageScaled(string input, string pngOutput, int maxW, int maxH) =>
        ["-i", input, "-vf", $"scale=min({maxW},iw):min({maxH},ih)", "-frames:v", "1", "-update", "1", pngOutput];

    public static List<string> EncodeWebp(string input, string output, int quality) =>
        ["-i", input, "-c:v", "libwebp", "-quality", quality.ToString(CultureInfo.InvariantCulture), "-frames:v", "1", output];

    public static readonly string[] AudioExts = [".mp3", ".wav", ".m4a", ".flac", ".ogg", ".opus"];

    public static string[] AudioCodec(string ext) => ext.ToLowerInvariant() switch
    {
        ".mp3" => ["-c:a", "libmp3lame", "-b:a", "192k"],
        ".wav" => ["-c:a", "pcm_s16le"],
        ".m4a" or ".m4b" => ["-c:a", "aac", "-b:a", "192k"],
        ".flac" => ["-c:a", "flac"],
        ".ogg" => ["-c:a", "libvorbis", "-q:a", "5"],
        ".opus" => ["-c:a", "libopus", "-b:a", "128k"],
        _ => throw new ArgumentException($"No audio codec for {ext}"),
    };
public static List<string> GifToMp4(string input, string output) =>
    [
        "-i", input, "-movflags", "+faststart", "-pix_fmt", "yuv420p", "-vf", EvenScale,
        "-c:v", "libx264", "-crf", "20", "-an", output,
    ];
}

/// <summary>What ffprobe reports about one video file: enough to plan a join.</summary>
public sealed record ProbeInfo(int Width, int Height, double Fps, bool HasAudio, double Duration);

/// <summary>The shape every clip in a join is normalized to.</summary>
public sealed record JoinTarget(int Width, int Height, double Fps);

/// <summary>
/// The join plan: the first file sets the canvas (drop order is the user's intent),
/// dimensions round down to even, the frame rate clamps to 60. Probe parsing lives
/// here so tests can feed it ffprobe JSON directly.
/// </summary>
public static class VideoJoin
{
    public static JoinTarget TargetFrom(ProbeInfo first) => new(
        Math.Max(2, first.Width - first.Width % 2),
        Math.Max(2, first.Height - first.Height % 2),
        first.Fps is > 0 and <= 240 ? Math.Min(60, first.Fps) : 30);

    public static ProbeInfo ParseProbe(string json, string fileName)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var streams = doc.RootElement.GetProperty("streams");
            System.Text.Json.JsonElement? video = null, audio = null;
            foreach (var s in streams.EnumerateArray())
            {
                var type = s.GetProperty("codec_type").GetString();
                if (type == "video" && video is null) video = s;
                if (type == "audio" && audio is null) audio = s;
            }
            if (video is null)
                throw new ToolException($"'{fileName}' has no video stream, so it can't be joined.");
            var v = video.Value;
            var fps = 0.0;
            if (v.TryGetProperty("avg_frame_rate", out var rate) && rate.GetString() is { } r)
            {
                var parts = r.Split('/');
                if (parts.Length == 2
                    && double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var num)
                    && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var den)
                    && den > 0)
                    fps = num / den;
            }
            var duration = 0.0;
            if (doc.RootElement.TryGetProperty("format", out var format)
                && format.TryGetProperty("duration", out var d)
                && double.TryParse(d.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dv))
                duration = dv;
            return new ProbeInfo(v.GetProperty("width").GetInt32(), v.GetProperty("height").GetInt32(),
                fps, audio is not null, duration);
        }
        catch (ToolException) { throw; }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new ToolException($"Couldn't read '{fileName}' as a video file.");
        }
    }
}

/// <summary>
/// Finds the first real video track in ffprobe JSON. A cover image rides along as a
/// video stream with the attached-picture flag; it is not a track. The result is the
/// stream's index among the file's video streams, ready for "-map 0:v:N", or -1 when
/// the file holds no real video track (or the probe text cannot be read).
/// </summary>
public static class FrameProbe
{
    public static int FirstRealVideoIndex(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var streams = doc.RootElement.GetProperty("streams");
            var index = 0;
            foreach (var s in streams.EnumerateArray())
            {
                if (s.GetProperty("codec_type").GetString() != "video") continue;
                var attached = s.TryGetProperty("disposition", out var d)
                    && d.TryGetProperty("attached_pic", out var p)
                    && p.ValueKind == System.Text.Json.JsonValueKind.Number && p.GetInt32() == 1;
                if (!attached) return index;
                index++;
            }
            return -1;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return -1;
        }
    }
}

/// <summary>One chapter of an audiobook: a 1-based number, start and end in seconds, and its title when the file names it.</summary>
public sealed record ChapterInfo(int Number, double Start, double End, string? Title);

/// <summary>
/// The audiobook chapter plan: chapters read from ffprobe JSON, and the FFMETADATA
/// block that writes chapters back into a merged file. Parsing and building are
/// pure, so tests feed them literal text — the same level the video join plan
/// is proven at.
/// </summary>
public static class AudiobookChapters
{
    /// <summary>
    /// The chapters embedded in one file, in order. A file with no chapters gives an
    /// empty list; a chapter whose times can't be read is left out (it can't be cut).
    /// Text that isn't probe JSON at all is refused plainly.
    /// </summary>
    public static IReadOnlyList<ChapterInfo> ParseChapters(string json, string fileName)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("chapters", out var chapters)
                || chapters.ValueKind != System.Text.Json.JsonValueKind.Array)
                return [];
            var list = new List<ChapterInfo>();
            foreach (var ch in chapters.EnumerateArray())
            {
                if (!TryTime(ch, "start_time", out var start) || !TryTime(ch, "end_time", out var end)) continue;
                string? title = null;
                if (ch.TryGetProperty("tags", out var tags) && tags.TryGetProperty("title", out var t)
                    && t.ValueKind == System.Text.Json.JsonValueKind.String && t.GetString() is { } s && s.Trim().Length > 0)
                    title = s.Trim();
                list.Add(new ChapterInfo(list.Count + 1, start, end, title));
            }
            return list;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
        {
            throw new ToolException($"Couldn't read '{fileName}' as an audio file.");
        }
    }

    static bool TryTime(System.Text.Json.JsonElement ch, string key, out double seconds)
    {
        seconds = 0;
        return ch.TryGetProperty(key, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String
            && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) && seconds >= 0;
    }

    /// <summary>The file's length in seconds from the same probe JSON; 0 when the probe does not say.</summary>
    public static double ParseDuration(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("format", out var format)
                && format.TryGetProperty("duration", out var d)
                && d.ValueKind == System.Text.Json.JsonValueKind.String
                && double.TryParse(d.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0)
                return v;
        }
        catch (System.Text.Json.JsonException) { /* no readable length: 0 says so */ }
        return 0;
    }

    /// <summary>
    /// The FFMETADATA text that gives each part its own chapter, in order: the chapter
    /// boundaries are the parts' lengths laid end to end, in milliseconds. Titles
    /// escape the characters the format treats as special (= ; # \ and line breaks).
    /// </summary>
    public static string BuildMetadata(IReadOnlyList<(string Title, double Duration)> parts)
    {
        var sb = new System.Text.StringBuilder(";FFMETADATA1\n");
        long at = 0;
        foreach (var (title, duration) in parts)
        {
            var length = Math.Max(0, (long)Math.Round(duration * 1000));
            sb.Append("[CHAPTER]\nTIMEBASE=1/1000\n");
            sb.Append("START=").Append(at).Append('\n');
            sb.Append("END=").Append(at + length).Append('\n');
            sb.Append("title=").Append(Escape(title)).Append('\n');
            at += length;
        }
        return sb.ToString();
    }

    static string Escape(string value)
    {
        var sb = new System.Text.StringBuilder(value.Length);
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '\\': case '=': case ';': case '#':
                    sb.Append('\\').Append(ch); break;
                case '\n':
                    sb.Append('\\').Append('\n'); break;
                case '\r':
                    break; // dropped: a chapter title is one line
                default:
                    sb.Append(ch); break;
            }
        }
        return sb.ToString();
    }

    /// <summary>"03 - The Long Night.m4b" — or just the number when the chapter has no title. Made file-name-safe.</summary>
    public static string FileName(ChapterInfo chapter, string ext) =>
        OutputPlanner.SafeStem(chapter.Title is { } t
            ? $"{chapter.Number.ToString("D2", CultureInfo.InvariantCulture)} - {t}"
            : chapter.Number.ToString("D2", CultureInfo.InvariantCulture)) + ext;
}

