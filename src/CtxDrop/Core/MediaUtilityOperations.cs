using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CtxDrop.Core;

/// <summary>Validated offline media plans. Engines run only when the caller explicitly invokes an action.</summary>
public static class MediaUtilityOperations
{
    /// <summary>Only the three advertised EBU R128 integrated loudness targets are accepted.</summary>
    public static int Loudness(IReadOnlyDictionary<string, string> values) => values.GetValueOrDefault("loudness", "-16") switch
    { "-14" => -14, "-16" => -16, "-23" => -23, _ => throw new ArgumentException("Choose -14, -16 or -23 LUFS.") };

    /// <summary>Builds a filter from fixed choices, without accepting filter-language input.</summary>
    public static string VideoFilter(string operation, IReadOnlyDictionary<string, string> values) => operation switch
    {
        "crop" => values.GetValueOrDefault("video_aspect", "9:16") switch
        {
            "9:16" => "crop=w='trunc(min(iw,ih*9/16)/2)*2':h='trunc(min(ih,iw*16/9)/2)*2'",
            "1:1" => "crop=w='trunc(min(iw,ih)/2)*2':h='trunc(min(iw,ih)/2)*2'",
            _ => throw new ArgumentException("Choose 9:16 or 1:1."),
        },
        "flip" => values.GetValueOrDefault("video_flip", "horizontal") switch
        { "horizontal" => "hflip", "vertical" => "vflip", _ => throw new ArgumentException("Choose horizontal or vertical flipping.") },
        _ => throw new ArgumentException("Unknown video operation."),
    };

    /// <summary>Parses a finite scene score in the documented zero-to-one range.</summary>
    public static double SceneThreshold(IReadOnlyDictionary<string, string> values)
    {
        if (!double.TryParse(values.GetValueOrDefault("scene_threshold", "0.3"), NumberStyles.Float, CultureInfo.InvariantCulture, out var threshold)
            || !double.IsFinite(threshold) || threshold is < .01 or > .99) throw new ArgumentException("Scene threshold must be between 0.01 and 0.99.");
        return threshold;
    }

    internal static async Task<(double Duration, int Width, int Height)> ProbeAsync(JobContext c, CancellationToken ct)
    {
        if (new FileInfo(c.Item.Path).Length > 4L * 1024 * 1024 * 1024) throw new ToolException("This action accepts media up to 4 GiB.");
        var probe = FfmpegLocator.FindProbe(c.Settings, c.FfmpegExe) ?? throw new ToolException("This action needs ffprobe beside FFmpeg.");
        var text = new StringBuilder();
        var result = await ProcessRunner.RunAsync(probe, ["-v", "error", "-protocol_whitelist", "file,pipe", "-show_entries", "format=duration:stream=codec_type,width,height", "-of", "json", c.Item.Path],
            line => text.AppendLine(line), null, TimeSpan.FromSeconds(10), ct, limits: new(TimeSpan.FromSeconds(15), 64 * 1024)).ConfigureAwait(false);
        if (result.ExitCode != 0) throw new ToolException("Cannot read the media duration.");
        using var document = JsonDocument.Parse(text.ToString());
        if (!document.RootElement.TryGetProperty("format", out var format) || !format.TryGetProperty("duration", out var durationValue)
            || !double.TryParse(durationValue.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double duration)
            || !double.IsFinite(duration) || duration is <= 0 or > 7200) throw new ToolException("This action needs a known duration of at most two hours.");
        int width = 0, height = 0;
        if (document.RootElement.TryGetProperty("streams", out var streams))
            foreach (var stream in streams.EnumerateArray())
                if (stream.TryGetProperty("codec_type", out var type) && type.GetString() == "video")
                { width = stream.GetProperty("width").GetInt32(); height = stream.GetProperty("height").GetInt32(); break; }
        if (width < 0 || height < 0 || width > 8192 || height > 8192 || (long)width * height > 33_554_432)
            throw new ToolException("Video dimensions exceed the 8K or 32 megapixel limit.");
        if (c.Item.Kind == FileKind.Video && (width < 2 || height < 2)) throw new ToolException("No usable video stream was found.");
        return (duration, width, height);
    }

    internal static async Task RunAsync(JobContext c, IEnumerable<string> args, CancellationToken ct, string? workingDirectory = null, Action<string>? onStderr = null)
    {
        var prefix = new[] { "-hide_banner", "-nostdin", "-y", "-threads", "2", "-filter_threads", "1", "-filter_complex_threads", "1" };
        var arguments = new List<string>();
        foreach (var argument in args)
        {
            if (argument == "-i") arguments.AddRange(["-protocol_whitelist", "file,pipe"]);
            arguments.Add(argument);
        }
        var result = await ProcessRunner.RunAsync(c.FfmpegExe, prefix.Concat(arguments), null, onStderr, TimeSpan.FromMinutes(2), ct,
            workingDirectory, limits: new(TimeSpan.FromMinutes(30), 4 * 1024 * 1024)).ConfigureAwait(false);
        if (result.ExitCode != 0 || result.Stalled) throw new ToolException("FFmpeg could not complete this media operation. The source was not changed.");
        var path = arguments.LastOrDefault();
        if (path is not null && File.Exists(path) && new FileInfo(path).Length >= 4L * 1024 * 1024 * 1024)
            throw new ToolException("The media copy reached its 4 GiB output limit and was discarded.");
    }

    internal static readonly string[] Mp4 = ["-c:v", "libx264", "-preset", "veryfast", "-crf", "23", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "160k", "-movflags", "+faststart", "-fs", "4294967296"];
    internal static readonly Regex FrameTime = new(@"\bpts_time:(?<time>\d+(?:\.\d+)?)", RegexOptions.NonBacktracking | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));
}
