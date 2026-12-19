using System.Globalization;
using System.Text.Json.Nodes;
using CtxDrop.Domain;

namespace CtxDrop.Core;

/// <summary>Validates the shared CLI, menu and MCP context contract at its public boundary.</summary>
public static class ContextRequests
{
    public static ContextExtractionOptions Options(IReadOnlyDictionary<string, string> values)
    {
        string[] allowed = ["pdf_form_values", "speech", "silence", "video_frames", "frame_ocr", "recurse_archives", "model", "language", "max_frames", "scene_threshold"];
        foreach (var key in values.Keys)
            if (!allowed.Contains(key, StringComparer.OrdinalIgnoreCase)) throw Bad("Unknown context option: " + key);
        bool Flag(string key)
        {
            if (!values.TryGetValue(key, out var value)) return false;
            return bool.TryParse(value, out var result) ? result : throw Bad(key + " must be true or false.");
        }
        var options = new ContextExtractionOptions
        {
            IncludePdfFormValues=Flag("pdf_form_values"), Speech = Flag("speech"), Silence = Flag("silence"), VideoFrames = Flag("video_frames"), FrameOcr = Flag("frame_ocr"), RecurseArchives = Flag("recurse_archives"),
            WhisperModel = values.GetValueOrDefault("model"), Language = values.GetValueOrDefault("language", "en"),
            MaxFrames = values.TryGetValue("max_frames", out var frames) ? int.TryParse(frames, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : throw Bad("max_frames must be a whole number.") : 20,
            SceneThreshold = values.TryGetValue("scene_threshold", out var threshold) ? double.TryParse(threshold, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : throw Bad("scene_threshold must be a number.") : .3,
        };
        try { options.Validate(); } catch (ArgumentException ex) { throw Bad(ex.Message); }
        return options;
    }

    public static async Task<JsonObject> ReadBundleAsync(string path, CancellationToken ct)
    {
        if (!Path.IsPathFullyQualified(path)) throw Bad("Use an absolute bundle file path.");
        var bytes = await TextOps.ReadFileAsync(path, ct).ConfigureAwait(false);
        return ParseBundle(bytes);
    }

    internal static JsonObject ParseBundle(ReadOnlySpan<byte> bytes)
    {
        try
        {
            var value = JsonNode.Parse(bytes, documentOptions: new() { MaxDepth = 64 }) as JsonObject;
            if ((string?)value?["schema"] != ContextBundles.Schema || value?["files"] is not JsonArray) throw Bad("Expected a ctxdrop.bundle/1 file.");
            return value;
        }
        catch (System.Text.Json.JsonException) { throw Bad("The context bundle is not valid JSON."); }
    }

    public static async Task<JsonObject> SearchAsync(string path, string query, int limit, CancellationToken ct)
    {
        try { return ContextBundles.Search(await ReadBundleAsync(path, ct).ConfigureAwait(false), query, limit); }
        catch (ArgumentException ex) { throw Bad(ex.Message); }
    }

    public static async Task<JsonObject> SchemaAsync(string name, string? path, CancellationToken ct)
    {
        try { return path is null ? ContextBundles.OutputSchema(name) : ContextBundles.Project(await ReadBundleAsync(path, ct).ConfigureAwait(false), name); }
        catch (ArgumentException ex) { throw Bad(ex.Message); }
    }

    static AutomationException Bad(string message) => new("bad_arguments", message, Automation.ExitUsage);
}
