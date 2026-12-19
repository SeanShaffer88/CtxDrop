namespace CtxDrop.Core;

public static partial class ActionRegistry
{
    static void AddContextUtilities(List<DropAction> actions)
    {
        const string parquetId = "data.parquet.inspect";
        const string parquetTitle = "Inspect Parquet schema and row counts";
        actions.Add(new DropAction
        {
            Id = parquetId, Title = parquetTitle, Detail = "Save footer metadata as JSON without reading the table data.",
            Section = Sections.Text, Accepts = ParquetInspection.Accepts, MenuPath = ["inspect"],
            Run = Handlers.InspectParquet,
            PlannedOutput = (i, _) => PlannedName.FromSuffix(i, "_parquet_metadata", ".json"),
            Descriptor = new(parquetId, parquetTitle, Sections.Text, "text", [".parquet"],
                Capability.None, ActionKind.Native, NativeHandlerId: parquetId),
        });
        actions.Add(new DropAction
        {
            Id = VideoFrameText.ActionId, Title = "Read text from one video frame",
            Detail = "Save English OCR from the first frame at or after the chosen time in a local MP4 (up to 256 MiB).",
            Section = Sections.Video, Accepts = VideoFrameText.Accepts, MenuPath = ["extract"],
            Selection = items => items.Count == 1 ? null : "Select one supported MP4.",
            SelectionNote = "one supported MP4",
            NeedsFfmpeg = _ => true, RequiredCapability = Capability.Tesseract,
            Params = [new(VideoFrameText.TimestampKey, "Timestamp in seconds", ParamKind.Text, "",
                Hint: "Enter 0–3600 seconds with up to three decimal places, for example 12.5.")],
            Run = Handlers.ExtractOneVideoFrameText,
            Descriptor = new(VideoFrameText.ActionId, "Read text from one video frame", Sections.Video, "media", [".mp4"],
                Capability.Tesseract, ActionKind.Native, NativeHandlerId: VideoFrameText.ActionId),
            PlannedOutput = (i, p) => p.TryGetValue(VideoFrameText.TimestampKey, out string? time) &&
                VideoFrameText.TryTimestamp(time, out _) ? PlannedName.FromSuffix(i, VideoFrameText.Suffix, ".txt") : null,
        });
        actions.Add(new DropAction
        {
            Id="doc.pdf.context.formvalues",Title="Extract context with visible form values (JSON)",Detail="Explicitly includes supported visible answers; excludes private and hidden fields",
            Section=Sections.Document,Accepts=i=>i.Readable&&i.Kind==FileKind.Document&&i.Format=="pdf",MenuPath=["extract","context"],
            Run=Handlers.ExtractPdfContextFormValues,PlannedOutput=(i,_)=>PlannedName.FromSuffix(i,"_context_form_values",".json"),
        });
        actions.Add(new DropAction
        {
            Id = "context.bundle", Title = "Extract a context bundle…", Detail = "Cited files, profiles, outlines and optional local media analysis",
            Section = Sections.File, Mode = ActionMode.Batch, Accepts = i => i.Readable && ContextObjects.Supports(i),
            Run = Handlers.ExtractContextBundle,
            MenuPath = ["extract", "context"],
            Params = [new("recurse_archives", "Read files inside archives", ParamKind.Bool, "false"),
                new("speech", "Transcribe speech with local whisper.cpp", ParamKind.Bool, "false"),
                new("model", "Local whisper model path", ParamKind.Text, "", Optional: true),
                new("language", "Speech language", ParamKind.Text, "en"),
                new("silence", "Find silence segments", ParamKind.Bool, "false"),
                new("video_frames", "Analyze scene key frames", ParamKind.Bool, "false"),
                new("frame_ocr", "Read text in key frames", ParamKind.Bool, "false")],
            PlannedOutput = (i, _) => PlannedName.FromSuffix(i, "_bundle", ".json"),
        });
        actions.Add(new DropAction
        {
            Id = "context.bundle.search", Title = "Search context bundle…", Detail = "Literal terms, cited snippets and source locations",
            Section = Sections.File, Accepts = i => i.Readable && i.IsContextBundle, Run = Handlers.SearchContextBundle,
            MenuPath = ["extract", "context"],
            Params = [new("query", "Literal search query", ParamKind.Text, ""), new("limit", "Maximum search results", ParamKind.Int, "20", 1, 100)],
            PlannedOutput = (i, _) => PlannedName.FromSuffix(i, "_search", ".json"),
        });
        actions.Add(new DropAction
        {
            Id = "context.bundle.schema", Title = "Export context schema…", Detail = "Cited deterministic fields; reasoning stays explicit",
            Section = Sections.File, Accepts = i => i.Readable && i.IsContextBundle, Run = Handlers.ExportContextSchema,
            MenuPath = ["extract", "context"],
            Params = [new("schema_name", "Output schema", ParamKind.Choice, "Contacts", Choices: CtxDrop.Domain.ContextBundles.SchemaNames)],
            PlannedOutput = (i, _) => PlannedName.FromSuffix(i, "_schema", ".json"),
        });
    }
}

internal static partial class Handlers
{
    public static async Task ExtractOneVideoFrameText(JobContext c, CancellationToken ct)
    {
        var tesseract = ToolResolver.Resolve(Capability.Tesseract, c.Settings)
            ?? throw new ToolException("Frame OCR needs Tesseract with English language data.");
        var text = await VideoFrameText.ReadAsync(c.Item.Path, c.Str(VideoFrameText.TimestampKey), c.FfmpegExe, tesseract, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        var output = c.NewSuffixed(VideoFrameText.Suffix, ".txt");
        await using var file = new FileStream(output.TempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true);
        await file.WriteAsync(System.Text.Encoding.UTF8.GetBytes(text), ct).ConfigureAwait(false);
    }

    public static async Task InspectParquet(JobContext c, CancellationToken ct)
    {
        var metadata = await ParquetInspection.ReadAsync(c.Item, ct).ConfigureAwait(false);
        await SaveContextResult(c, metadata, "_parquet_metadata", ct).ConfigureAwait(false);
    }

    public static async Task ExtractPdfContextFormValues(JobContext c,CancellationToken ct)
    {
        var result=await ContextObjects.ExtractAsync(c.Item,c.Settings,new ContextExtractionOptions{IncludePdfFormValues=true},ct).ConfigureAwait(false);
        var json=ContextObjects.ToJson(result);ContextBundleOperations.ValidateEncodedSize(json,64L*1024*1024);
        await File.WriteAllTextAsync(c.NewSuffixed("_context_form_values",".json").TempPath,json.ToJsonString(Automation.Json)+"\n",ct).ConfigureAwait(false);
    }    public static async Task SearchContextBundle(JobContext c, CancellationToken ct)
    {
        var result = await ContextRequests.SearchAsync(c.Item.Path, c.Str("query"), c.Int("limit", 20), ct).ConfigureAwait(false);
        await SaveContextResult(c, result, "_search", ct).ConfigureAwait(false);
    }
    public static async Task ExportContextSchema(JobContext c, CancellationToken ct)
    {
        var result = await ContextRequests.SchemaAsync(c.Str("schema_name"), c.Item.Path, ct).ConfigureAwait(false);
        await SaveContextResult(c, result, "_schema", ct).ConfigureAwait(false);
    }
    static async Task SaveContextResult(JobContext c, System.Text.Json.Nodes.JsonObject result, string suffix, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ContextBundleOperations.ValidateEncodedSize(result, 64L * 1024 * 1024);
        await File.WriteAllTextAsync(c.NewSuffixed(suffix, ".json").TempPath, result.ToJsonString(Automation.Json), ct).ConfigureAwait(false);
    }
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
