namespace CtxDrop.Core;

/// <summary>
/// Saved action chains. A chain definition (<see cref="ChainDef"/>) becomes one
/// <see cref="DropAction"/> in the registry, so a chain run is one job through
/// <see cref="JobRunner"/> with one backup batch: undo restores the original inputs,
/// never a mid-chain state. Inside the run, each step's handler works on a sub-context
/// that shares the run's output planner; the step's outputs are proved and committed
/// before the next step eats them, and they join the run's own target list, so the
/// batch records every file the chain made. A step that fails or turns every file
/// away stops the chain: the files the earlier steps made are removed again, so a
/// stopped chain leaves nothing behind — the same nothing-committed rule a single
/// run has. Chains never nest: a step that names a chain is dead and drops out.
/// </summary>
public static class ActionChains
{
    /// <summary>The registry id for a chain name: "chain." plus a slug of the name.</summary>
    public static string IdFor(string name)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var c in name.Trim().ToLowerInvariant())
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9') sb.Append(c);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var slug = sb.ToString().Trim('-');
        return "chain." + (slug.Length == 0 ? "unnamed" : slug);
    }

    /// <summary>
    /// The definitions as they will actually run: steps that name an action which is
    /// gone (or menu-only, with no background handler) drop out, and a chain left with
    /// fewer than two live steps drops out — the same silent cleanup the favorites
    /// and recent lists get. The saved definitions are not changed.
    /// </summary>
    public static List<ChainDef> Live(Settings settings, IReadOnlyList<DropAction> baseActions)
    {
        var valid = baseActions.Where(a => a.Run != null && a.Chain is null)
            .Select(a => a.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var live = new List<ChainDef>();
        foreach (var def in settings.Chains)
        {
            // Do not silently remove a blocked step and run a different chain.
            if (def.Steps.Any(s => SubtitleConversionGate.IsBlocked(s.ActionId))) continue;
            var steps = def.Steps.Where(s => valid.Contains(s.ActionId)).ToList();
            if (steps.Count >= 2) live.Add(new ChainDef { Name = def.Name, Steps = steps });
        }
        return live;
    }

    /// <summary>One chain definition as a runnable action, or null when it has fewer
    /// than two live steps. The action takes the first step's accept rule and selection
    /// rule (the files enter there), runs as one batch job, and reports the needs of
    /// every step, so tool prompts and pre-flight see the whole chain.</summary>
    public static DropAction? BuildAction(ChainDef def, IReadOnlyList<DropAction> baseActions)
    {
        var byId = baseActions.Where(a => a.Run != null && a.Chain is null)
            .GroupBy(a => a.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var steps = new List<(ChainStep Step, DropAction Action)>();
        foreach (var step in def.Steps)
            if (byId.TryGetValue(step.ActionId, out var action)) steps.Add((step, action));
        if (steps.Count < 2) return null;

        var first = steps[0].Action;
        bool blocked = def.Steps.Any(step => SubtitleConversionGate.IsBlocked(step.ActionId));
        return new DropAction
        {
            Id = IdFor(def.Name),
            Title = def.Name,
            Section = Sections.File,
            Detail = string.Join(" → ", steps.Select(s => s.Action.Title)),
            Accepts = blocked ? _ => false : first.Accepts,
            Selection = first.Selection,
            Mode = ActionMode.Batch,
            NeedsFfmpeg = item => steps.Any(s => s.Action.NeedsFfmpeg(item)),
            NeedsOffice = steps.Any(s => s.Action.NeedsOffice),
            MayTouchInputs = steps.Any(s => s.Action.MayTouchInputs),
            Chain = def,
            Run = (ctx, ct) => blocked
                ? throw new ToolException(SubtitleConversionGate.Reason)
                : RunChainAsync(steps, ctx, ct),
        };
    }

    /// <summary>Every live chain in the settings, as registry actions.</summary>
    public static List<DropAction> Build(Settings settings, IReadOnlyList<DropAction> baseActions) =>
        settings.Chains.Select(def => BuildAction(def, baseActions)).OfType<DropAction>().ToList();

    /// <summary>Reports one step's slice of the chain's progress: step k owns the
    /// range [k/n, (k+1)/n), so the bar moves across steps and within each step.</summary>
    sealed class StepProgress(IProgress<double> outer, int step, int count) : IProgress<double>
    {
        public void Report(double value) => outer.Report((step + Math.Clamp(value, 0, 1)) / count);
    }

    static async Task RunChainAsync(IReadOnlyList<(ChainStep Step, DropAction Action)> steps,
        JobContext ctx, CancellationToken ct)
    {
        int n = steps.Count;
        var current = ctx.Items.ToList();
        var committed = new List<OutputTarget>();
        string? message = null, clipboard = null;
        try
        {
            for (int k = 0; k < n; k++)
            {
                var (stepDef, action) = steps[k];
                var label = $"Step {k + 1} of {n} ({action.Title})";
                ct.ThrowIfCancellationRequested();

                if (action.Id == SubtitleEmbedding.ActionId && SubtitleEmbedding.CheckSelection(current) is { } subtitleRefusal)
                    throw new ToolException($"{label}: {subtitleRefusal}.");

                var accepted = current.Where(action.Accepts).ToList();
                if (accepted.Count == 0)
                    throw new ToolException($"{label} cannot use the files that the previous step made.");
                if (action.Selection?.Invoke(accepted) is { } why)
                    throw new ToolException($"{label}: {why}.");

                // The tool gates pre-flight applies to a single run, applied per step:
                // each step's inputs differ from the chain's, so each is checked here.
                if (ctx.Tools.Ffmpeg is null && accepted.Any(action.NeedsFfmpeg))
                    throw new ToolException($"{label} needs FFmpeg, which is not installed.");
                if (ctx.Tools.Office is null && action.NeedsOffice)
                    throw new ToolException($"{label} needs LibreOffice, which is not installed.");
                if (action.RequiredCapability is var cap && cap != Capability.None
                    && (action.Descriptor?.ExeName is { } sibling
                        ? ToolResolver.ResolveSibling(cap, ctx.Settings, sibling)
                        : ToolResolver.Resolve(cap, ctx.Settings)) is null)
                {
                    var dep = ToolCatalog.For(cap);
                    throw new ToolException($"{label} needs {dep?.DisplayName ?? cap.ToString()}, which is not on this computer.");
                }

                var values = ResolveValues(ctx.Settings, action, stepDef, label);
                var groups = action.Mode == ActionMode.Batch
                    ? [accepted]
                    : accepted.Select(i => new List<InputItem> { i }).ToList();

                var stepTargets = new List<OutputTarget>();
                int skippedItems = 0;
                string? skipWhy = null;
                foreach (var group in groups)
                {
                    var sub = new JobContext
                    {
                        Items = group, Params = values, Settings = ctx.Settings, Tools = ctx.Tools,
                        Progress = new StepProgress(ctx.Progress, k, n), Planner = ctx.Planner,
                    };
                    try { await action.Run!(sub, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { Abandon(sub, committed); throw; }
                    catch (Exception ex)
                    {
                        Abandon(sub, committed);
                        throw new ToolException($"{label}: {StepReason(ex)}");
                    }
                    ct.ThrowIfCancellationRequested();
                    if (sub.Skipped)
                    {
                        skippedItems++;
                        skipWhy = sub.Message;
                        foreach (var t in sub.Targets) { OutputPlanner.Discard(t); OutputPlanner.Release(t); }
                        continue;
                    }
                    // Prove each output, then commit it, before the next step eats
                    // it — the runner's verify-then-commit, one step at a time.
                    try
                    {
                        foreach (var t in sub.Targets)
                        {
                            if (await OutputVerifier.VerifyAsync(t, ctx.Tools, ct).ConfigureAwait(false) is { } problem)
                            {
                                OutputPlanner.Discard(t);
                                OutputPlanner.Release(t);
                                throw new ToolException($"{label}: the result is not correct: {problem}");
                            }
                            OutputPlanner.Commit(t);
                            stepTargets.Add(t);
                            committed.Add(t);
                            ctx.Targets.Add(t);
                        }
                    }
                    catch (ToolException ex)
                    {
                        Abandon(sub, committed);
                        throw ex.Message.StartsWith(label, StringComparison.Ordinal) ? ex
                            : new ToolException($"{label}: {ex.Message}");
                    }
                    catch (Exception) { Abandon(sub, committed); throw; }
                    if (sub.Message != null) message = sub.Message;
                    if (sub.ClipboardText != null) clipboard = sub.ClipboardText;
                }
                ctx.Progress.Report((double)(k + 1) / n);

                if (stepTargets.Count == 0)
                {
                    if (skippedItems > 0)
                    {
                        // The step turned every file away: the chain stops here, as a
                        // skip, and what the earlier steps made goes away with it.
                        Cleanup(ctx, committed);
                        ctx.Skip($"{label} skipped: {skipWhy ?? "nothing to do."}");
                        return;
                    }
                    if (k == n - 1) break; // the last step made no files (it copied text): done
                    throw new ToolException($"{label} made no files to pass to the next step.");
                }
                if (skippedItems > 0)
                    Log.Info($"Chain step {k + 1} of {n} ({action.Title}) skipped {skippedItems} file(s); the rest went on.");

                // The next step eats what this step made, ingested and classified the
                // way a fresh drop is, folders included.
                var (items, _, _) = PathIngest.Ingest(
                    stepTargets.Select(t => t.FinalPath).ToList(), ctx.Settings.MaxFolderFiles);
                foreach (var item in items) Detector.Classify(item);
                if (items.Count == 0)
                    throw new ToolException($"{label} made no files the next step can use.");
                current = items;
            }
            ctx.Message = message;
            ctx.ClipboardText = clipboard;
        }
        catch (Exception)
        {
            Cleanup(ctx, committed);
            throw;
        }
    }

    /// <summary>The reason a step stopped, in plain words: the failure mapping's
    /// text for the failures it knows, and the step's own message (secret-redacted)
    /// for anything else — the generic line would not say why the chain stopped.</summary>
    static string StepReason(Exception ex)
    {
        var failure = JobFailure.FromException(ex);
        return failure.Kind == JobFailureKind.Unexpected && !string.IsNullOrWhiteSpace(ex.Message)
            ? SecretRedactor.Redact(ex.Message)
            : failure.Message;
    }

    /// <summary>Discards a stopped step's uncommitted outputs (its committed ones are
    /// the caller's cleanup list).</summary>
    static void Abandon(JobContext sub, List<OutputTarget> committed)
    {
        foreach (var t in sub.Targets)
            if (!committed.Contains(t)) { OutputPlanner.Discard(t); OutputPlanner.Release(t); }
    }

    /// <summary>Removes everything the chain put on disk, so a stopped chain leaves
    /// nothing behind. The targets also leave the run's list: the result must not
    /// claim outputs that no longer exist.</summary>
    static void Cleanup(JobContext ctx, List<OutputTarget> committed)
    {
        foreach (var t in committed)
        {
            try
            {
                if (t.IsFolder) { if (Directory.Exists(t.FinalPath)) Directory.Delete(t.FinalPath, recursive: true); }
                else if (File.Exists(t.FinalPath)) File.Delete(t.FinalPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error($"Chain cleanup couldn't remove {t.FinalPath}", ex);
            }
            OutputPlanner.Release(t);
            ctx.Targets.Remove(t);
        }
        committed.Clear();
    }

    /// <summary>
    /// The parameter source for one step: the saved preset the step names, when it
    /// still exists, else the action's last-used values, else its defaults — the
    /// watch's rule. Values are validated the way every surface validates them.
    /// </summary>
    static IReadOnlyDictionary<string, string> ResolveValues(Settings settings, DropAction action, ChainStep step, string label)
    {
        IReadOnlyDictionary<string, string> given =
            step.Preset is { } name
            && settings.ParameterPresets.TryGetValue(action.Id, out var presets)
            && presets.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.Ordinal)) is { } preset
                ? preset.Values
                : settings.LastParams.TryGetValue(action.Id, out var last)
                    ? last
                    : new Dictionary<string, string>();
        try { return Automation.ResolveParams(action, given); }
        catch (AutomationException ex) { throw new ToolException($"{label}: {ex.Message}"); }
    }
}
