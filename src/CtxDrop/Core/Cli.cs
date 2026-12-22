using System.Text.Json.Nodes;

namespace CtxDrop.Core;

/// <summary>
/// The scriptable surface: <c>CtxDrop.exe &lt;command&gt; …</c>. Each command prints plain text, or one
/// JSON object with <c>--json</c>. Exit codes: 0 ok, 1 failed, 2 usage error, 3 FFmpeg needed, 4 LibreOffice needed.
/// </summary>
public static class Cli
{
    static readonly string[] Commands = ["help", "version", "actions", "detect", "plan", "run", "chains", "run-chain", "ffmpeg", "libreoffice", "language", "mcp", "guide", "deps", "backups", "undo", "context", "bundle", "search", "schema", "folder-inventory", "drive-info", "sort-preview"];

    /// <summary>
    /// True when argv is a command rather than files to open. Explorer, Send To and drops always pass
    /// absolute paths, so a first argument that is a bare command word (or --help/--version) can't be a file.
    /// </summary>
    public static bool IsCommand(IReadOnlyList<string> args)
    {
        if (args.Count == 0) return false;
        var a = args[0].Trim();
        if (a is "--help" or "-h" or "/?" or "--version" or "-v" or "--deps") return true;
        return Commands.Contains(a.ToLowerInvariant()) && a.IndexOfAny(['\\', '/', ':', '.']) < 0;
    }

    /// <summary>The one command that shows UI: the FFmpeg download dialog used by installers.</summary>
    public static bool IsGuiFfmpegInstall(IReadOnlyList<string> args) =>
        args.Count >= 2 && args[0].Equals("ffmpeg", StringComparison.OrdinalIgnoreCase)
        && args[1].Equals("install", StringComparison.OrdinalIgnoreCase)
        && args.Any(a => a.Equals("--gui", StringComparison.OrdinalIgnoreCase));

    public static Task<int> RunAsync(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr, CancellationToken ct = default) =>
        RunAsync(args, stdout, stderr, () => LoadCommandSettings(args), ct);

    internal static bool UsesRestrictedStartup(IReadOnlyList<string> args) =>
        args.Skip(1).TakeWhile(value => value != "--").Any(value => value is "--restricted" or "--allow-root");

    internal static (Settings Settings, string? Warning) LoadCommandSettings(IReadOnlyList<string> args) =>
        UsesRestrictedStartup(args) ? (new Settings { LoadFailed = true }, null) :
        (args.Count == 0 ? "" : args[0].Trim().ToLowerInvariant()) switch
        {
            "folder-inventory" or "drive-info" or "sort-preview" => (new Settings(), null),
            "run" when ReadOnlyRunSettings(args) => SettingsStore.LoadReadOnly(),
            "plan" or "mcp" or "actions" => SettingsStore.LoadReadOnly(),
            _ => SettingsStore.Load(),
        };

    static bool ReadOnlyRunSettings(IReadOnlyList<string> args)
    {
        try { return Parse(args).SkipExisting; }
        catch (AutomationException) { return true; } // RunAsync reports the usage error.
    }

    internal static async Task<int> RunAsync(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr,
        Func<(Settings, string?)> loadSettings, CancellationToken ct = default)
    {
        bool sortPreview = args.Count > 0 && args[0].Trim().Equals("sort-preview", StringComparison.OrdinalIgnoreCase);
        bool json = sortPreview ? args.TakeWhile(a => a != "--").Contains("--json") : args.Any(a => a == "--json");
        try
        {
            switch (args.Count == 0 ? "" : args[0].Trim().ToLowerInvariant())
            {
                case "sort-preview":
                    return SortPreview.Run(args, stdout, ct);
            }
            var opts = Parse(args);
            if (opts.IncludeOutputManifest && (opts.Command != "run" || !opts.Json))
                throw new AutomationException("usage", "--output-manifest is available only with run --json.", Automation.ExitUsage);
            if (opts.SkipExisting && opts.Command is not ("run" or "plan"))
                throw new AutomationException("usage", "--skip-existing is only for run or plan.", Automation.ExitUsage);
            if ((opts.Restricted || opts.AllowedRoots.Count != 0) && (opts.Command != "mcp" || !opts.Restricted))
                throw new AutomationException("usage", "Use mcp --restricted with optional --allow-root directories.", Automation.ExitUsage);
            if (opts.Command == "mcp" && opts.Restricted)
            {
                if (opts.Rest.Count != 0 || opts.Params.Count != 0 || opts.OutDir is not null || opts.Force || opts.Json)
                    throw new AutomationException("usage", "Restricted MCP accepts only --restricted and --allow-root directories.", Automation.ExitUsage);
                using var policy = new McpAccessPolicy(opts.AllowedRoots);
                await McpServer.RunRestrictedAsync(Console.OpenStandardInput(), Console.OpenStandardOutput(), policy, ct).ConfigureAwait(false);
                return Automation.ExitOk;
            }
            // Inventory is independent of registered actions and never loads or repairs settings.
            switch (opts.Command)
            {
                case "drive-info":
                    if (opts.Rest.Count != 1 || args.Skip(1).Any(a => a.StartsWith("-", StringComparison.Ordinal) && a != "--json"))
                        throw new AutomationException("usage",
                            @"Usage: CtxDrop.exe drive-info C:\ [--json]", Automation.ExitUsage);
                    var drive = FixedDriveInfo.Read(opts.Rest[0], ct);
                    if (json)
                        stdout.WriteLine(System.Text.Json.JsonSerializer.Serialize(drive));
                    else
                        stdout.WriteLine(FormattableString.Invariant(
                            $"{drive.drive} {drive.file_system}: capacity {drive.capacity_bytes} bytes; free {drive.free_bytes} bytes; available {drive.available_bytes} bytes."));
                    return Automation.ExitOk;

                case "folder-inventory":
                    if (opts.Rest.Count != 1 || opts.Force || opts.Params.Count != 0)
                        throw new AutomationException("usage",
                            "Usage: CtxDrop.exe folder-inventory <directory> [--out-dir EXISTING-DIRECTORY] [--json]",
                            Automation.ExitUsage);
                    var report = FolderInventory.Scan(opts.Rest[0], ct, reportFolder: opts.OutDir);
                    stdout.WriteLine(System.Text.Json.JsonSerializer.Serialize(report, FolderInventory.Json));
                    return Automation.ExitOk;
            }

            var (settings, warning) = loadSettings();
            if (warning != null) stderr.WriteLine("warning: " + warning);
            switch (opts.Command)
            {
                case "help" or "--help" or "-h" or "/?":
                    stdout.Write(HelpText);
                    return Automation.ExitOk;

                case "version" or "--version" or "-v":
                    if (json) Write(stdout, new JsonObject { ["name"] = "CtxDrop", ["version"] = Automation.Version });
                    else stdout.WriteLine($"CtxDrop {Automation.Version}");
                    return Automation.ExitOk;

                case "deps" or "--deps":
                {
                    var caps = new CapabilityRegistry(settings);
                    if (json)
                    {
                        var packs = new JsonArray();
                        foreach (var p in PackCatalog.All)
                            packs.Add(new JsonObject
                            {
                                ["id"] = p.Id, ["name"] = p.DisplayName,
                                ["enabled"] = PackCatalog.IsEnabled(p.Id, settings),
                                ["actions"] = ActionCatalog.BuildAll(settings).Count(d => d.PackId == p.Id),
                            });
                        var tools = new JsonArray();
                        foreach (var dep in ToolCatalog.All)
                        {
                            var cap = Enum.GetValues<Capability>().First(c => ToolCatalog.For(c)?.Id == dep.Id);
                            tools.Add(new JsonObject
                            {
                                ["id"] = dep.Id, ["name"] = dep.DisplayName,
                                ["found"] = caps.IsAvailable(cap), ["path"] = caps.PathFor(cap),
                                ["winget"] = dep.WingetId,
                            });
                            if (cap == Capability.Ffmpeg && caps.PathFor(cap) is { } ff)
                                tools[^1]!["ffprobe"] = FfmpegLocator.FindProbe(settings, ff);
                        }
                        var external = new JsonArray();
                        var load = PackLoader.Load(settings);
                        foreach (var p in load.Packs)
                            external.Add(new JsonObject
                            {
                                ["id"] = p.Info.Id, ["name"] = p.Info.DisplayName,
                                ["enabled"] = PackCatalog.IsEnabled(p.Info.Id, settings),
                                ["actions"] = p.Rows.Count, ["file"] = Path.GetFileName(p.AssemblyPath),
                            });
                        Write(stdout, new JsonObject
                        {
                            ["packs"] = packs, ["tools"] = tools, ["externalPacks"] = external,
                            ["packDiagnostics"] = new JsonArray(load.Diagnostics.Select(d => (JsonNode?)JsonValue.Create(d)).ToArray()),
                        });
                    }
                    else
                    {
                        var catalog = ActionCatalog.BuildAll(settings);
                        stdout.WriteLine("Packs:");
                        foreach (var p in PackCatalog.All)
                            stdout.WriteLine($"  {p.Id,-10} {(PackCatalog.IsEnabled(p.Id, settings) ? "enabled " : "disabled")} {catalog.Count(d => d.PackId == p.Id)} actions  {p.DisplayName}");
                        stdout.WriteLine("Tools:");
                        foreach (var dep in ToolCatalog.All)
                        {
                            var cap = Enum.GetValues<Capability>().First(c => ToolCatalog.For(c)?.Id == dep.Id);
                            var path = caps.PathFor(cap);
                            stdout.WriteLine($"  {dep.Id,-14} {(path is not null ? "OK      " : "MISSING ")}{(path is not null ? path : dep.WingetId is not null ? "install: winget install " + dep.WingetId : "not installed")}");
                            if (cap == Capability.Ffmpeg && path is not null)
                            {
                                var probe = FfmpegLocator.FindProbe(settings, path);
                                stdout.WriteLine($"  {"ffprobe",-14} {(probe is not null ? "OK      " + probe : "MISSING install: CtxDrop.exe ffmpeg install")}");
                            }
                        }
                        var load = PackLoader.Load(settings);
                        if (load.Packs.Count > 0 || load.Diagnostics.Count > 0)
                        {
                            stdout.WriteLine("External packs:");
                            foreach (var p in load.Packs)
                                stdout.WriteLine($"  {p.Info.Id,-10} {(PackCatalog.IsEnabled(p.Info.Id, settings) ? "enabled " : "disabled")} {p.Rows.Count} actions  {p.Info.DisplayName} ({Path.GetFileName(p.AssemblyPath)})");
                            foreach (var d in load.Diagnostics)
                                stdout.WriteLine($"  ! {d}");
                        }
                    }
                    return Automation.ExitOk;
                }

                case "guide":
                    stdout.Write(Guide());
                    return Automation.ExitOk;

                case "detect":
                {
                    var r = Automation.Detect(opts.Rest, settings);
                    if (json) Write(stdout, r);
                    else foreach (var i in r["items"]!.AsArray())
                        stdout.WriteLine($"{i!["kind"]}\t{i["format"] ?? "-"}\t{i["size"]}\t{i["path"]}");
                    return Automation.ExitOk;
                }

                case "actions":
                {
                    var r = Automation.ListActions(opts.Rest, settings, ct);
                    if (json) Write(stdout, r);
                    else
                    {
                        foreach (var a in r["actions"]!.AsArray())
                        {
                            var ps = a!["params"]!.AsArray();
                            var p = ps.Count == 0 ? "" : "  [" + string.Join(" ", ps.Select(x => $"{x!["key"]}={x["default"]}")) + "]";
                            var ff = (string?)a["needs_ffmpeg"] == "no" ? "" : "  (ffmpeg)";
                            var lo = a["needs_libreoffice"]?.GetValue<bool>() == true ? "  (libreoffice)" : "";
                            stdout.WriteLine($"{a["id"],-20} {a["title"]}{p}{ff}{lo}");
                        }
                        if (r["ffmpeg_found"]?.GetValue<bool>() == false)
                            stdout.WriteLine("\nFFmpeg is not installed. The actions marked (ffmpeg) need it. To install it, run: CtxDrop.exe ffmpeg install");
                        if (r["libreoffice_found"]?.GetValue<bool>() == false)
                            stdout.WriteLine($"\nLibreOffice is not installed. The actions marked (libreoffice) need it. To install it, run: winget install {OfficeLocator.WingetId}");
                        if (r["truncated"]?.GetValue<bool>() == true)
                            stdout.WriteLine("Folder scan stopped at the limit; not all files were checked.");
                        PrintChains(stdout, r["chains"]!.AsArray());
                    }
                    return Automation.ExitOk;
                }

                case "chains":
                {
                    var r = Automation.ListChains(settings);
                    if (json) Write(stdout, r);
                    else
                    {
                        var arr = r["chains"]!.AsArray();
                        if (arr.Count == 0) stdout.WriteLine("There are no saved chains. Make chains in the menu (Chains…).");
                        PrintChains(stdout, arr, header: null);
                    }
                    return Automation.ExitOk;
                }

                case "run-chain":
                {
                    if (opts.Rest.Count < 1) throw new AutomationException("usage", "Usage: CtxDrop.exe run-chain <name> [--out-dir DIR] [--json] <files…>", Automation.ExitUsage);
                    var progress = json ? null : new Progress<string>(m => stderr.WriteLine(m));
                    var r = await Automation.RunChainAsync(opts.Rest[0], [.. opts.Rest.Skip(1)], opts.OutDir, settings, progress, ct).ConfigureAwait(false);
                    if (json) Write(stdout, r);
                    else PrintResults(r);
                    return r["ok"]!.GetValue<bool>() ? Automation.ExitOk : Automation.ExitFailed;
                }

                case "plan":
                {
                    if (opts.Rest.Count < 1) throw new AutomationException("usage", "Usage: CtxDrop.exe plan <action-id> [--set key=value] [--out-dir DIR] [--skip-existing] [--json] <files>", Automation.ExitUsage);
                    var request = new Automation.RunRequest(opts.Rest[0], [.. opts.Rest.Skip(1)], opts.Params, opts.OutDir) { SkipExisting = opts.SkipExisting };
                    var plan = Automation.Plan(request, settings, ct);
                    if (json) Write(stdout, plan);
                    else
                    {
                        stdout.WriteLine($"Dry run: {plan["action"]}. {plan["accepted_count"]} of {plan["discovered_count"]} discovered files accepted.");
                        if (plan["privacy_notice"] is { } notice) stdout.WriteLine(notice.GetValue<string>());
                        foreach (var group in plan["groups"]!.AsArray().OfType<JsonObject>())
                        {
                            foreach (var input in group["inputs"]!.AsArray()) stdout.WriteLine($"  Input: {input}");
                            if (group["example_output"] is { } example) stdout.WriteLine($"  Example output: {example}");
                            else if ((string?)group["estimate"] == "would_skip_existing") stdout.WriteLine("  Would skip: the preferred output name is occupied.");
                            else if (group["configured_directory"] is { } directory) stdout.WriteLine($"  Configured folder: {directory} (no output name estimate)");
                            else stdout.WriteLine("  Output location depends on the action.");
                            if (group["likely_collision"] is { } clash) stdout.WriteLine($"  Name already in use or planned: {clash}");
                        }
                        foreach (var skipped in plan["not_applicable"]!.AsArray()) stdout.WriteLine($"  Skipped: {skipped}");
                        foreach (var problem in plan["problems"]!.AsArray()) stdout.WriteLine($"  Problem: {problem}");
                        if (plan["truncated"]!.GetValue<bool>()) stdout.WriteLine("Folder scan stopped at the limit; not all files were checked.");
                        if (plan["may_change_inputs"]!.GetValue<bool>())
                            stdout.WriteLine("Review before running: this action may change the original files.");
                        stdout.WriteLine((opts.SkipExisting ? "Naming policy: skip existing. " : "Naming policy: keep both. ") + (string?)plan["note"]);
                    }
                    return Automation.ExitOk;
                }

                case "run":
                {
                    if (opts.Rest.Count < 1) throw new AutomationException("usage", "Usage: CtxDrop.exe run <action-id> [--set key=value]… [--out-dir DIR] [--skip-existing] [--json [--output-manifest]] <files…>", Automation.ExitUsage);
                    var req = new Automation.RunRequest(opts.Rest[0], [.. opts.Rest.Skip(1)], opts.Params, opts.OutDir)
                    {
                        IncludeOutputManifest = opts.IncludeOutputManifest,
                        SkipExisting = opts.SkipExisting,
                    };
                    var progress = json ? null : new Progress<string>(m => stderr.WriteLine(m));
                    var r = await Automation.RunAsync(req, settings, progress, ct).ConfigureAwait(false);
                    if (json) Write(stdout, r);
                    else PrintResults(r);
                    return r["ok"]!.GetValue<bool>() ? Automation.ExitOk : Automation.ExitFailed;
                }

                case "context" or "bundle":
                {
                    var r = await ContextBundleOperations.CreateAsync(opts.Rest, settings, ContextRequests.Options(opts.Params), ct).ConfigureAwait(false);
                    Write(stdout, r);
                    return (bool?)r["ok"] == true ? Automation.ExitOk : Automation.ExitFailed;
                }
                case "search":
                    if (opts.Rest.Count != 2) throw new AutomationException("usage", "Usage: CtxDrop.exe search <absolute-bundle.json> <query>", Automation.ExitUsage);
                    Write(stdout, await ContextRequests.SearchAsync(opts.Rest[0], opts.Rest[1], 20, ct).ConfigureAwait(false));
                    return Automation.ExitOk;
                case "schema":
                    if (opts.Rest.Count is < 1 or > 2) throw new AutomationException("usage", "Usage: CtxDrop.exe schema <name> [absolute-bundle.json]", Automation.ExitUsage);
                    Write(stdout, await ContextRequests.SchemaAsync(opts.Rest[0], opts.Rest.Count == 2 ? opts.Rest[1] : null, ct).ConfigureAwait(false));
                    return Automation.ExitOk;

                case "ffmpeg":
                {
                    const string FfprobeMissingText = "ffprobe is not installed. Some actions need it: chapters, audiobooks, and context from audio and video. To install it, run: CtxDrop.exe ffmpeg install";
                    var sub = opts.Rest.Count > 0 ? opts.Rest[0].ToLowerInvariant() : "status";
                    if (sub == "status")
                    {
                        var r = Automation.FfmpegStatus(settings);
                        if (json) Write(stdout, r);
                        else if (!r["found"]!.GetValue<bool>()) stdout.WriteLine("FFmpeg is not installed. To install it, run: CtxDrop.exe ffmpeg install");
                        else
                        {
                            stdout.WriteLine($"FFmpeg: {r["path"]}");
                            stdout.WriteLine(r["ffprobe"] is { } probe ? $"ffprobe: {probe}" : FfprobeMissingText);
                        }
                        return r["found"]!.GetValue<bool>() ? Automation.ExitOk : Automation.ExitNeedsFfmpeg;
                    }
                    if (sub == "install")
                    {
                        var existing = FfmpegLocator.Find(settings);
                        // An install with no ffprobe is incomplete: download again to add it.
                        if (existing != null && FfmpegLocator.FindProbe(settings, existing) != null && !opts.Force)
                        {
                            if (json) Write(stdout, new JsonObject { ["ok"] = true, ["path"] = existing, ["downloaded"] = false });
                            else stdout.WriteLine($"FFmpeg is already installed: {existing}");
                            return Automation.ExitOk;
                        }
                        long lastMb = -1;
                        var progress = new Progress<(long Done, long Total)>(p =>
                        {
                            long mb = p.Done / (10 * 1024 * 1024);
                            if (mb == lastMb) return;
                            lastMb = mb;
                            stderr.WriteLine($"downloading FFmpeg {FfmpegInstaller.Pinned.Version}: {Fmt.Bytes(p.Done)} of {Fmt.Bytes(p.Total)}");
                        });
                        var path = await FfmpegInstaller.InstallAsync(FfmpegInstaller.Pinned, progress, ct).ConfigureAwait(false);
                        if (json) Write(stdout, new JsonObject { ["ok"] = true, ["path"] = path, ["downloaded"] = true, ["version"] = FfmpegInstaller.Pinned.Version });
                        else stdout.WriteLine($"Installed FFmpeg {FfmpegInstaller.Pinned.Version}: {path}");
                        return Automation.ExitOk;
                    }
                    throw new AutomationException("usage", "Usage: CtxDrop.exe ffmpeg [status|install] [--json]", Automation.ExitUsage);
                }

                case "libreoffice":
                {
                    var r = Automation.OfficeStatus(settings);
                    if (json) Write(stdout, r);
                    else stdout.WriteLine(r["found"]!.GetValue<bool>() ? $"LibreOffice: {r["path"]}" : $"LibreOffice is not installed. To install it, run: winget install {OfficeLocator.WingetId}");
                    return r["found"]!.GetValue<bool>() ? Automation.ExitOk : Automation.ExitNeedsOffice;
                }

                case "language":
                {
                    var r = opts.Rest.Count > 0 ? Automation.SetLanguage(opts.Rest[0]) : Automation.LanguageInfo(settings);
                    if (json) Write(stdout, r);
                    else
                    {
                        stdout.WriteLine($"language: {r["setting"]} (active: {r["active"]})");
                        if (opts.Rest.Count == 0)
                            foreach (var l in r["available"]!.AsArray()) stdout.WriteLine($"  {l!["code"],-8} {l["native_name"]}");
                    }
                    return Automation.ExitOk;
                }

                case "backups":
                {
                    var sub = opts.Rest.Count > 0 ? opts.Rest[0].ToLowerInvariant() : "list";
                    if (sub is "restore" or "delete")
                    {
                        if (opts.Rest.Count < 2)
                            throw new AutomationException("usage", $"Usage: CtxDrop.exe backups {sub} <batch-id|latest>", Automation.ExitUsage);
                        var batch = BackupStore.Find(settings, opts.Rest[1])
                            ?? throw new AutomationException("not_found", $"No backup batch matches '{opts.Rest[1]}'.", Automation.ExitFailed);
                        if (sub == "restore")
                        {
                            var lines = BackupStore.Restore(batch);
                            if (json) Write(stdout, new JsonObject { ["batch"] = batch.Id, ["lines"] = new JsonArray(lines.Select(l => (JsonNode?)JsonValue.Create(l)).ToArray()) });
                            else foreach (var l in lines) stdout.WriteLine(l);
                        }
                        else
                        {
                            BackupStore.Delete(batch);
                            if (json) Write(stdout, new JsonObject { ["deleted"] = batch.Id });
                            else stdout.WriteLine($"deleted backup {batch.Id}");
                        }
                        return Automation.ExitOk;
                    }
                    var all = BackupStore.List(settings);
                    if (json)
                    {
                        var arr = new JsonArray();
                        foreach (var b in all)
                            arr.Add(new JsonObject
                            {
                                ["id"] = b.Id, ["created_utc"] = b.CreatedUtc, ["action"] = b.ActionId,
                                ["status"] = b.Status, ["inputs"] = b.Inputs.Count, ["outputs"] = b.Outputs.Count,
                                ["bytes"] = BackupStore.SizeOf(b),
                            });
                        Write(stdout, new JsonObject { ["root"] = BackupStore.Root(settings), ["batches"] = arr });
                    }
                    else
                    {
                        stdout.WriteLine($"backups: {BackupStore.Root(settings)}");
                        if (all.Count == 0) stdout.WriteLine("  (none — CtxDrop makes a backup when a run creates files)");
                        foreach (var b in all)
                            stdout.WriteLine($"  {b.Id}  {b.CreatedUtc.ToLocalTime():yyyy-MM-dd HH:mm}  {b.ActionTitle}  [{b.Status}]  {b.Inputs.Count} in, {b.Outputs.Count} out");
                    }
                    return Automation.ExitOk;
                }

                case "undo":
                {
                    var batch = BackupStore.Find(settings, opts.Rest.Count > 0 ? opts.Rest[0] : "latest")
                        ?? throw new AutomationException("not_found", "There is nothing to undo: no completed run has a backup batch.", Automation.ExitFailed);
                    var lines = BackupStore.Restore(batch);
                    if (json) Write(stdout, new JsonObject { ["batch"] = batch.Id, ["lines"] = new JsonArray(lines.Select(l => (JsonNode?)JsonValue.Create(l)).ToArray()) });
                    else foreach (var l in lines) stdout.WriteLine(l);
                    return Automation.ExitOk;
                }

                case "mcp":
                    await McpServer.RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput(), settings, ct).ConfigureAwait(false);
                    return Automation.ExitOk;
            }
            throw new AutomationException("usage", $"'{opts.Command}' is not a known command. For help, run: CtxDrop.exe help", Automation.ExitUsage);
        }
        catch (AutomationException ex)
        {
            Fail(ex.Code, ex.Message);
            return ex.ExitCode;
        }
        catch (BackupStore.RestoreBlockedException ex)
        {
            Fail("restore_blocked", ex.Message);
            return Automation.ExitFailed;
        }
        catch (ToolException ex)
        {
            Fail("failed", ex.Message);
            return Automation.ExitFailed;
        }
        catch (OperationCanceledException)
        {
            Fail("canceled", "Canceled.");
            return Automation.ExitFailed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException)
        {
            if (!sortPreview) Log.Error("CLI", ex);
            Fail("failed", ex.Message);
            return Automation.ExitFailed;
        }

        void Fail(string code, string message)
        {
            if (json) Write(stdout, Automation.Error(code, message));
            stderr.WriteLine("error: " + message);
        }

        void PrintResults(JsonObject r)
        {
            foreach (var res in r["results"]!.AsArray())
            {
                var status = (string)res!["status"]!;
                foreach (var o in res["outputs"]!.AsArray()) stdout.WriteLine(o!.GetValue<string>());
                if (res["text"] is { } t) stdout.WriteLine(t.GetValue<string>());
                if (status is "failed" or "skipped" or "canceled")
                    stderr.WriteLine($"{status}: {string.Join(", ", res["inputs"]!.AsArray().Select(x => (string?)x))}: {res["message"]}");
            }
        }

        void PrintChains(TextWriter w, JsonArray chains, string? header = "Chains:")
        {
            if (chains.Count == 0) return;
            if (header != null) w.WriteLine("\n" + header);
            foreach (var c in chains)
            {
                var steps = string.Join(" -> ", c!["steps"]!.AsArray().Select(s => (string?)s!["title"] ?? (string)s["action"]!));
                w.WriteLine($"  {(string)c["name"]!}  {steps}");
            }
        }
    }

    static void Write(TextWriter w, JsonNode node)
    {
        w.WriteLine(node.ToJsonString(Automation.Json));
        w.Flush();
    }

    sealed record Options(string Command, List<string> Rest, Dictionary<string, string> Params, string? OutDir, bool Json, bool Force, bool IncludeOutputManifest, bool SkipExisting, bool Restricted, List<string> AllowedRoots);

    static Options Parse(IReadOnlyList<string> args)
    {
        var rest = new List<string>();
        var ps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var allowedRoots = new List<string>();
        bool restricted = false;
        string? outDir = null;
        bool json = false, force = false, literal = false, manifest = false, skipExisting = false;
        for (int i = 1; i < args.Count; i++)
        {
            var a = args[i];
            if (literal) { rest.Add(a); continue; }
            switch (a)
            {
                case "--": literal = true; break;
                case "--restricted": restricted = true; break;
                case "--allow-root":
                    if (i + 1 >= args.Count || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                        throw new AutomationException("usage", "--allow-root must have an absolute directory path.", Automation.ExitUsage);
                    allowedRoots.Add(args[++i]);
                    break;
                case "--json": json = true; break;
                case "--skip-existing": skipExisting = true; break;
                case "--force": force = true; break;
                case "--output-manifest": manifest = true; break;
                case "--gui": break;
                case "--set" or "-p":
                {
                    if (i + 1 >= args.Count)
                        throw new AutomationException("usage", "--set must have a value: --set key=value.", Automation.ExitUsage);
                    var kv = args[++i];
                    int eq = kv.IndexOf('=');
                    if (eq <= 0) throw new AutomationException("usage", $"--set must have the form key=value. You gave '{kv}'.", Automation.ExitUsage);
                    ps[kv[..eq].Trim()] = kv[(eq + 1)..];
                    break;
                }
                case "--out-dir" or "-o":
                    if (i + 1 >= args.Count)
                        throw new AutomationException("usage", "--out-dir must have a folder path.", Automation.ExitUsage);
                    outDir = args[++i];
                    break;
                default:
                    if (a.StartsWith("--set=", StringComparison.Ordinal) || a.StartsWith("--out-dir=", StringComparison.Ordinal))
                    {
                        var v = a[(a.IndexOf('=') + 1)..];
                        if (a.StartsWith("--out-dir=", StringComparison.Ordinal)) outDir = v;
                        else
                        {
                            int eq = v.IndexOf('=');
                            if (eq <= 0) throw new AutomationException("usage", $"--set must have the form key=value. You gave '{v}'.", Automation.ExitUsage);
                            ps[v[..eq].Trim()] = v[(eq + 1)..];
                        }
                    }
                    else if (a.StartsWith("--", StringComparison.Ordinal) && a.IndexOfAny(['\\', ':']) < 0)
                        throw new AutomationException("usage", $"'{a}' is not a known option. For help, run: CtxDrop.exe help", Automation.ExitUsage);
                    else rest.Add(a);
                    break;
            }
        }
        return new Options(args.Count > 0 ? args[0].Trim().ToLowerInvariant() : "help", rest, ps, outDir, json, force, manifest, skipExisting, restricted, allowedRoots);
    }

    public static string Guide()
    {
        using var s = typeof(Cli).Assembly.GetManifestResourceStream("CtxDrop.AI.md");
        if (s is null) return HelpText;
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    public static string HelpText => $"""
        CtxDrop {Automation.Version}: drop files and select an action for them.

        Interactive
          CtxDrop.exe                      floating drop target
          CtxDrop.exe <files or folders>   action menu for those files

        Scripting and AI agents (plain text, or one JSON object with --json)
          CtxDrop.exe actions [--json] [files…]        list actions (with files, only the actions that can use them)
          CtxDrop.exe detect  [--json] <files…>        file type of each file (from the content, not only the extension)
          CtxDrop.exe sort-preview [--json] [--] <files...>  suggest categories from bounded local evidence; no moves
          CtxDrop.exe plan <action-id> [--set key=value] [--out-dir DIR] [--skip-existing] [--json] <files>
          CtxDrop.exe run <action-id> [--set key=value]… [--out-dir DIR] [--skip-existing] [--json [--output-manifest]] <files…>
                                                       run an action and show the files that it made
          CtxDrop.exe chains [--json]                  list the saved action chains and their steps
          CtxDrop.exe run-chain <name> [--out-dir DIR] [--json] <files…>
                                                       run a saved chain: its steps run in sequence,
                                                       and the outputs of each step go to the next step
          CtxDrop.exe ffmpeg [status|install] [--json]  find FFmpeg, or download the known build
          CtxDrop.exe libreoffice [--json]              find LibreOffice (for document conversions)
          CtxDrop.exe deps [--json]                     packs and the tools they need: what is installed and what is missing
          CtxDrop.exe language [auto|<code>] [--json]   show or set the UI language
          CtxDrop.exe backups [--json]                  list the undo backups (a plain folder you manage)
          CtxDrop.exe backups restore|delete <id>       restore a batch, or delete it
          CtxDrop.exe undo [id] [--json]                undo the latest run (or one batch): restores
                                                       the original files and deletes the files that the run made
          CtxDrop.exe mcp                               Model Context Protocol server on stdin/stdout
          CtxDrop.exe mcp --restricted [--allow-root DIR]  Opt-in bounded local read mode; repeat roots
          CtxDrop.exe guide                             full guide for AI agents (Markdown)
          CtxDrop.exe context [--set key=value] <files> create a cited context bundle (JSON); optional speech and frames are off
          CtxDrop.exe search <absolute-bundle> <query>   search local bundle chunks using literal terms
          CtxDrop.exe schema <name> [absolute-bundle]    get Contacts, Action items, Line items or Risks JSON Schema, or fill literal values
          CtxDrop.exe drive-info C:\ [--json]          inspect one local fixed Windows drive without scanning its files
          CtxDrop.exe version | help

        Generated outputs do not replace existing files. If a name is in use, CtxDrop adds _2, _3… If a job fails after publishing some outputs, review them before retrying.
        Exit codes: 0 ok · 1 a job failed · 2 usage error · 3 FFmpeg needed · 4 LibreOffice needed.
        Examples:
          CtxDrop.exe run video.gif --set fps=12 --set width=360 --json "C:\clips\demo.mp4"
          CtxDrop.exe run file.hash --json a.iso b.iso
        In PowerShell, send the output to Out-String (| Out-String). Then PowerShell waits until CtxDrop completes.

        """;
}
