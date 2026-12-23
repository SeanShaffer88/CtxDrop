namespace CtxDrop.Core;

public enum ParamKind { Int, Number, Time, Bool, Choice, Text }

[method: System.Text.Json.Serialization.JsonConstructor]
public sealed record ParamDef(
    string Key, string Label, ParamKind Kind, string Default,
    double Min = 0, double Max = 0, string[]? Choices = null, bool Optional = false, string? Hint = null,
    string[]? ChoiceLabels = null, bool Sensitive = false)
{
    /// <summary>Preserves the original binary constructor used by already compiled action packs.</summary>
    public ParamDef(string Key, string Label, ParamKind Kind, string Default, double Min, double Max,
        string[]? Choices, bool Optional, string? Hint, string[]? ChoiceLabels)
        : this(Key, Label, Kind, Default, Min, Max, Choices, Optional, Hint, ChoiceLabels, false) { }

    /// <summary>Preserves the original ten-field deconstruction contract.</summary>
    public void Deconstruct(out string key, out string label, out ParamKind kind, out string @default,
        out double min, out double max, out string[]? choices, out bool optional, out string? hint, out string[]? choiceLabels)
    { key=Key;label=Label;kind=Kind;@default=Default;min=Min;max=Max;choices=Choices;optional=Optional;hint=Hint;choiceLabels=ChoiceLabels; }

    /// <summary>English label for a choice value (the value itself when there are no labels).</summary>
    public string ChoiceLabel(string value) =>
        Choices is { } c && ChoiceLabels is { } l && Array.IndexOf(c, value) is var i and >= 0 && i < l.Length ? l[i] : value;
}

/// <summary>Everything one action invocation needs: its input(s), parameters, tools and output reservations.</summary>
public sealed class JobContext
{
    public required IReadOnlyList<InputItem> Items { get; init; }
    public InputItem Item => Items[0];
    public required IReadOnlyDictionary<string, string> Params { get; init; }
    public required Settings Settings { get; init; }
    public required Tools Tools { get; init; }
    public required IProgress<double> Progress { get; init; }
    public IProgress<(int Completed, int Total, string? Current)>? BatchProgress { get; init; }
    public required OutputPlanner Planner { get; init; }

    internal List<OutputTarget> Targets { get; } = [];
    public string? Message { get; set; }
    public string? ClipboardText { get; set; }
    public bool Skipped { get; private set; }

    public string FfmpegExe => Tools.Ffmpeg ?? throw new ToolException("FFmpeg is not installed.");
    public string OfficeExe => Tools.Office ?? throw new ToolException("LibreOffice is not installed.");

    public void Skip(string why) { Skipped = true; Message = why; }

    /// <summary>name.ext beside the input; adds the suffix only when the extension wouldn't change.</summary>
    public OutputTarget NewOutput(string ext, string suffixIfSameExt)
    {
        var name = PlannedName.FromOutput(Item, ext, suffixIfSameExt);
        return Add(Planner.Reserve(Item.Dir, name.Stem, name.Ext));
    }

    public OutputTarget NewSuffixed(string suffix, string ext)
    {
        var name = PlannedName.FromSuffix(Item, suffix, ext);
        return Add(Planner.Reserve(Item.Dir, name.Stem, name.Ext));
    }

    public OutputTarget NewFolder(string suffix)
    {
        var name = PlannedName.FolderOf(Item, suffix);
        return Add(Planner.Reserve(Item.Dir, name.Stem, name.Ext, folder: true));
    }

    internal OutputTarget NewReviewedFolder(string directory, string final, FileIdentity identity) => Add(Planner.ReserveReviewedFolder(directory, final, identity));

    public OutputTarget NewOutputIn(string dir, string stem, string ext, bool folder = false) => Add(Planner.Reserve(dir, stem, ext, folder));

    /// <summary>Abandons a reserved output (e.g. the result turned out larger than the original).</summary>
    public void Drop(OutputTarget t)
    {
        OutputPlanner.Discard(t);
        OutputPlanner.Release(t);
        Targets.Remove(t);
    }

    OutputTarget Add(OutputTarget t) { Targets.Add(t); return t; }

    public string Str(string key) => Params.TryGetValue(key, out var v) ? v : "";
    public int Int(string key, int fallback) => int.TryParse(Str(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;
    public double Num(string key, double fallback) => double.TryParse(Str(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;
    public double? Time(string key) => Ffmpeg.TryParseTime(Str(key), out var t) ? t : null;
    public bool Bool(string key) => Str(key) == "true";
    public void ReportBatchProgress(int completed, string? current = null) =>
        BatchProgress?.Report((Math.Clamp(completed, 0, Items.Count), Items.Count, current));
}

/// <summary>
/// The progress one run reports to its caller. Handlers report real progress when they can;
/// this tracker guarantees the bar still moves for the many that can't — left alone it creeps
/// toward 90% the longer the run goes (half-way there every 20 seconds, so it moves early
/// without ever faking completion) — and it never lets the number go backwards.
/// </summary>
sealed class ProgressTracker : IProgress<double>, IDisposable
{
    readonly IProgress<double> _inner;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly System.Threading.Timer _timer;
    readonly object _lock = new();
    double _current;
    volatile bool _done;

    public ProgressTracker(IProgress<double> inner)
    {
        _inner = inner;
        _timer = new System.Threading.Timer(_ => Creep(), null, 250, 250);
    }

    void Creep()
    {
        if (_done) return;
        Report(0.9 * (1 - Math.Pow(0.5, _clock.Elapsed.TotalSeconds / 20.0)));
    }

    public void Report(double value)
    {
        if (_done && value < 1) return;
        value = Math.Clamp(value, 0, 1);
        // The report to the caller happens inside the lock: the creep timer and a handler
        // report from different threads, and deciding under the lock but reporting after it
        // would let a smaller value be delivered after a larger one — the bar would jump back.
        lock (_lock)
        {
            if (value <= _current) return;
            _current = value;
            _inner.Report(value);
        }
    }

    public void Complete()
    {
        Report(1);
        _done = true;
    }

    public void Dispose()
    {
        _done = true;
        _timer.Dispose();
    }
}

/// <summary>Runs actions with a shared concurrency limit and the validate → run → verify → commit pipeline.</summary>
public sealed class JobRunner(int maxParallel)
{
    readonly SemaphoreSlim _gate = new(Math.Clamp(maxParallel, 1, 16));

    public Task<JobResult> RunAsync(DropAction action, IReadOnlyList<InputItem> items,
        IReadOnlyDictionary<string, string> parameters, Settings settings, Tools tools,
        IProgress<double> progress, CancellationToken ct,
        IProgress<(int Completed, int Total, string? Current)>? batchProgress = null,
        string? runId = null) =>
        RunAsync(action, items, parameters, settings, tools, progress, ct, batchProgress, runId, allowOutputFallback: true);

    internal async Task<JobResult> RunAsync(DropAction action, IReadOnlyList<InputItem> items,
        IReadOnlyDictionary<string, string> parameters, Settings settings, Tools tools,
        IProgress<double> progress, CancellationToken ct,
        IProgress<(int Completed, int Total, string? Current)>? batchProgress, string? runId, bool allowOutputFallback,
        bool skipExisting = false, List<OutputManifest.Evidence>? outputEvidence = null)
    {
        if (SubtitleConversionGate.IsBlocked(action))
            return new JobResult(JobStatus.Failed, [], SubtitleConversionGate.Reason, null);
        try { await _gate.WaitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { return JobResult.Canceled; }
        using var capacity = new GateLease(_gate);
        using var privacy = SensitiveParameters.BeginRun(action, parameters);

        // The journal: this job's place in its run's record. This method is the one
        // choke point every surface runs through (menu, watch, CLI, MCP), so the
        // record covers them all. Each input enters as uncertain and settles when
        // the job's verified result is known, so a crash mid-run leaves an accurate
        // record behind. Recording never fails a run: the store logs and moves on.
        var journalId = runId ?? Guid.NewGuid().ToString("N");
        // Do not write a resumable entry that would silently retry with the default
        // keep-both policy; committed outputs still receive their normal undo receipts.
        if (!skipExisting)
            RunHistory.JobStarted(journalId, action, parameters, OutputDirFor(settings), items, RunOutputRoute.FromSettings(settings));
        JobResult Finish(JobResult result, IReadOnlyList<BackupOutput>? evidence = null, bool uncertainEffects = false)
        {
            result = SensitiveParameters.SafeResult(result);
            if (!skipExisting) RunHistory.JobFinished(journalId, items, result, evidence, uncertainEffects);
            return result;
        }

        if (settings.LowMemoryMode
            && new PerformanceGuard(PerformanceLimits.FromSettings(settings)).CheckItems(items) is { } warning)
            return Finish(new JobResult(JobStatus.Failed, [], warning, null));

        var planner = new OutputPlanner(settings, allowOutputFallback && action.Id != MsiPackageSummary.ActionId) { SkipExisting = skipExisting };
        var skippedResult = new JobResult(JobStatus.Skipped, [], ExistingOutputException.Reason, null);
        if (skipExisting)
        {
            try
            {
                var item = items.Single();
                var name = action.PlannedOutput?.Invoke(item, parameters)
                    ?? throw new ToolException("Skip-existing requires a known output name.");
                var path = OutputPlanner.PreferredPath(planner.ConfiguredDir(item.Dir), name);
                if (OutputPlanner.DestinationExists(path) || OutputPlanner.IsReserved(path)) return skippedResult;
            }
            catch (Exception ex) when (ex is ToolException or ArgumentException or IOException or UnauthorizedAccessException)
            {
                var failure = JobFailure.FromException(ex);
                return Finish(new JobResult(JobStatus.Failed, [], failure.Message, null, failure));
            }
        }

        // Pre-flight: nothing has touched a file yet, and a failed check keeps it that way.
        if (Preflight.Check(action, items, settings, tools, planner) is { } refusal)
            return Finish(new JobResult(JobStatus.Failed, [], refusal, null));

        // The job starts here, from every surface (menu, CLI and MCP all run through
        // this method), so it counts as a recent action. Recording never fails a run.
        if (!skipExisting) ActionLists.RecordRun(settings, action.Id);

        // Every run gets moving progress, even when its handler can't report any itself.
        using var tracker = new ProgressTracker(progress);
        var ctx = new JobContext
        {
            Items = items, Params = parameters, Settings = settings, Tools = tools,
            Progress = tracker, BatchProgress = batchProgress, Planner = planner,
        };

        // The run's backup batch. Inputs are fingerprinted for every run; they are copied
        // only when the action may touch them (custom actions), because the pipeline's own
        // handlers never write to inputs. The batch reaches disk only when there is
        // something to undo or to inspect afterwards.
        var batch = BackupStore.Begin(settings, action);
        foreach (var item in items) BackupStore.RecordInput(batch, item.Path, action.MayTouchInputs);
        var inputsBackedUp = batch.Inputs.Any(i => i.BackupFile is not null);

        try
        {
            tracker.Report(0);
            if (action.Run is null) throw new InvalidOperationException($"{action.Id} has no run handler");
            await Task.Run(() => action.Run(ctx, ct), ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            // Verify-after-write: every output is proven on its temporary path before any
            // of them is committed, so a bad result commits nothing and the originals stay
            // untouched. A rejected output is quarantined in the batch, not deleted.
            foreach (var t in ctx.Targets)
            {
                // A composite handler (a chain) proves and commits each step's outputs
                // itself, mid-run; those are already on disk and recorded as they are.
                if (t.Committed || t.ReviewedPreCommit is not null) continue; // Reviewed ZIP has exact private verification before commit.
                if (t.SkipExisting && OutputPlanner.DestinationExists(t.FinalPath)) throw new ExistingOutputException();
                if (await OutputVerifier.VerifyAsync(t, tools, ct).ConfigureAwait(false) is { } problem)
                {
                    BackupStore.Quarantine(batch, t);
                    batch.Status = "failed";
                    batch.Note = problem;
                    BackupStore.RecordInputResults(batch);
                    BackupStore.Save(batch);
                    Log.JobOutputRejected(action.Id);
                    bool partial = ctx.Targets.Any(target => target.Committed);
                    var priorOutput = partial ? " Some output files were already created. Review them before trying again." : "";
                    return Finish(new JobResult(JobStatus.Failed, [],
                        $"The result is not correct: {problem} CtxDrop put the result in the backup folder. Your original file did not change.{priorOutput}", null), uncertainEffects: partial);
                }
            }

            foreach (var t in ctx.Targets)
                if (!t.Committed)
                {
                    if (t.ReviewedPreCommit is { } verify)
                    {
                        await verify(ct).ConfigureAwait(false);
                        ct.ThrowIfCancellationRequested();
                    }
                    OutputPlanner.Commit(t);
                }
            var outputs = ctx.Targets.Select(t => t.FinalPath).ToList();
            var msg = ctx.Message;
            if (ctx.Targets.Any(t => t.Fallback))
                msg = Join(msg, $"CtxDrop cannot write to the source folder. It saved the result to {Path.GetDirectoryName(outputs[0])}");
            tracker.Complete();
            var status = ctx.Skipped && outputs.Count == 0 ? JobStatus.Skipped : JobStatus.Done;

            if (outputs.Count > 0 || (inputsBackedUp && status == JobStatus.Done))
            {
                if (skipExisting) ActionLists.RecordRun(settings, action.Id);
                BackupStore.RecordOutputs(batch, ctx.Targets.Where(t => t.Committed));
                BackupStore.Save(batch);
                BackupStore.Prune(settings);
                // Return only evidence from this successful job, measured after publication
                // under the ordinary backup/undo handle. Do not reopen paths or read a journal.
                if (status == JobStatus.Done)
                    outputEvidence?.AddRange(batch.Outputs.Select(output => new OutputManifest.Evidence(
                        output.Path, output.IsFolder, output.Fingerprint?.Size, output.Sha256)));
                // The saved batch is a completed restore target; its id rides the result
                // so the done notice can offer to undo this exact run.
                return Finish(new JobResult(status, outputs, msg, ctx.ClipboardText, BackupBatchId: batch.Id), batch.Outputs);
            }
            return Finish(new JobResult(status, outputs, msg, ctx.ClipboardText));
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            if (inputsBackedUp) { batch.Status = "failed"; batch.Note = "Canceled"; BackupStore.RecordInputResults(batch); BackupStore.Save(batch); }
            // A canceled job records no verdict: its journal entries stay uncertain,
            // so a later resume asks before it retries them.
            return Finish(JobResult.Canceled);
        }
        catch (ExistingOutputException) when (skipExisting) { return skippedResult; }
        catch (Exception ex)
        {
            // A run that failed after an outside program may have touched the inputs keeps
            // its batch, so the originals can still be restored from it.
            if (inputsBackedUp) { batch.Status = "failed"; batch.Note = SensitiveParameters.Redact(Friendly(ex)); BackupStore.RecordInputResults(batch); BackupStore.Save(batch); }
            var failure = JobFailure.FromException(ex);
            Log.JobFailed(action.Id, failure.Kind, ex);
            bool partial = ctx.Targets.Any(t => t.Committed);
            var message = partial ? failure.Message + " Some output files were already created. Review them before trying again." : failure.Message;
            return Finish(new JobResult(JobStatus.Failed, [], message, null, failure), uncertainEffects: partial);
        }
        finally
        {
            foreach (var t in ctx.Targets)
            {
                if (!t.Committed) OutputPlanner.Discard(t);
                OutputPlanner.Release(t);
            }
        }
    }

    // Ownership begins immediately after WaitAsync, including early pre-flight refusals.
    sealed class GateLease(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }

    static string Join(string? a, string b) => string.IsNullOrEmpty(a) ? b : $"{a} · {b}";

    /// <summary>The one output folder a run writes to, when it has one: the fixed
    /// folder the settings name (watch runs set it for their output subfolder).
    /// Beside-the-input runs have none; their outputs name their own folders.</summary>
    // Persist the selected retry set before any handler starts. A per-file
    // journal write can still fail later; the earlier verdict is already uncertain.
    internal static bool TryPrepareRecoveryHistory(string runId, DropAction action,
        IReadOnlyDictionary<string, string> parameters, IReadOnlyList<InputItem> targets, Settings settings) =>
        RunHistory.JobStarted(runId, action, parameters, OutputDirFor(settings), targets, RunOutputRoute.FromSettings(settings));

    static string? OutputDirFor(Settings settings) =>
        settings.OutputLocation == "folder" && !string.IsNullOrWhiteSpace(settings.OutputFolder)
            ? Environment.ExpandEnvironmentVariables(settings.OutputFolder)
            : null;

    public static string Friendly(Exception ex) => JobFailure.FromException(ex).Message;
}
