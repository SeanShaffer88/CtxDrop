using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CtxDrop.Core;

internal static partial class Handlers
{
    static string UtilityProbe(JobContext context) => FfmpegLocator.FindProbe(context.Settings, context.Tools.Ffmpeg)
        ?? throw new ToolException("This image action needs ffprobe from the FFmpeg tools package.");

    public static async Task FilterImage(JobContext context, CancellationToken ct, string operation)
    {
        await ImageUtilityOperations.ProbeAsync(UtilityProbe(context), context.Item.Path, ct).ConfigureAwait(false);
        var output = context.NewSuffixed("_" + operation, ".png");
        await ImageUtilityOperations.RunAsync(context.FfmpegExe,
            ["-i", context.Item.Path, "-vf", ImageUtilityOperations.Filter(operation, context.Params), "-frames:v", "1", "-map_metadata", "-1",
                "-c:v", "png", "-f", "image2", "-update", "1", output.TempPath], ct).ConfigureAwait(false);
    }

    public static async Task LogoImage(JobContext context, CancellationToken ct)
    {
        string logo = context.Str("logo");
        if (string.IsNullOrWhiteSpace(logo)) { context.Skip("Choose a local logo image."); return; }
        if (!Path.IsPathFullyQualified(logo) || !File.Exists(logo)) throw new ToolException("The logo must be an existing absolute local file path.");
        string probe = UtilityProbe(context);
        var source = await ImageUtilityOperations.ProbeAsync(probe, context.Item.Path, ct).ConfigureAwait(false);
        await ImageUtilityOperations.ProbeAsync(probe, logo, ct).ConfigureAwait(false);
        double opacity = context.Num("logo_opacity", .65);
        int percent = context.Int("logo_percent", 20);
        if (!double.IsFinite(opacity) || opacity is < .05 or > 1 || percent is < 1 or > 50) throw new ToolException("Logo settings exceed their supported limits.");
        int width = Math.Max(1, Math.Min(source.Width, (int)((long)source.Width * percent / 100)));
        int height = Math.Max(1, Math.Min(source.Height, (int)((long)source.Height * percent / 100)));
        string filter = $"[1:v]scale={width}:{height}:force_original_aspect_ratio=decrease,format=rgba,colorchannelmixer=aa={opacity.ToString("0.####", CultureInfo.InvariantCulture)}[logo];[0:v][logo]overlay=x='max(0,W-w-10)':y='max(0,H-h-10)'";
        var output = context.NewSuffixed("_logo", ".png");
        await ImageUtilityOperations.RunAsync(context.FfmpegExe,
            ["-i", context.Item.Path, "-i", logo, "-filter_complex", filter, "-frames:v", "1", "-map_metadata", "-1", "-c:v", "png", "-f", "image2", "-update", "1", output.TempPath], ct).ConfigureAwait(false);
    }

    public static async Task ImagePalette(JobContext context, CancellationToken ct)
    {
        await ImageUtilityOperations.ProbeAsync(UtilityProbe(context), context.Item.Path, ct).ConfigureAwait(false);
        var scratch = NewImageScratch();
        try
        {
            var path = Path.Combine(scratch, "sample.rgb");
            await ImageUtilityOperations.RunAsync(context.FfmpegExe,
                ["-i", context.Item.Path, "-vf", "scale=64:64,format=rgb24", "-frames:v", "1", "-f", "rawvideo", "-pix_fmt", "rgb24", path], ct).ConfigureAwait(false);
            if (new FileInfo(path).Length != 64 * 64 * 3) throw new ToolException("The color sample has an invalid size.");
            var palette = ColorPalette.Extract(await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false), context.Int("palette_colors", 8));
            var json = new JsonObject { ["schema"] = "ctxdrop.palette/1", ["sample_width"] = 64, ["sample_height"] = 64,
                ["colors"] = new JsonArray([.. palette.Select(p => (JsonNode)new JsonObject { ["hex"] = p.Hex, ["samples"] = p.Samples, ["share"] = p.Share })]) };
            await WriteText(context.NewSuffixed("_colors", ".json"), json.ToJsonString(Automation.Json), ct).ConfigureAwait(false);
        }
        finally { ContextObjects.DeleteContextStaging(scratch); }
    }

    public static async Task ImagePhotoFacts(JobContext context, CancellationToken ct)
    {
        JsonObject facts;
#if !CTXDROP_PORTABLE
        facts = new JsonObject();
        // The existing metadata adapter filters out GPS, maker notes, serials and orientation.
        foreach (var property in PhotoInfo.Read(context.Item.Path, context.Tools.Ffmpeg))
        {
            string? key = property.Id switch { 0x010F => "make", 0x0110 => "model", 0xA434 => "lens_model", 0x9003 => "date_time_original", _ => null };
            if (key is not null && property.Type == 2 && property.Value is { Length: <= 512 } value)
                facts[key] = Encoding.UTF8.GetString(value).TrimEnd('\0');
        }
        if (facts.Count == 0 && FfmpegLocator.FindProbe(context.Settings, context.Tools.Ffmpeg) is { } probe)
            facts = await ImageUtilityOperations.PhotoFactsAsync(probe, context.Item.Path, ct).ConfigureAwait(false);
#else
        facts = await ImageUtilityOperations.PhotoFactsAsync(UtilityProbe(context), context.Item.Path, ct).ConfigureAwait(false);
#endif
        if (facts.Count == 0) { context.Skip("No supported camera, lens or date details were found."); return; }
        await WriteText(context.NewSuffixed("_photo", ".json"), facts.ToJsonString(Automation.Json), ct).ConfigureAwait(false);
    }

    static string NewImageScratch()
    {
        string path = Path.Combine(AppPaths.TempDir, "image-utility-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
