using System.Text.Json;
using System.Text.Json.Nodes;

namespace CtxDrop.Core;

/// <summary>A failure the caller can act on; <see cref="Code"/> is a stable snake_case identifier.</summary>
public sealed class AutomationException(string code, string message, int exitCode = 1) : Exception(message)
{
    public string Code { get; } = code;
    public int ExitCode { get; } = exitCode;
}

/// <summary>
/// Headless operations shared by the command line and the MCP server, so scripts and AI agents get
/// exactly what the menu does (same actions, same never-overwrite output rules) as plain JSON.
/// All text here is English and stable; it is never localized.
/// </summary>
public static partial class Automation
{
    public const int ExitOk = 0, ExitFailed = 1, ExitUsage = 2, ExitNeedsFfmpeg = 3, ExitNeedsOffice = 4;

    public static readonly JsonSerializerOptions Json = new() { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Version =>
        typeof(Automation).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>Actions a script can run: everything with a background handler (UI-only ones like "Show in Explorer" are left out).</summary>
    public static List<DropAction> RunnableActions(Settings s) =>
        ActionRegistry.Create(s).Where(a => a.Run != null && ActionSafetyGate.Refusal(a) is null).ToList();

    public static (List<InputItem> Items, List<string> Problems, bool Truncated) Inspect(IReadOnlyList<string> paths, Settings s)
    {
        var ingest = PathIngest.Ingest(paths, s.MaxFolderFiles);
        Parallel.ForEach(ingest.Items, new ParallelOptions { MaxDegreeOfParallelism = 4 }, Detector.Classify);
        return (ingest.Items, ingest.Problems, ingest.Truncated);
    }

    // ── context objects ──────────────────────────────────────────────────────────

    /// <summary>One context object per supported file. Files with no extractor go to "problems", not to an error.</summary>
    public static Task<JsonObject> ExtractContextAsync(IReadOnlyList<string> paths, Settings s, CancellationToken ct)=>ExtractContextAsync(paths,s,null,ct);
    public static async Task<JsonObject> ExtractContextAsync(IReadOnlyList<string> paths, Settings s,ContextExtractionOptions? options,CancellationToken ct)
    {
        if (paths.Count == 0) throw new AutomationException("no_paths", "Give at least one file or folder path.", ExitUsage);
        var (items, problems, truncated) = Inspect(paths, s);
        var objects = new JsonArray();
        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            if (item.CloudOnly)
            {
                problems.Add($"{item.Path}: {Detector.NotOnThisComputer}");
                continue;
            }
            if (!item.Readable || !ContextObjects.Supports(item))
            {
                problems.Add($"{item.Path}: CtxDrop does not have a context extractor for this file type.");
                continue;
            }
            try { objects.Add(ContextObjects.ToJson(await (options is null?ContextObjects.ExtractAsync(item,s,ct):ContextObjects.ExtractAsync(item,s,options,ct)).ConfigureAwait(false))); }
            catch (Exception ex) when (ex is ToolException or IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException)
            {
                problems.Add($"{item.Path}: {ex.Message}");
            }
        }
        return new JsonObject
        {
            ["ok"] = objects.Count > 0,
            ["schema"] = ContextObjects.Schema,
            ["objects"] = objects,
            ["problems"] = Strings(problems),
            ["truncated"] = truncated,
        };
    }

    // ── status / detect / actions ────────────────────────────────────────────────

    public static JsonObject FfmpegStatus(Settings s)
    {
        var path = FfmpegLocator.Find(s);
        var probe = path is null ? null : FfmpegLocator.FindProbe(s, path);
        return new JsonObject
        {
            ["found"] = path != null,
            ["path"] = path,
            ["ffprobe"] = probe,
            ["complete"] = path != null && probe != null,
            ["install_dir"] = AppPaths.ToolsDir,
            ["download"] = new JsonObject
            {
                ["version"] = FfmpegInstaller.Pinned.Version,
                ["url"] = FfmpegInstaller.Pinned.Url,
                ["sha256"] = FfmpegInstaller.Pinned.Sha256,
                ["size"] = FfmpegInstaller.Pinned.Size,
            },
        };
    }

    public static JsonObject OfficeStatus(Settings s)
    {
        var path = OfficeLocator.Find(s);
        return new JsonObject
        {
            ["found"] = path != null,
            ["path"] = path,
            ["needed_for"] = "document conversions (Word, Excel, PowerPoint, OpenDocument, RTF, HTML to PDF and between formats)",
            ["install"] = new JsonObject
            {
                ["winget"] = $"winget install {OfficeLocator.WingetId}",
                ["url"] = OfficeLocator.DownloadUrl,
                ["note"] = "LibreOffice is free (~350 MB). CtxDrop never downloads it itself; ask the user to install it.",
            },
        };
    }

    /// <summary>The undo backups, in the same shape the CLI prints: newest first, with the
    /// folder they live in (a plain folder the user manages).</summary>
    public static JsonObject BackupsList(Settings s)
    {
        var arr = new JsonArray();
        foreach (var b in BackupStore.List(s))
            arr.Add(new JsonObject
            {
                ["id"] = b.Id, ["created_utc"] = b.CreatedUtc, ["action"] = b.ActionId,
                ["title"] = b.ActionTitle, ["status"] = b.Status,
                ["inputs"] = b.Inputs.Count, ["outputs"] = b.Outputs.Count,
                ["bytes"] = BackupStore.SizeOf(b),
            });
        return new JsonObject { ["ok"] = true, ["root"] = BackupStore.Root(s), ["batches"] = arr };
    }

    /// <summary>Undoes one backup batch (an id, a unique prefix, or "latest") and returns the
    /// plain report lines: what was restored, what was removed, what was left and why.</summary>
    public static JsonObject BackupRestore(Settings s, string id)
    {
        var batch = BackupStore.Find(s, id)
            ?? throw new AutomationException("not_found", $"No backup batch matches '{id}'.", ExitFailed);
        List<string> lines;
        try { lines = BackupStore.Restore(batch); }
        catch (BackupStore.RestoreBlockedException ex) { return Error("restore_blocked", ex.Message); }
        return new JsonObject
        {
            ["ok"] = true, ["batch"] = batch.Id,
            ["lines"] = new JsonArray(lines.Select(l => (JsonNode?)JsonValue.Create(l)).ToArray()),
        };
    }

    /// <summary>Deletes one backup batch, which makes its run un-undoable and frees the space.</summary>
    public static JsonObject BackupDelete(Settings s, string id)
    {
        var batch = BackupStore.Find(s, id)
            ?? throw new AutomationException("not_found", $"No backup batch matches '{id}'.", ExitFailed);
        BackupStore.Delete(batch);
        return new JsonObject { ["ok"] = true, ["deleted"] = batch.Id };
    }

    public static JsonObject Detect(IReadOnlyList<string> paths, Settings s)
    {
        if (paths.Count == 0) throw new AutomationException("no_paths", "Give at least one file or folder path.", ExitUsage);
        var (items, problems, truncated) = Inspect(paths, s);
        return new JsonObject
        {
            ["items"] = new JsonArray([.. items.Select(ItemJson)]),
            ["problems"] = Strings(problems),
            ["truncated"] = truncated,
        };
    }

    static JsonObject ItemJson(InputItem i) => new()
    {
        ["path"] = i.Path,
        ["kind"] = i.Kind.ToString().ToLowerInvariant(),
        ["format"] = i.Format.Length > 0 ? i.Format : null,
        ["size"] = i.Size,
        ["animated"] = i.Animated,
        ["readable"] = i.Readable,
        ["note"] = i.Note,
    };

    /// <summary>All runnable actions, or (with paths) only those that apply to at least one of the files.</summary>
    public static JsonObject ListActions(IReadOnlyList<string> paths, Settings s) =>
        ListActions(paths, s, CancellationToken.None);

    internal static JsonObject ListActions(IReadOnlyList<string> paths, Settings s, CancellationToken ct)
    {
        var actions = RunnableActions(s);
        var arr = new JsonArray();
        List<InputItem>? items = null;
        var result = new JsonObject();
        if (paths.Count > 0)
        {
            var (it, problems, truncated) = Inspect(paths, s);
            result["truncated"] = truncated;
            result["discovered_count"] = it.Count;
            items = it;
            result["inputs"] = new JsonArray([.. it.Select(ItemJson)]);
            result["problems"] = Strings(problems);
            result["conversion_discovery"] = ConversionCatalog.Discover(it, actions, ct);
        }

        foreach (var a in actions)
        {
            var o = ActionJson(a);
            if (items != null)
            {
                var accepted = a.Targets(items);
                if (accepted.Count == 0) continue;
                o["applies_to"] = Strings(accepted.Select(i => i.Path));
                o["needs_ffmpeg"] = accepted.Any(a.NeedsFfmpeg) ? "yes" : "no";
            }
            arr.Add(o);
        }
        // Keep the stable contract in the unfiltered action catalog, but not in file discovery.
        if (items is null)
        {
            foreach (var disabled in ActionRegistry.Create(s).Where(a => a.Chain is null && ActionSafetyGate.Refusal(a) is not null))
            {
                var row = ActionJson(disabled);
                row["available"] = false;
                row["unavailable_reason"] = ActionSafetyGate.Refusal(disabled);
                arr.Add(row);
            }
        }
        result["ffmpeg_found"] = FfmpegLocator.Find(s) != null;
        result["libreoffice_found"] = OfficeLocator.Find(s) != null;
        result["actions"] = arr;
        result["chains"] = ChainsJson(s, actions.Where(a => a.Chain is null).ToList(), items);
        return result;
    }

    // ── chains ───────────────────────────────────────────────────────────────────

    static JsonObject ChainJson(ChainDef def, IReadOnlyList<DropAction> bases)
    {
        var steps = new JsonArray();
        foreach (var step in def.Steps)
        {
            var a = bases.FirstOrDefault(x => x.Id.Equals(step.ActionId, StringComparison.OrdinalIgnoreCase));
            steps.Add(new JsonObject
            {
                ["action"] = step.ActionId, ["title"] = a?.Title, ["preset"] = step.Preset,
            });
        }
        return new JsonObject
        {
            ["name"] = def.Name, ["id"] = ActionChains.IdFor(def.Name), ["steps"] = steps,
        };
    }

    /// <summary>The live chains (see <see cref="ActionChains.Live"/>) as a JSON array.
    /// With files, only the chains whose first step takes at least one of them, each
    /// with the files it applies to.</summary>
    static JsonArray ChainsJson(Settings s, IReadOnlyList<DropAction> bases, List<InputItem>? items)
    {
        var arr = new JsonArray();
        foreach (var def in ActionChains.Live(s, bases))
        {
            var o = ChainJson(def, bases);
            if (items != null)
            {
                var first = bases.First(a => a.Id.Equals(def.Steps[0].ActionId, StringComparison.OrdinalIgnoreCase));
                var accepted = items.Where(first.Accepts).ToList();
                if (accepted.Count == 0) continue;
                o["applies_to"] = Strings(accepted.Select(i => i.Path));
            }
            arr.Add(o);
        }
        return arr;
    }

    /// <summary>All saved chains that can run, with their steps.</summary>
    public static JsonObject ListChains(Settings s) => new()
    {
        ["ok"] = true, ["chains"] = ChainsJson(s, RunnableActions(s).Where(a => a.Chain is null).ToList(), null),
    };

    /// <summary>
    /// Runs one saved chain by name: the steps run in order as one job with one undo
    /// backup, each step's outputs feeding the next. The result has the same shape as
    /// a single action run.
    /// </summary>
    public static async Task<JsonObject> RunChainAsync(string name, IReadOnlyList<string> paths,
        string? outputDir, Settings s, IProgress<string>? log, CancellationToken ct)
    {
        var all = ActionRegistry.Create(s);
        var chain = all.FirstOrDefault(a => a.Chain != null
            && string.Equals(a.Chain.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (chain is null)
        {
            var names = all.Where(a => a.Chain != null).Select(a => a.Chain!.Name).ToList();
            throw new AutomationException("unknown_chain",
                names.Count == 0
                    ? $"There is no chain '{name}'. There are no saved chains. Make chains in the menu (Chains…)."
                    : $"There is no chain '{name}'. Saved chains: {string.Join(", ", names)}.", ExitUsage);
        }
        return await RunAsync(new RunRequest(chain.Id, paths, new Dictionary<string, string>(), outputDir),
            s, log, ct).ConfigureAwait(false);
    }

    internal static bool CanSkipExisting(DropAction action) =>
        action.Mode == ActionMode.PerFile && action.Chain is null && !action.MayTouchInputs
        && action.PlannedOutput is not null
        && action.Id is "text.txt.md" or "text.txt.rtf" or "text.txt.docx" or "text.txt.html" or "text.txt.pdf";

    static JsonObject ActionJson(DropAction a)
    {
        var ps = new JsonArray();
        foreach (var p in a.Params)
        {
            var po = new JsonObject
            {
                ["key"] = p.Key,
                ["label"] = p.Label,
                ["type"] = p.Kind switch
                {
                    ParamKind.Int => "integer", ParamKind.Number => "number", ParamKind.Bool => "boolean",
                    ParamKind.Time => "time", _ => "choice",
                },
                ["default"] = p.Default,
                ["optional"] = p.Optional,
            };
            if (p.Kind is ParamKind.Int or ParamKind.Number) { po["min"] = p.Min; po["max"] = p.Max; }
            if (p.Kind == ParamKind.Time) po["format"] = "seconds (12.5), m:ss (1:05) or h:mm:ss";
            if (p.Choices is { Length: > 0 }) po["choices"] = Strings(p.Choices);
            if (p.Hint != null) po["hint"] = p.Hint;
            if (p.Sensitive) { po["sensitive"] = true; po["default"] = ""; }
            ps.Add(po);
        }
        var json = new JsonObject
        {
            ["id"] = a.Id,
            ["title"] = a.Title.TrimEnd('…'),
            ["section"] = a.Section.ToLowerInvariant(),
            ["detail"] = a.DetailText,
            ["batch"] = a.Mode == ActionMode.Batch,
            ["needs_ffmpeg"] = NeedsFfmpegSummary(a),
            ["needs_libreoffice"] = a.NeedsOffice,
            ["params"] = ps,
        };
        if (CanSkipExisting(a)) json["skip_existing_supported"] = true;
        if (a.Chain != null) json["chain"] = true;
        if (a.SelectionNote != null) json["selection"] = a.SelectionNote;
        return json;
    }

    /// <summary>"yes", "no" or "depends" (image actions need FFmpeg only for formats Windows can't decode, like HEIC).</summary>
    static string NeedsFfmpegSummary(DropAction a)
    {
        InputItem Probe(FileKind k, string fmt, bool animated = false) =>
            new() { Path = "probe." + fmt, BaseDir = "", Size = 1, Kind = k, Format = fmt, Animated = animated };
        InputItem[] probes =
        [
            Probe(FileKind.Video, "mp4"), Probe(FileKind.Audio, "mp3"), Probe(FileKind.Image, "png"),
            Probe(FileKind.Image, "heic"), Probe(FileKind.Image, "gif", animated: true),
            Probe(FileKind.Archive, "zip"), Probe(FileKind.Text, "text"), Probe(FileKind.Document, "word"), Probe(FileKind.Other, ""),
        ];
        var accepted = probes.Where(a.Accepts).ToList();
        if (accepted.Count == 0) return "no";
        int needs = accepted.Count(a.NeedsFfmpeg);
        return needs == 0 ? "no" : needs == accepted.Count ? "yes" : "depends";
    }

    // ── run ──────────────────────────────────────────────────────────────────────

    public sealed record RunRequest(string ActionId, IReadOnlyList<string> Paths,
        IReadOnlyDictionary<string, string> Params, string? OutputDir)
    {
        /// <summary>Optional, validated folder boundaries from an explicitly prepared drop snapshot.</summary>
        public IReadOnlyDictionary<string, InputOrigin>? Origins { get; init; }

        /// <summary>Include measured output hashes in the run result; writes no sidecar.</summary>
        public bool IncludeOutputManifest { get; init; }
        public bool SkipExisting { get; init; }
    }

    public static Task<JsonObject> RunAsync(RunRequest req, Settings s, IProgress<string>? log, CancellationToken ct) =>
        RunCoreAsync(req, s, log, null, ct);

    /// <summary>Runs an explicitly reviewed pending job under its existing journal identity.</summary>
    public static Task<JsonObject> RunTrackedAsync(RunRequest req, Settings s, IProgress<string>? log, string runId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(runId) || runId.Length > 128 || runId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            throw new ArgumentException("The saved run identity is invalid.");
        return RunCoreAsync(req, s, log, runId, ct);
    }

    static async Task<JsonObject> RunCoreAsync(RunRequest req, Settings s, IProgress<string>? log, string? journalId, CancellationToken ct)
    {
        var (action, settings, values, groups, notApplicable, problems, truncated, tools) = PrepareRun(req, s, ct);
        s = settings;
        // OutputPlanner creates the destination after its mutation-path check. An override
        // must not create folders before preflight (or at all for a clipboard-only action).
        var runner = new JobRunner(s.MaxParallelJobs);
        // One journal record for the whole call: the groups are one run the user
        // asked for, however they parallelize.
        var runId = journalId ?? Guid.NewGuid().ToString("N");
        async Task<(List<InputItem> Group, JobResult Result, List<OutputManifest.Evidence>? Evidence)> RunGroup(List<InputItem> g)
        {
            log?.Report($"{action.Id}: {(g.Count == 1 ? g[0].Name : $"{g.Count} files")}");
            List<OutputManifest.Evidence>? evidence = req.IncludeOutputManifest ? [] : null;
            var r = await runner.RunAsync(action, g, values, s, tools, new Progress<double>(), ct,
                batchProgress: null, runId: runId, allowOutputFallback: !req.SkipExisting && string.IsNullOrWhiteSpace(req.OutputDir), skipExisting: req.SkipExisting, outputEvidence: evidence).ConfigureAwait(false);
            return (Group: g, Result: r, Evidence: evidence);
        }
        (List<InputItem> Group, JobResult Result, List<OutputManifest.Evidence>? Evidence)[] results;
        // Shared destinations can make two otherwise ordinary outputs collide. In skip
        // mode, preserve request order just like the read-only planner.
        if (req.SkipExisting)
        {
            results = new (List<InputItem>, JobResult, List<OutputManifest.Evidence>?)[groups.Count];
            for (int i = 0; i < groups.Count; i++)
                results[i] = await RunGroup(groups[i]).ConfigureAwait(false);
        }
        else results = await Task.WhenAll(groups.Select(RunGroup)).ConfigureAwait(false);

        var arr = new JsonArray();
        foreach (var (g, r, _) in results)
        {
            arr.Add(new JsonObject
            {
                ["inputs"] = Strings(g.Select(i => i.Path)),
                ["status"] = r.Status.ToString().ToLowerInvariant(),
                ["outputs"] = Strings(r.Outputs),
                ["message"] = r.Message,
                ["error_code"] = r.Failure?.Code,
                ["text"] = r.ClipboardText,
            });
        }
        bool failed = results.Any(x => x.Result.Status is JobStatus.Failed or JobStatus.Canceled);
        var response = new JsonObject
        {
            ["ok"] = !failed,
            ["action"] = action.Id,
            ["params"] = new JsonObject([.. SensitiveParameters.ForDisplay(action, values).Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)JsonValue.Create(kv.Value)))]),
            ["results"] = arr,
            ["collision_policy"] = req.SkipExisting ? "skip_existing" : "keep_both",
            ["outputs"] = Strings(results.SelectMany(x => x.Result.Outputs)),
            ["not_applicable"] = Strings(notApplicable),
            ["problems"] = Strings(problems),
            ["truncated"] = truncated,
        };
        if (req.IncludeOutputManifest)
            response["output_manifest"] = OutputManifest.Build(results.Select(x => (x.Result, x.Evidence)));
        return response;
    }

    sealed record PreparedRun(DropAction Action, Settings Settings, Dictionary<string, string> Values,
        List<List<InputItem>> Groups, List<string> NotApplicable, List<string> Problems, bool Truncated, Tools Tools)
    {
        internal bool HasSensitiveSelection { get; init; }
    }

    static PreparedRun PrepareRun(RunRequest req, Settings s, CancellationToken ct, bool checkSensitiveSelection = false)
    {
        if (req.Paths.Count == 0) throw new AutomationException("no_paths", "Give at least one file or folder path.", ExitUsage);
        var all = ActionRegistry.Create(s);
        var action = all.FirstOrDefault(a => a.Id.Equals(req.ActionId, StringComparison.OrdinalIgnoreCase));
        if (action is null)
            throw new AutomationException("unknown_action", $"There is no action '{req.ActionId}'. To list the actions, run: CtxDrop.exe actions --json", ExitUsage);
        if (ActionSafetyGate.Refusal(action) is { } safetyRefusal)
            throw new AutomationException("not_applicable", safetyRefusal, ExitUsage);
        if (req.SkipExisting && !CanSkipExisting(action))
            throw new AutomationException("skip_existing_unsupported", "Skip-existing is available for TXT to Markdown, RTF, Word, HTML, and PDF only.", ExitUsage);
        if (action.Run is null)
            throw new AutomationException("ui_only_action", $"'{action.Id}' operates only from the menu. It acts on the desktop, not on files.", ExitUsage);

        if (!string.IsNullOrWhiteSpace(req.OutputDir))
            s = s.WithOutputDirectory(Path.GetFullPath(Environment.ExpandEnvironmentVariables(req.OutputDir)));

        bool msiSummary = action.Id == MsiPackageSummary.ActionId;
        if (msiSummary && s.OutputLocation == "folder" && !string.IsNullOrWhiteSpace(s.OutputFolder))
            MsiPackageSummary.RequireOutput(Environment.ExpandEnvironmentVariables(s.OutputFolder));

        if (!string.IsNullOrWhiteSpace(req.OutputDir) && File.Exists(s.OutputFolder))
            throw new AutomationException("bad_output_dir", "The output folder is an existing file. Choose a folder instead.", ExitUsage);

        ct.ThrowIfCancellationRequested();
        var values = ResolveParams(action, req.Params);
        bool transcript = action.Id == LocalWhisper.TranscriptActionId;
        var (items, problems, truncated) = msiSummary ? MsiPackageSummary.PrepareInputs(req.Paths, ct)
            : transcript ? LocalWhisper.PrepareTranscriptInputs(req.Paths, ct) : Inspect(req.Paths, s);
        bool hasSensitiveSelection = checkSensitiveSelection && SensitiveSelectionNotice.Applies(items, req.Paths);
        if (req.Origins is not null)
            items = items.Select(item => req.Origins.TryGetValue(item.Path, out var origin) ? ApplyOrigin(item, origin) : item).ToList();
        if (action.Id == SubtitleEmbedding.ActionId && (req.Paths.Count != 2 || items.Count != 2 || problems.Count != 0 || truncated
            || SubtitleEmbedding.CheckSelection(items) is not null))
            throw new AutomationException("not_applicable", "Subtitle embedding needs " + SubtitleEmbedding.SelectionDescription + "; extra or unsupported selections are refused.", ExitUsage);
        var accepted = items.Where(action.Accepts).ToList();
        var acceptedPaths = accepted.Select(i => i.Path).ToHashSet(PathIdentity.Comparer);
        var notApplicable = items.Where(i => !acceptedPaths.Contains(i.Path)).Select(i => i.Path).ToList();
        if (accepted.Count > 0 && action.Selection?.Invoke(accepted) is { } why)
            throw new AutomationException("not_applicable", $"'{action.Id}' {why}.", ExitUsage);
        if (accepted.Count == 0)
        {
            var kinds = string.Join(", ", items.Select(i => $"{i.Name} ({i.Kind.ToString().ToLowerInvariant()}{(i.Format.Length > 0 ? "/" + i.Format : "")})"));
            throw new AutomationException("not_applicable",
                items.Count == 0
                    ? "CtxDrop cannot read a file at any of the paths. " + string.Join("; ", problems)
                    : $"'{action.Id}' cannot use these files: {kinds}. To list the actions that can use them, run: CtxDrop.exe actions --json <files>");
        }

        if (msiSummary)
        {
            var outputCheck = new OutputPlanner(s, allowFallback: false);
            foreach (var item in accepted) MsiPackageSummary.RequireOutput(outputCheck.ConfiguredDir(item.Dir));
        }
        var tools = msiSummary ? new Tools(null, null)
            : new Tools(FfmpegLocator.Find(s), action.NeedsOffice ? OfficeLocator.Find(s) : null);
        if (tools.Ffmpeg is null && accepted.Any(action.NeedsFfmpeg))
            throw new AutomationException("ffmpeg_missing",
                $"'{action.Id}' needs FFmpeg, which is not installed. To install it, run: CtxDrop.exe ffmpeg install", ExitNeedsFfmpeg);
        if (action.NeedsOffice && tools.Office is null)
            throw new AutomationException("libreoffice_missing", string.Format(CultureInfo.InvariantCulture, "'{0}' needs LibreOffice, which is not installed. Install it (free) with: winget install TheDocumentFoundation.LibreOffice, or from https://www.libreoffice.org. Then try again.", action.Id), ExitNeedsOffice);

        if (transcript)
        {
            string language = values.GetValueOrDefault("language", "en");
            LocalWhisper.ValidateTranscriptOptions(values.GetValueOrDefault("model", ""), language.Length == 0 ? "en" : language, s);
        }
        var groups = action.Mode == ActionMode.Batch ? [accepted] : accepted.Select(i => new List<InputItem> { i }).ToList();
        return new(action, s, values, groups, notApplicable, problems, truncated, tools)
        {
            HasSensitiveSelection = hasSensitiveSelection,
        };
    }

    static InputItem ApplyOrigin(InputItem item, InputOrigin origin)
    {
        static string Validate(string directory, string path)
        {
            if (!Path.IsPathFullyQualified(directory)) throw new AutomationException("bad_origin", "The saved input folder must be an absolute ancestor of its file.", ExitUsage);
            string full = Path.GetFullPath(directory), relative = Path.GetRelativePath(full, path);
            if (!Directory.Exists(full) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathFullyQualified(relative))
                throw new AutomationException("bad_origin", "The saved input folder must contain its file.", ExitUsage);
            return full;
        }
        return new InputItem
        {
            Path=item.Path, BaseDir=Validate(origin.BaseDirectory,item.Path), Root=origin.Root is null?null:Validate(origin.Root,item.Path),
            Size=item.Size, Kind=item.Kind, Format=item.Format, Animated=item.Animated, Readable=item.Readable, CloudOnly=item.CloudOnly, Note=item.Note, IsContextBundle=item.IsContextBundle,
            HasParquetHeader=item.HasParquetHeader,
            HasShortcutMetadata=item.HasShortcutMetadata,
            HasFontMetadata=item.HasFontMetadata,
            HasCodeStructure=item.HasCodeStructure,
            HasMsiHeader=item.HasMsiHeader,
        };
    }

    /// <summary>Defaults merged with the caller's values, validated the same way the options dialog does.</summary>
    public static Dictionary<string, string> ResolveParams(DropAction action, IReadOnlyDictionary<string, string> given)
    {
        SensitiveParameters.Register(action);
        var values = action.Params.ToDictionary(p => p.Key, p => p.Sensitive ? "" : p.Default, StringComparer.Ordinal);
        foreach (var (rawKey, rawValue) in given)
        {
            var p = action.Params.FirstOrDefault(x => x.Key.Equals(rawKey, StringComparison.OrdinalIgnoreCase))
                ?? throw new AutomationException("unknown_param",
                    action.Params.Count == 0
                        ? $"'{action.Id}' has no parameters."
                        : $"'{action.Id}' has no parameter '{rawKey}'. Use one of these: {string.Join(", ", action.Params.Select(x => x.Key))}.", ExitUsage);
            var v = rawValue.Trim();
            switch (p.Kind)
            {
                case ParamKind.Bool:
                    v = v.ToLowerInvariant() switch
                    {
                        "true" or "1" or "yes" or "on" => "true",
                        "false" or "0" or "no" or "off" => "false",
                        _ => throw Bad(p, "use true or false"),
                    };
                    break;
                case ParamKind.Int:
                    if (!long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n < p.Min || n > p.Max)
                        throw Bad(p, $"use a whole number from {p.Min} to {p.Max}");
                    break;
                case ParamKind.Number:
                    if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || d < p.Min || d > p.Max)
                        throw Bad(p, $"use a number from {p.Min} to {p.Max}");
                    break;
                case ParamKind.Time:
                    if (v.Length == 0 && !p.Optional) throw Bad(p, "a time is required");
                    if (v.Length > 0 && !Ffmpeg.TryParseTime(v, out _)) throw Bad(p, "use seconds (12.5), m:ss (1:05) or h:mm:ss");
                    break;
                case ParamKind.Choice:
                    if (p.Choices is { Length: > 0 } && !p.Choices.Contains(v)) throw Bad(p, "use one of " + string.Join(", ", p.Choices));
                    break;
                case ParamKind.Text:
                    if (v.Length > (p.Sensitive ? 32768 : 200)) throw Bad(p, p.Sensitive ? "the private input path is too long" : "use at most 200 characters");
                    break;
            }
            values[p.Key] = v;
        }
        foreach (var p in action.Params.Where(p => p.Sensitive && !p.Optional))
            if (string.IsNullOrWhiteSpace(values[p.Key])) throw Bad(p, "enter the private input for this run; saved values are not used");
        return values;

        AutomationException Bad(ParamDef p, string why) =>
            new("bad_param", $"Parameter '{p.Key}' ({p.Label}): {why}.", ExitUsage);
    }

    // ── language ─────────────────────────────────────────────────────────────────

    public static JsonObject LanguageInfo(Settings s) => new()
    {
        ["setting"] = s.Language,
        ["active"] = Loc.Resolve(s.Language, CultureInfo.CurrentUICulture),
        ["available"] = new JsonArray([.. Loc.Languages.Select(l => (JsonNode)new JsonObject
        {
            ["code"] = l.Code, ["name"] = l.EnglishName, ["native_name"] = l.NativeName,
        })]),
    };

    public static JsonObject SetLanguage(string value)
    {
        var code = value.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase) ? "auto" : Loc.Normalize(value)
            ?? throw new AutomationException("unknown_language",
                $"'{value}' is not a known language. Use auto or one of these: {string.Join(", ", Loc.Languages.Select(l => l.Code))}.", ExitUsage);
        if (SettingsStore.Update(s => s.Language = code) is { } notSaved)
            throw new AutomationException("settings_not_saved", $"CtxDrop did not change the language. {notSaved}", ExitFailed);
        var (s, _) = SettingsStore.Load();
        return LanguageInfo(s);
    }

    public static JsonArray Strings(IEnumerable<string> values) => new([.. values.Select(v => (JsonNode?)JsonValue.Create(v))]);

    public static JsonObject Error(string code, string message) => new()
    {
        ["ok"] = false,
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
    };
}
