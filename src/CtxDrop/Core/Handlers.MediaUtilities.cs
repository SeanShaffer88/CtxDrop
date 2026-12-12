using System.Globalization;
using System.Text;
using System.Text.Json;

namespace CtxDrop.Core;

internal static partial class Handlers
{
    public static async Task NormalizeMediaAudio(JobContext c, CancellationToken ct)
    {
        await MediaUtilityOperations.ProbeAsync(c, ct).ConfigureAwait(false);
        var output = c.NewSuffixed("_normalized", SameAudioExt(c.Item));
        var args = FfArgs.Normalize(c.Item.Path, output.TempPath);
        args[args.IndexOf("-af") + 1] = $"loudnorm=I={MediaUtilityOperations.Loudness(c.Params)}:TP=-1.5:LRA=11";
        args.InsertRange(args.Count - 1, ["-fs", "4294967296"]);
        await MediaUtilityOperations.RunAsync(c, args, ct).ConfigureAwait(false);
    }

    public static async Task NormalizeMediaVideo(JobContext c, CancellationToken ct)
    {
        await MediaUtilityOperations.ProbeAsync(c, ct).ConfigureAwait(false);
        var output = c.NewSuffixed("_normalized", ".mp4");
        var args = FfArgs.NormalizeVideo(c.Item.Path, output.TempPath);
        args[args.IndexOf("-af") + 1] = $"loudnorm=I={MediaUtilityOperations.Loudness(c.Params)}:TP=-1.5:LRA=11";
        args.InsertRange(args.Count - 1, ["-fs", "4294967296"]);
        await MediaUtilityOperations.RunAsync(c, args, ct).ConfigureAwait(false);
    }

    public static async Task SpeechAudio(JobContext c, CancellationToken ct)
    {
        await MediaUtilityOperations.ProbeAsync(c, ct).ConfigureAwait(false);
        var output = c.NewSuffixed("_speech", ".wav");
        await MediaUtilityOperations.RunAsync(c, ["-i", c.Item.Path, "-map", "0:a:0", "-vn", "-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", "-fs", "1073741824", output.TempPath], ct).ConfigureAwait(false);
    }

    public static async Task FilterVideo(JobContext c, CancellationToken ct, string operation)
    {
        await MediaUtilityOperations.ProbeAsync(c, ct).ConfigureAwait(false);
        var filter = MediaUtilityOperations.VideoFilter(operation, c.Params);
        var output = c.NewSuffixed("_" + operation, ".mp4");
        await MediaUtilityOperations.RunAsync(c, ["-i", c.Item.Path, "-map", "0:v:0", "-map", "0:a?", "-vf", filter + ",scale=trunc(iw/2)*2:trunc(ih/2)*2", .. MediaUtilityOperations.Mp4, output.TempPath], ct).ConfigureAwait(false);
    }

    public static async Task BurnVideoSubtitles(JobContext c, CancellationToken ct)
    {
        var path = c.Str("subtitle_file");
        if (path.Length == 0) { c.Skip("Choose a local SRT subtitle file."); return; }
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path) || !Path.GetExtension(path).Equals(".srt", StringComparison.OrdinalIgnoreCase)
            || new FileInfo(path).Length > 4 * 1024 * 1024) throw new ToolException("Choose a local SRT file up to 4 MiB.");
        await MediaUtilityOperations.ProbeAsync(c, ct).ConfigureAwait(false);
        var scratch = NewImageScratch();
        try
        {
            byte[] bytes = new byte[4 * 1024 * 1024 + 1];
            await using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true))
            {
                int length = await input.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, ct).ConfigureAwait(false);
                if (length > 4 * 1024 * 1024) throw new ToolException("The SRT file exceeds its 4 MiB limit.");
                bytes = bytes[..length];
            }
            _ = new UTF8Encoding(false, true).GetString(bytes);
            await File.WriteAllBytesAsync(Path.Combine(scratch, "captions.srt"), bytes, ct).ConfigureAwait(false);
            var output = c.NewSuffixed("_subtitled", ".mp4");
            await MediaUtilityOperations.RunAsync(c, ["-i", c.Item.Path, "-map", "0:v:0", "-map", "0:a?", "-vf", "subtitles=filename=captions.srt,scale=trunc(iw/2)*2:trunc(ih/2)*2", .. MediaUtilityOperations.Mp4, output.TempPath], ct, scratch).ConfigureAwait(false);
        }
        finally { ContextObjects.DeleteContextStaging(scratch); }
    }

    public static async Task LogoVideo(JobContext c, CancellationToken ct)
    {
        var logo = c.Str("logo");
        if (logo.Length == 0) { c.Skip("Choose a local logo image."); return; }
        if (!Path.IsPathFullyQualified(logo) || !File.Exists(logo) || new FileInfo(logo).Length > 64 * 1024 * 1024) throw new ToolException("Choose a local logo image up to 64 MiB.");
        var info = await MediaUtilityOperations.ProbeAsync(c, ct).ConfigureAwait(false);
        await ImageUtilityOperations.ProbeAsync(UtilityProbe(c), logo, ct).ConfigureAwait(false);
        int width = Math.Max(2, (int)(info.Width * Math.Clamp(c.Int("logo_percent", 20), 1, 50) / 100.0));
        double opacity = c.Num("logo_opacity", .65);
        if (!double.IsFinite(opacity) || opacity is < .05 or > 1) throw new ToolException("Logo opacity must be between 0.05 and 1.");
        var filter = $"[1:v]scale={width}:-1,format=rgba,colorchannelmixer=aa={opacity.ToString("0.###", CultureInfo.InvariantCulture)}[logo];[0:v][logo]overlay=W-w-12:H-h-12:shortest=1,scale=trunc(iw/2)*2:trunc(ih/2)*2[v]";
        var output = c.NewSuffixed("_logo", ".mp4");
        await MediaUtilityOperations.RunAsync(c, ["-i", c.Item.Path, "-loop", "1", "-i", logo, "-filter_complex", filter, "-map", "[v]", "-map", "0:a?", .. MediaUtilityOperations.Mp4, output.TempPath], ct).ConfigureAwait(false);
    }

    public static async Task VideoScenes(JobContext c, CancellationToken ct, bool contactSheet)
    {
        await MediaUtilityOperations.ProbeAsync(c, ct).ConfigureAwait(false);
        string threshold = MediaUtilityOperations.SceneThreshold(c.Params).ToString("0.###", CultureInfo.InvariantCulture);
        var times = new List<double>();
        void Capture(string line)
        {
            var match = MediaUtilityOperations.FrameTime.Match(line);
            if (match.Success && double.TryParse(match.Groups["time"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var time)
                && double.IsFinite(time) && time >= 0 && times.Count < 10_000) times.Add(time);
        }
        string filter = $"select='eq(n,0)+gt(scene,{threshold})',showinfo";
        if (contactSheet)
        {
            var output = c.NewSuffixed("_contact", ".png");
            filter += ",scale=320:180:force_original_aspect_ratio=decrease,pad=320:180:(ow-iw)/2:(oh-ih)/2,tile=4x3:nb_frames=12:padding=4:margin=4";
            await MediaUtilityOperations.RunAsync(c, ["-i", c.Item.Path, "-vf", filter, "-frames:v", "1", "-an", "-c:v", "png", "-f", "image2", "-update", "1", output.TempPath], ct, onStderr: Capture).ConfigureAwait(false);
            c.Message = "Up to 12 scene key frames, in time order.";
        }
        else
        {
            await MediaUtilityOperations.RunAsync(c, ["-i", c.Item.Path, "-vf", filter, "-frames:v", "10000", "-an", "-fps_mode", "vfr", "-f", "null", "-"], ct, onStderr: Capture).ConfigureAwait(false);
            var output = c.NewSuffixed("_scenes", ".json");
            await WriteText(output, JsonSerializer.Serialize(new { sceneThreshold = double.Parse(threshold, CultureInfo.InvariantCulture), timestampsSeconds = times, limit = 10_000, truncated = times.Count == 10_000 }, Automation.Json) + "\n", ct).ConfigureAwait(false);
        }
    }
}
