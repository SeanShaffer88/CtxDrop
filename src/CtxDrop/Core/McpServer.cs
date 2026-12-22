using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CtxDrop.Core;

/// <summary>
/// Model Context Protocol server over stdio (newline-delimited JSON-RPC 2.0), started with
/// <c>CtxDrop.exe mcp</c>. Works with any MCP client: Claude Code, Claude Desktop, Codex, ChatGPT
/// desktop, Cursor, VS Code… Tools map one-to-one onto <see cref="Automation"/>.
/// stdout carries only protocol messages; diagnostics go to the log file.
/// </summary>
public static class McpServer
{
    public static readonly string[] SupportedProtocolVersions = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];
    public static readonly string[] ModernProtocolVersions = ["2026-07-28"];
    const string ProtocolKey = "io.modelcontextprotocol/protocolVersion";
    const string CapabilitiesKey = "io.modelcontextprotocol/clientCapabilities";
    const string ServerInfoKey = "io.modelcontextprotocol/serverInfo";
    static readonly string[] ModernMetadataKeys = [ProtocolKey, CapabilitiesKey, "io.modelcontextprotocol/clientInfo",
        "io.modelcontextprotocol/logLevel", ServerInfoKey, "io.modelcontextprotocol/subscriptionId"];

    const string Instructions =
        "CtxDrop runs quick file conversions on the user's local computer: video to GIF/MP4/WebM, audio extraction and conversion, " +
        "image convert/resize/compress/strip metadata/rotate/.ico, images to PDF, documents (Word, Excel, PowerPoint, " +
        "OpenDocument, RTF, HTML) to PDF and between formats, subtitles (SRT/VTT), JSON format/minify, CSV/JSON, " +
        "text encoding and line endings, SHA-256 hashes, zip and unzip. " +
        "Pass absolute local paths. Call ctxdrop_list_actions with the files first to see which action ids apply and their parameters, " +
        "then ctxdrop_run_action. Saved chains (ctxdrop_list_chains) run several actions in order on the same files; run one with ctxdrop_run_chain. " +
        "CtxDrop writes the outputs next to the inputs (or into output_dir) and never writes over a file that exists; " +
        "the result lists every created path. Video, audio, WebP and HEIC work needs FFmpeg: check ctxdrop_ffmpeg_status and, " +
        "only if the user agrees to a ~114 MB download, call ctxdrop_install_ffmpeg. Document conversions need LibreOffice, " +
        "which CtxDrop never installs: check ctxdrop_libreoffice_status and tell the user how to install it if it is missing.";

    public static Task RunAsync(Stream input, Stream output, Settings settings, CancellationToken ct) =>
        RunAsync(input, output, settings, ct, (method, args, current, token) => HandleCoreAsync(method, args, current, token));

    /// <summary>Serve the opt-in policy without loading settings, packs or optional tools.</summary>
    public static Task RunRestrictedAsync(Stream input, Stream output, McpAccessPolicy policy, CancellationToken ct) =>
        RunAsync(input, output, new Settings { LoadFailed = true }, ct,
            (method, args, settings, token) => HandleCoreAsync(method, args, settings, token, policy), suppressLogging: true);

    internal static async Task RunAsync(Stream input, Stream output, Settings settings, CancellationToken ct,
        Func<string, JsonObject, Settings, CancellationToken, Task<JsonObject>> handler, bool suppressLogging = false)
    {
        using var reader = new StreamReader(input, new UTF8Encoding(false), true, 1024, leaveOpen: true);
        using var writeGate = new SemaphoreSlim(1, 1);
        var inflight = new ConcurrentDictionary<string, CancellationTokenSource>();
        var tasks = new List<Task>();
        int legacyInitialized = 0;
        if (!suppressLogging) Log.Info("MCP server started");

        async Task Send(JsonObject msg)
        {
            var bytes = Encoding.UTF8.GetBytes(msg.ToJsonString(Automation.Json) + "\n");
            await writeGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            try
            {
                await output.WriteAsync(bytes, CancellationToken.None).ConfigureAwait(false);
                await output.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (IOException) { /* client went away */ }
            finally { writeGate.Release(); }
        }

        while (!ct.IsCancellationRequested)
        {
            string? line;
            try { line = await reader.ReadLineAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            if (line is null) break; // stdin closed: the client is done
            if (string.IsNullOrWhiteSpace(line)) continue;

            JsonNode? node;
            try { node = JsonNode.Parse(line); }
            catch (JsonException)
            {
                await Send(ErrorResponse(null, -32700, "Parse error")).ConfigureAwait(false);
                continue;
            }
            if (node is JsonArray batch)
            {
                foreach (var m in batch) if (m is JsonObject o) tasks.Add(Dispatch(o));
                continue;
            }
            if (node is JsonObject msg) tasks.Add(Dispatch(msg));
            else await Send(ErrorResponse(null, -32600, "Invalid request")).ConfigureAwait(false);
            tasks.RemoveAll(t => t.IsCompleted);
        }

        // stdin closed: let requests already received finish and answer (a client may write and close at once).
        if (ct.IsCancellationRequested) foreach (var cts in inflight.Values) cts.Cancel();
        try { await Task.WhenAll(tasks).ConfigureAwait(false); }
        catch (Exception ex) { if (!suppressLogging) Log.Error("MCP shutdown", ex); }
        if (!suppressLogging) Log.Info("MCP server stopped");

        async Task Dispatch(JsonObject msg)
        {
            var id = msg["id"]?.DeepClone();
            var method = (string?)msg["method"];
            var prms = msg["params"] as JsonObject ?? [];
            if (method is null) return; // a response to something we never send
            if (id is null)
            {
                if (method == "notifications/cancelled" && prms["requestId"] is { } rid
                    && inflight.TryRemove(rid.ToJsonString(), out var c)) c.Cancel();
                return;
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var key = id.ToJsonString();
            inflight[key] = cts;
            try
            {
                bool modern = ValidateProtocol(prms, Volatile.Read(ref legacyInitialized) != 0 || method == "initialize", method == "server/discover");
                if (modern && method == "initialize") throw new McpError(-32601, "Modern requests do not use initialize. Call server/discover or a tool directly.");
                var result = await handler(method, prms, settings, cts.Token).ConfigureAwait(false);
                if (method == "initialize" && !modern) Interlocked.Exchange(ref legacyInitialized, 1);
                if (modern) CompleteModernResult(result);
                if (!cts.IsCancellationRequested)
                    await Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result }).ConfigureAwait(false);
            }
            catch (McpError e)
            {
                if (!cts.IsCancellationRequested) await Send(ErrorResponse(id, e.Code, e.Message, e.Details)).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { /* Cancellation is acknowledged by silence, not an internal error. */ }
            catch (Exception ex)
            {
                if (!suppressLogging) Log.Error($"MCP {method}", ex);
                await Send(ErrorResponse(id, -32603, suppressLogging ? "Restricted MCP request failed." : ex.Message)).ConfigureAwait(false);
            }
            finally { inflight.TryRemove(key, out _); }
        }
    }

    sealed class McpError(int code, string message, JsonNode? details = null) : Exception(message)
    { public int Code { get; } = code; public JsonNode? Details { get; } = details; }

    static JsonObject ErrorResponse(JsonNode? id, int code, string message, JsonNode? details = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };
        if (details is not null) error["data"] = details.DeepClone();
        return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = error };
    }

    /// <summary>Handles one request; returns the JSON-RPC result. Public for tests.</summary>
    public static async Task<JsonObject> HandleAsync(string method, JsonObject prms, Settings settings, CancellationToken ct)
    {
        // Preserve the standalone legacy API. Only the stdio loop owns initialization state.
        bool modern = ValidateProtocol(prms, legacyAllowed: true, requireModern: method == "server/discover");
        if (modern && method == "initialize") throw new McpError(-32601, "Modern requests do not use initialize. Call server/discover or a tool directly.");
        var result = await HandleCoreAsync(method, prms, settings, ct).ConfigureAwait(false);
        if (modern) CompleteModernResult(result);
        return result;
    }

    static bool ValidateProtocol(JsonObject prms, bool legacyAllowed, bool requireModern = false)
    {
        bool hasMetadata = prms.TryGetPropertyValue("_meta", out var raw);
        if (hasMetadata && raw is not JsonObject) throw new McpError(-32602, "'_meta' must be an object.");
        var metadata = raw as JsonObject;
        bool modern = metadata is not null && ModernMetadataKeys.Any(metadata.ContainsKey);
        if (!modern && legacyAllowed && !requireModern) return false;
        if (metadata?[ProtocolKey] is not JsonValue versionValue || !versionValue.TryGetValue<string>(out var version)
            || metadata[CapabilitiesKey] is not JsonObject)
            throw new McpError(-32602, "Every modern request needs a string protocolVersion and object clientCapabilities in params._meta.");
        if (!ModernProtocolVersions.Contains(version, StringComparer.Ordinal))
            throw new McpError(-32022, "Unsupported protocol version", new JsonObject
            { ["supported"] = Versions(), ["requested"] = version });
        if (metadata.TryGetPropertyValue("io.modelcontextprotocol/clientInfo", out var info) && info is not JsonObject)
            throw new McpError(-32602, "Modern clientInfo must be an object when supplied.");
        return true;
    }
    static JsonArray Versions() => new([.. ModernProtocolVersions.Concat(SupportedProtocolVersions).Select(version => (JsonNode?)JsonValue.Create(version))]);
    static JsonObject Identity() => new() { ["name"] = "ctxdrop", ["title"] = "CtxDrop", ["version"] = Automation.Version };
    static JsonObject Capabilities() => new() { ["tools"] = new JsonObject { ["listChanged"] = false } };
    static void CompleteModernResult(JsonObject result)
    {
        result["resultType"] = "complete";
        var metadata = result["_meta"] as JsonObject;
        if (metadata is null) result["_meta"] = metadata = new JsonObject();
        metadata[ServerInfoKey] = Identity();
    }

    static async Task<JsonObject> HandleCoreAsync(string method, JsonObject prms, Settings settings, CancellationToken ct, McpAccessPolicy? policy = null)
    {
        string instructions = policy is null ? Instructions :
            "Restricted MCP mode: only named output schemas, bounded existing bundle search/projection, and explicit local text/code snapshots are enabled. " +
            "Only startup allowed roots apply. No folder expansion, actions, packs, chains, downloads, optional engines or settings reload. " +
            "File reads require ordinary folders on fixed local Windows NTFS; drive roots and links are unsupported. This is not an OS sandbox. Review private text before sharing.";
        switch (method)
        {
            case "server/discover":
                return new JsonObject { ["supportedVersions"] = Versions(), ["capabilities"] = Capabilities(), ["instructions"] = instructions,
                    ["ttlMs"] = 0, ["cacheScope"] = "private",
                    ["resultType"] = "complete", ["_meta"] = new JsonObject { [ServerInfoKey] = Identity() } };
            case "initialize":
            {
                var asked = (string?)prms["protocolVersion"];
                var version = asked != null && SupportedProtocolVersions.Contains(asked) ? asked : SupportedProtocolVersions[0];
                return new JsonObject
                {
                    ["protocolVersion"] = version,
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                    ["serverInfo"] = new JsonObject { ["name"] = "ctxdrop", ["title"] = "CtxDrop", ["version"] = Automation.Version },
                    ["instructions"] = instructions,
                };
            }
            case "ping":
                return [];
            case "tools/list":
                var tools = ToolList();
                if (policy is not null)
                {
                    tools = new JsonArray(tools.Where(tool => McpAccessPolicy.QualifiedTools.Contains((string?)tool?["name"], StringComparer.Ordinal)).Select(tool => tool!.DeepClone()).ToArray());
                    foreach (var tool in tools)
                        tool!["description"] = instructions;
                }
                return new JsonObject { ["tools"] = tools };
            case "tools/call":
                if (policy is not null)
                {
                    try { return ToolResult(await policy.CallAsync((string?)prms["name"] ?? "", prms["arguments"] as JsonObject ?? [], ct).ConfigureAwait(false), false); }
                    catch (AutomationException ex) { return ToolResult(Automation.Error(ex.Code, ex.Message), true); }
                    catch (OperationCanceledException) { throw; }
                    catch { return ToolResult(Automation.Error("bad_arguments", "Invalid restricted context arguments."), true); }
                }
                return await CallToolAsync((string?)prms["name"] ?? "", prms["arguments"] as JsonObject ?? [], settings, ct).ConfigureAwait(false);
            case "resources/list":
                return new JsonObject { ["resources"] = new JsonArray() };
            case "prompts/list":
                return new JsonObject { ["prompts"] = new JsonArray() };
            default:
                throw new McpError(-32601, $"Method not found: {method}");
        }
    }

    static async Task<JsonObject> CallToolAsync(string name, JsonObject args, Settings settings, CancellationToken ct)
    {
        // Re-read disk settings without initializing a config file, so discovery and
        // planning are non-writing even on first launch. Runs use scoped overrides.
        // When the caller explicitly marks settings as in-memory only, use them as given.
        var s = settings;
        if (!settings.LoadFailed)
        {
            var (fresh, _) = SettingsStore.LoadReadOnly();
            if (!fresh.LoadFailed) s = fresh;
        }
        try
        {
            JsonObject result = name switch
            {
                "ctxdrop_list_actions" => Automation.ListActions(Paths(args, required: false), s, ct),
                "ctxdrop_detect_files" => Automation.Detect(Paths(args, required: true), s),
                "ctxdrop_plan_action" => Automation.Plan(new Automation.RunRequest(
                        (string?)args["action"] ?? throw new AutomationException("bad_arguments", "'action' must have a value.", Automation.ExitUsage),
                        Paths(args, required: true), Params(args), (string?)args["output_dir"]) { SkipExisting = SkipExistingRequested(args) }, s, ct),
                "ctxdrop_run_action" => await Automation.RunAsync(new Automation.RunRequest(
                        (string?)args["action"] ?? throw new AutomationException("bad_arguments", "'action' must have a value.", Automation.ExitUsage),
                        Paths(args, required: true), Params(args), (string?)args["output_dir"])
                        { IncludeOutputManifest = OutputManifestRequested(args), SkipExisting = SkipExistingRequested(args) },
                        s, null, ct).ConfigureAwait(false),
                "ctxdrop_extract_context" => await Automation.ExtractContextAsync(Paths(args, required: true), s, Params(args).Count==0?null:ContextRequests.Options(Params(args)),ct).ConfigureAwait(false),
                "ctxdrop_bundle_context" => await ContextBundleOperations.CreateAsync(Paths(args, required: true), s, ContextRequests.Options(Params(args)), ct).ConfigureAwait(false),
                "ctxdrop_search_context" => await ContextRequests.SearchAsync((string?)args["bundle_path"] ?? "", (string?)args["query"] ?? "", 20, ct).ConfigureAwait(false),
                "ctxdrop_context_schema" => await ContextRequests.SchemaAsync((string?)args["name"] ?? "", (string?)args["bundle_path"], ct).ConfigureAwait(false),
                "ctxdrop_list_chains" => Automation.ListChains(s),
                "ctxdrop_run_chain" => await Automation.RunChainAsync(
                        (string?)args["name"] ?? throw new AutomationException("bad_arguments", "'name' must have a value.", Automation.ExitUsage),
                        Paths(args, required: true), (string?)args["output_dir"], s, null, ct).ConfigureAwait(false),
                "ctxdrop_ffmpeg_status" => Automation.FfmpegStatus(s),
                "ctxdrop_libreoffice_status" => Automation.OfficeStatus(s),
                "ctxdrop_list_backups" => Automation.BackupsList(s),
                "ctxdrop_undo_backup" => Automation.BackupRestore(s, (string?)args["id"] ?? "latest"),
                "ctxdrop_delete_backup" => Automation.BackupDelete(s,
                    (string?)args["id"] ?? throw new AutomationException("bad_arguments", "'id' must have a value.", Automation.ExitUsage)),
                "ctxdrop_install_ffmpeg" => await InstallFfmpeg(s, ct).ConfigureAwait(false),
                _ => throw new McpError(-32602, $"Unknown tool: {name}"),
            };
            bool isError = result["ok"] is JsonValue ok && ok.GetValue<bool>() == false;
            return ToolResult(result, isError);
        }
        catch (AutomationException ex)
        {
            return ToolResult(Automation.Error(ex.Code, ex.Message), true);
        }
        catch (Exception ex) when (ex is ToolException or IOException or UnauthorizedAccessException or HttpRequestException)
        {
            return ToolResult(Automation.Error("failed", ex.Message), true);
        }
    }

    static async Task<JsonObject> InstallFfmpeg(Settings s, CancellationToken ct)
    {
        if (FfmpegLocator.Find(s) is { } existing && FfmpegLocator.FindProbe(s, existing) is not null)
            return new JsonObject { ["ok"] = true, ["path"] = existing, ["downloaded"] = false };
        var path = await FfmpegInstaller.InstallAsync(FfmpegInstaller.Pinned, null, ct).ConfigureAwait(false);
        return new JsonObject { ["ok"] = true, ["path"] = path, ["downloaded"] = true, ["version"] = FfmpegInstaller.Pinned.Version };
    }

    static JsonObject ToolResult(JsonObject structured, bool isError) => new()
    {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = structured.ToJsonString(Automation.Json) }),
        ["structuredContent"] = structured,
        ["isError"] = isError,
    };

    static bool SkipExistingRequested(JsonObject args)
    {
        if (!args.TryGetPropertyValue("skip_existing", out var node)) return false;
        if (node is JsonValue value && value.TryGetValue<bool>(out var enabled)) return enabled;
        throw new AutomationException("bad_arguments", "'skip_existing' must be a boolean.", Automation.ExitUsage);
    }

    static bool OutputManifestRequested(JsonObject args)
    {
        if (!args.TryGetPropertyValue("include_output_manifest", out var node)) return false;
        if (node is JsonValue value && value.TryGetValue<bool>(out var option)) return option;
        throw new AutomationException("bad_arguments", "'include_output_manifest' must be a boolean.", Automation.ExitUsage);
    }

    static List<string> Paths(JsonObject args, bool required)
    {
        var list = new List<string>();
        switch (args["paths"])
        {
            case JsonArray arr:
                foreach (var p in arr) if (p is JsonValue v && v.TryGetValue<string>(out var str) && str.Length > 0) list.Add(str);
                break;
            case JsonValue single when single.TryGetValue<string>(out var one) && one.Length > 0:
                list.Add(one);
                break;
        }
        if (required && list.Count == 0) throw new AutomationException("bad_arguments", "'paths' must have a minimum of one absolute file or folder path.", Automation.ExitUsage);
        foreach (var p in list)
            if (!Path.IsPathFullyQualified(p))
                throw new AutomationException("bad_arguments", $"Use absolute paths. This path is not absolute: '{p}'.", Automation.ExitUsage);
        return list;
    }

    static Dictionary<string, string> Params(JsonObject args)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (args["params"] is JsonObject o)
            foreach (var (k, v) in o)
                d[k] = v switch
                {
                    null => "",
                    JsonValue jv when jv.TryGetValue<string>(out var str) => str,
                    JsonValue jv when jv.TryGetValue<bool>(out var b) => b ? "true" : "false",
                    _ => v.ToJsonString(),
                };
        return d;
    }

    static JsonArray ToolList()
    {
        JsonObject PathsSchema(string desc) => new()
        {
            ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = desc,
        };
        JsonObject Tool(string name, string title, string description, JsonObject properties, string[] required, bool readOnly, bool openWorld = false, bool destructive = false) => new()
        {
            ["name"] = name,
            ["title"] = title,
            ["description"] = description,
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = properties,
                ["required"] = Automation.Strings(required),
                ["additionalProperties"] = false,
            },
            ["annotations"] = new JsonObject
            {
                ["title"] = title,
                ["readOnlyHint"] = readOnly,
                ["destructiveHint"] = destructive,
                ["idempotentHint"] = readOnly,
                ["openWorldHint"] = openWorld,
            },
        };

        return
        [
            Tool("ctxdrop_list_actions", "List CtxDrop actions",
                "Lists the actions CtxDrop can run, with ids, parameters (type, default, range) and whether FFmpeg or LibreOffice is needed. " +
                "Pass paths to get only the actions that apply to those files.",
                new JsonObject { ["paths"] = PathsSchema("Optional absolute file or folder paths.") }, [], readOnly: true),
            Tool("ctxdrop_detect_files", "Detect file types",
                "Identifies each file's kind (video, image, audio, archive, text, document, other) and format from its content (magic bytes), not just its extension. Folders are expanded.",
                new JsonObject { ["paths"] = PathsSchema("Absolute file or folder paths.") }, ["paths"], readOnly: true),
            Tool("ctxdrop_plan_action", "Preview a CtxDrop action",
                "Read-only dry run: validates selection and parameters, shows accepted and skipped inputs, and estimates output names and likely conflicts where available. No action runs and no files or folders are created. Availability and names can change by run time.",
                new JsonObject
                {
                    ["action"] = new JsonObject { ["type"] = "string", ["description"] = "Action id from ctxdrop_list_actions." },
                    ["paths"] = PathsSchema("Absolute file or folder paths to check."),
                    ["params"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["description"] = "Optional parameters (see the action's params).",
                        ["additionalProperties"] = new JsonObject { ["type"] = new JsonArray("string", "number", "boolean") },
                    },
                    ["skip_existing"] = new JsonObject { ["type"] = "boolean", ["description"] = "Skip an occupied preferred output name instead of keeping both. Limited to TXT conversions (Markdown, RTF, Word, HTML, PDF). Default false." },
                    ["output_dir"] = new JsonObject { ["type"] = "string", ["description"] = "Optional absolute output folder. Not created by the plan." },
                }, ["action", "paths"], readOnly: true),
            Tool("ctxdrop_run_action", "Run a CtxDrop action",
                "Runs one action (id from ctxdrop_list_actions) on the files and returns every output path. Never overwrites: collisions get _2, _3… " +
                "Per-file actions run once per file; batch actions (zip, hash) run once for all. Hash results come back in 'text'.",
                new JsonObject
                {
                    ["action"] = new JsonObject { ["type"] = "string", ["description"] = "Action id, e.g. video.gif, image.webp, audio.mp3, file.zip." },
                    ["paths"] = PathsSchema("Absolute file or folder paths to process."),
                    ["params"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["description"] = "Optional parameter values by key (see the action's params). Times accept seconds or m:ss.",
                        ["additionalProperties"] = new JsonObject { ["type"] = new JsonArray("string", "number", "boolean") },
                    },
                    ["skip_existing"] = new JsonObject { ["type"] = "boolean", ["description"] = "Skip an occupied preferred output name instead of keeping both. Limited to TXT conversions (Markdown, RTF, Word, HTML, PDF). Default false." },
                    ["output_dir"] = new JsonObject { ["type"] = "string", ["description"] = "Optional absolute folder for the outputs (created if missing). Default: beside each input." },
                    ["include_output_manifest"] = new JsonObject
                    {
                        ["type"] = "boolean", ["default"] = false,
                        ["description"] = "Return measured output hashes when available. Does not write a sidecar or include hashes for failed jobs.",
                    },
                }, ["action", "paths"], readOnly: false),
            Tool("ctxdrop_extract_context", "Extract context objects",
                "Reads each file into a context object (schema ctxdrop.context/1): the file's SHA-256 id, format and kind, and a list of chunks. " +
                "This is not a redaction tool. The result can include private text. Review it before sharing. " +
                "Each chunk has a type (heading, paragraph, list, table, code, notes, comment, change, details, entry), its text and a location (line range, paragraph, table row, CSV row range, PDF page, slide, sheet and cell range, pixel box in an image, or archive path), so an answer can cite it. " +
                "Supported: text and code files, Markdown, CSV/TSV, Word .docx (with comments and tracked changes), PowerPoint .pptx, Excel .xlsx, OpenDocument .odt/.ods/.odp, PDF (needs Poppler; pages with no text layer are read with Tesseract OCR when it is installed), images (size, photo details and OCR text with Tesseract) ZIP, 7z, RAR and TAR archives (.tar.gz, .tar.bz2, .tar.xz), subtitle files (.srt, .vtt) and audio and video (needs FFmpeg with ffprobe: length, streams, tags, chapters and text subtitle tracks, cited by time; no transcript). Local parsers only; the same file always gives the same object. Folders are expanded. Form dictionary values are excluded unless params.pdf_form_values is explicitly true; private and hidden fields stay excluded.",
                new JsonObject { ["paths"] = PathsSchema("Absolute file or folder paths."),["params"]=new JsonObject{["type"]="object",["properties"]=new JsonObject{["pdf_form_values"]=new JsonObject{["type"]="boolean",["default"]=false}},["additionalProperties"]=false} }, ["paths"], readOnly: true),
            Tool("ctxdrop_bundle_context", "Build a context bundle",
                "Builds ctxdrop.bundle/1 from local file snapshots. Includes data profiles and heuristic code outlines. " +
                "Optional params speech, silence, video_frames, frame_ocr, recurse_archives and pdf_form_values default to false. Speech needs an explicit local model path and DependencyPaths.whisper. No cloud calls.",
                new JsonObject { ["paths"] = PathsSchema("Absolute file or folder paths."), ["params"] = new JsonObject { ["type"] = "object",
                    ["additionalProperties"] = new JsonObject { ["type"] = new JsonArray("string", "number", "boolean") } } }, ["paths"], readOnly: true),
            Tool("ctxdrop_search_context", "Search a context bundle",
                "Searches a local ctxdrop.bundle/1 JSON file using literal terms. Returns stable file and chunk citations and bounded snippets.",
                new JsonObject { ["bundle_path"] = new JsonObject { ["type"] = "string" }, ["query"] = new JsonObject { ["type"] = "string", ["maxLength"] = 1000 } },
                ["bundle_path", "query"], readOnly: true),
            Tool("ctxdrop_context_schema", "Read or fill a context output schema",
                "Returns Contacts, Action items, Line items or Risks JSON Schema. With bundle_path, fills only literal emails, URLs and source table/form values; reasoning fields remain empty.",
                new JsonObject { ["name"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("Contacts", "Action items", "Line items", "Risks") },
                    ["bundle_path"] = new JsonObject { ["type"] = "string" } }, ["name"], readOnly: true),
            Tool("ctxdrop_ffmpeg_status", "FFmpeg status",
                "Reports whether FFmpeg is available (needed for video, audio, WebP and HEIC work) and which build ctxdrop_install_ffmpeg would download.",
                [], [], readOnly: true),
            Tool("ctxdrop_libreoffice_status", "LibreOffice status",
                "Reports whether LibreOffice is installed (needed for document conversions) and how the user can install it.",
                [], [], readOnly: true),
            Tool("ctxdrop_list_backups", "List undo backups",
                "Lists the undo backup batches: every run that created files recorded one. Shows the batch id, time, action, status, file counts and size, plus the plain folder they live in.",
                [], [], readOnly: true),
            Tool("ctxdrop_undo_backup", "Undo a run",
                "Undoes one backup batch: restores any backed-up originals and removes the files the run made — but only while those files are still exactly as the run left them; a file the user changed since is left in place and the report says so. " +
                "Pass a batch id (or a unique prefix) from ctxdrop_list_backups; omit it to undo the latest completed run. Ask the user before calling this.",
                new JsonObject { ["id"] = new JsonObject { ["type"] = "string", ["description"] = "Batch id, a unique prefix, or 'latest'. Default: latest." } },
                [], readOnly: false, destructive: true),
            Tool("ctxdrop_delete_backup", "Delete an undo backup",
                "Deletes one backup batch, which frees its space. After that, nobody can undo that run. Ask the user before calling this.",
                new JsonObject { ["id"] = new JsonObject { ["type"] = "string", ["description"] = "Batch id or a unique prefix." } },
                ["id"], readOnly: false, destructive: true),
            Tool("ctxdrop_install_ffmpeg", "Download FFmpeg",
                "Windows-only: downloads the pinned FFmpeg build (~114 MB from github.com/GyanD/codexffmpeg), verifies its SHA-256 and installs ffmpeg.exe in the app's tools directory. " +
                "Linux users should configure existing local FFmpeg and ffprobe paths or install them with their distribution's package manager. " +
                "Ask the user before calling this. Does nothing if FFmpeg is already available.",
                [], [], readOnly: false, openWorld: true),
            Tool("ctxdrop_list_chains", "List CtxDrop chains",
                "Lists the saved action chains: named step lists that run several actions in order on the same files, each step's outputs feeding the next step. " +
                "Shows each chain's name and its steps (action id, title, preset). Run one with ctxdrop_run_chain.",
                [], [], readOnly: true),
            Tool("ctxdrop_run_chain", "Run a CtxDrop chain",
                "Runs a saved chain (name from ctxdrop_list_chains) on the files: its steps run in order as one job with one undo backup, " +
                "and the result lists every created path. If a step fails, the chain stops and the files the earlier steps made are removed. Ask the user before calling this.",
                new JsonObject
                {
                    ["name"] = new JsonObject { ["type"] = "string", ["description"] = "Chain name, e.g. from ctxdrop_list_chains." },
                    ["paths"] = PathsSchema("Absolute file or folder paths to process."),
                    ["output_dir"] = new JsonObject { ["type"] = "string", ["description"] = "Optional absolute folder for the outputs (created if missing). Default: beside each input." },
                }, ["name", "paths"], readOnly: false, destructive: true),
        ];
    }
}
