namespace CtxDrop.Core;

public static partial class ActionRegistry
{
    static void AddContextUtilities(List<DropAction> actions)
    {
        actions.Add(new DropAction
        {
            Id = "context.bundle", Title = "Extract a context bundle…", Detail = "Cited files, profiles, outlines and optional local media analysis",
            Section = Sections.File, Mode = ActionMode.Batch, Accepts = i => i.Readable && ContextObjects.Supports(i),
            Run = Handlers.ExtractContextBundle,
            Params = [new("recurse_archives", "Read files inside archives", ParamKind.Bool, "false"),
                new("speech", "Transcribe speech with local whisper.cpp", ParamKind.Bool, "false"),
                new("model", "Local whisper model path", ParamKind.Text, "", Optional: true),
                new("language", "Speech language", ParamKind.Text, "en"),
                new("silence", "Find silence segments", ParamKind.Bool, "false"),
                new("video_frames", "Analyze scene key frames", ParamKind.Bool, "false"),
                new("frame_ocr", "Read text in key frames", ParamKind.Bool, "false")],
            PlannedOutput = (i, _) => PlannedName.FromSuffix(i, "_bundle", ".json"),
        });
    }
}

internal static partial class Handlers
{
    public static async Task ExtractContextBundle(JobContext c, CancellationToken ct)
    {
        var keys = new[] { "recurse_archives", "speech", "model", "language", "silence", "video_frames", "frame_ocr" };
        var options = ContextRequests.Options(keys.ToDictionary(k => k, k => c.Str(k) is { Length: > 0 } value ? value : k == "language" ? "en" : k == "model" ? "" : "false"));
        var bundle = await ContextBundleOperations.CreateAsync(c.Items.Select(i => i.Path).ToArray(), c.Settings, options, ct).ConfigureAwait(false);
        if ((bool?)bundle["ok"] != true) throw new ToolException("No file in this drop produced a context object.");
        var output = c.NewSuffixed("_bundle", ".json");
        await File.WriteAllTextAsync(output.TempPath, bundle.ToJsonString(Automation.Json), ct).ConfigureAwait(false);
        c.Message = "Context bundle saved. Search it with the context search command or MCP tool.";
    }
}
