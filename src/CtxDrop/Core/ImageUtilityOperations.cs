using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CtxDrop.Core;

/// <summary>Host-neutral image operations through explicitly selected local FFmpeg tools. No implicit downloads or network access.</summary>
public static class ImageUtilityOperations
{
    public const long MaxImagePixels = 64_000_000;

    /// <summary>Validates bounded numeric filter parameters and builds a filter without caller-supplied syntax.</summary>
    public static string Filter(string operation, IReadOnlyDictionary<string, string> parameters)
    {
        double N(string key, double fallback, double min, double max)
        {
            double value = parameters.TryGetValue(key, out var text) ? double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : double.NaN : fallback;
            if (!double.IsFinite(value) || value < min || value > max) throw new ToolException("Image parameter is outside its supported range: " + key);
            return value;
        }
        string S(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);
        string ratio = parameters.GetValueOrDefault("aspect", "16:9");
        string crop = ratio switch { "16:9" => "16/9", "9:16" => "9/16", "4:3" => "4/3", "1:1" => "1", _ => throw new ToolException("Choose 16:9, 9:16, 4:3 or 1:1.") };
        // https://ffmpeg.org/ffmpeg-filters.html (crop, colorchannelmixer, gblur, unsharp and eq)
        return operation switch
        {
            "crop" => $"crop=w='min(iw,ih*{crop})':h='min(ih,iw/({crop}))':x=(iw-ow)/2:y=(ih-oh)/2:exact=1",
            "rotate180" => "hflip,vflip",
            "vertical" => "vflip",
            "sepia" => "colorchannelmixer=.393:.769:.189:0:.349:.686:.168:0:.272:.534:.131",
            "blur" => "gblur=sigma=" + S(N("blur_strength", 2, .1, 20)),
            "sharpen" => "unsharp=5:5:" + S(N("sharpen_strength", 1, .1, 3)) + ":5:5:0",
            "adjust" => "eq=brightness=" + S(N("brightness", 0, -1, 1)) + ":contrast=" + S(N("contrast", 1, 0, 3)) + ":saturation=" + S(N("saturation", 1, 0, 3)),
            _ => throw new ToolException("Unknown image filter."),
        };
    }

    /// <summary>Reads dimensions before decoding. The file must have a bounded first image/video stream.</summary>
    public static async Task<(int Width, int Height)> ProbeAsync(string ffprobe, string input, CancellationToken ct)
    {
        var text = new StringBuilder();
        var result = await ProcessRunner.RunAsync(ffprobe,
            ["-v", "error", "-protocol_whitelist", "file,pipe", "-select_streams", "v:0", "-show_entries", "stream=width,height", "-of", "json", input],
            line => text.AppendLine(line), null, TimeSpan.FromSeconds(10), ct, limits: new(TimeSpan.FromSeconds(15), 64 * 1024)).ConfigureAwait(false);
        if (result.ExitCode != 0) throw new ToolException("Cannot read the image dimensions.");
        using var document = JsonDocument.Parse(text.ToString());
        if (!document.RootElement.TryGetProperty("streams", out var streams) || streams.GetArrayLength() == 0
            || !streams[0].TryGetProperty("width", out var widthValue) || !streams[0].TryGetProperty("height", out var heightValue)
            || !widthValue.TryGetInt32(out int width) || !heightValue.TryGetInt32(out int height)
            || width < 1 || height < 1 || (long)width * height > MaxImagePixels)
            throw new ToolException("This action accepts images up to 64 megapixels.");
        return (width, height);
    }

    /// <summary>Runs one bounded single-frame operation. Output and scratch paths are supplied by the caller.</summary>
    public static async Task RunAsync(string ffmpeg, IEnumerable<string> arguments, CancellationToken ct)
    {
        var prefix = new[] { "-hide_banner", "-nostdin", "-y", "-threads", "1", "-filter_threads", "1", "-filter_complex_threads", "1" };
        var result = await ProcessRunner.RunAsync(ffmpeg, prefix.Concat(LocalInputs(arguments)), null, null, TimeSpan.FromSeconds(30), ct,
            limits: new(TimeSpan.FromMinutes(2), 1024 * 1024)).ConfigureAwait(false);
        if (result.ExitCode != 0 || result.Stalled) throw new ToolException("FFmpeg could not make the image: " + string.Join(" ", result.StderrTail.TakeLast(3)));
    }

    static IEnumerable<string> LocalInputs(IEnumerable<string> arguments)
    {
        foreach (var argument in arguments)
        {
            if (argument == "-i") { yield return "-protocol_whitelist"; yield return "file,pipe"; }
            yield return argument;
        }
    }

    /// <summary>A bounded RGB24 decode, scaled into a square without distortion and padded with white.</summary>
    public static async Task<byte[]> DecodeRgbAsync(string ffmpeg, string ffprobe, string input, string scratch, int side, CancellationToken ct)
    {
        if (side is < 16 or > 2048) throw new ArgumentOutOfRangeException(nameof(side));
        await ProbeAsync(ffprobe, input, ct).ConfigureAwait(false);
        await RunAsync(ffmpeg, ["-i", input, "-vf", $"scale={side}:{side}:force_original_aspect_ratio=decrease,pad={side}:{side}:(ow-iw)/2:(oh-ih)/2:color=white,format=rgb24",
            "-frames:v", "1", "-f", "rawvideo", "-pix_fmt", "rgb24", scratch], ct).ConfigureAwait(false);
        int expected = checked(side * side * 3);
        if (new FileInfo(scratch).Length != expected) throw new ToolException("The decoded image does not match its expected size.");
        return await File.ReadAllBytesAsync(scratch, ct).ConfigureAwait(false);
    }

    /// <summary>Safe photo facts only. Location, device serials and unknown fields are excluded.</summary>
    public static async Task<JsonObject> PhotoFactsAsync(string ffprobe, string input, CancellationToken ct)
    {
        var text = new StringBuilder();
        const string tags = "make,model,camera_make,camera_model,lens_model,date_time_original,creation_time,date";
        var result = await ProcessRunner.RunAsync(ffprobe, ["-v", "error", "-protocol_whitelist", "file,pipe", "-show_entries", $"format_tags={tags}:stream_tags={tags}", "-of", "json", input],
            line => text.AppendLine(line), null, TimeSpan.FromSeconds(10), ct, limits: new(TimeSpan.FromSeconds(15), 64 * 1024)).ConfigureAwait(false);
        if (result.ExitCode != 0) throw new ToolException("Cannot read photo details.");
        using var document = JsonDocument.Parse(text.ToString());
        var output = new JsonObject();
        var allowed = tags.Split(',').ToHashSet(StringComparer.OrdinalIgnoreCase);
        void Add(JsonElement value)
        {
            if (!value.TryGetProperty("tags", out var metadata) || metadata.ValueKind != JsonValueKind.Object) return;
            foreach (var property in metadata.EnumerateObject())
                if (allowed.Contains(property.Name) && property.Value.ValueKind == JsonValueKind.String)
                {
                    var body = property.Value.GetString() ?? "";
                    if (body.Length <= 512) output[property.Name.ToLowerInvariant()] = body;
                }
        }
        if (document.RootElement.TryGetProperty("format", out var format)) Add(format);
        if (document.RootElement.TryGetProperty("streams", out var streams)) foreach (var stream in streams.EnumerateArray()) Add(stream);
        return output;
    }
}
