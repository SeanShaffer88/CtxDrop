namespace CtxDrop.Core;

public enum ParamKind { Int, Number, Time, Bool, Choice }

public sealed record ParamDef(
    string Key, string Label, ParamKind Kind, string Default,
    double Min = 0, double Max = 0, string[]? Choices = null, bool Optional = false, string? Hint = null,
    string[]? ChoiceLabels = null)
{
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

    public string FfmpegExe => Tools.Ffmpeg ?? throw new ToolException("FFmpeg isn't installed.");
    public string OfficeExe => Tools.Office ?? throw new ToolException("LibreOffice isn't installed.");

    public void Skip(string why) { Skipped = true; Message = why; }

    /// <summary>name.ext beside the input; adds the suffix only when the extension wouldn't change.</summary>
    public OutputTarget NewOutput(string ext, string suffixIfSameExt) =>
        Add(Planner.Reserve(Item.Dir, Item.Stem + (string.Equals(ext, Item.Ext, StringComparison.OrdinalIgnoreCase) ? suffixIfSameExt : ""), ext));

    public OutputTarget NewSuffixed(string suffix, string ext) => Add(Planner.Reserve(Item.Dir, Item.Stem + suffix, ext));

    public OutputTarget NewFolder(string suffix) => Add(Planner.Reserve(Item.Dir, Item.Stem + suffix, "", folder: true));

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

/// <summary>Runs actions with a shared concurrency limit and the validate → run → verify → commit pipeline.</summary>
public sealed class JobRunner(int maxParallel)
{
    readonly SemaphoreSlim _gate = new(Math.Clamp(maxParallel, 1, 16));

    public async Task<JobResult> RunAsync(DropAction action, IReadOnlyList<InputItem> items,
        IReadOnlyDictionary<string, string> parameters, Settings settings, Tools tools,
        IProgress<double> progress, CancellationToken ct,
        IProgress<(int Completed, int Total, string? Current)>? batchProgress = null)
    {
        try { await _gate.WaitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { return JobResult.Canceled; }

        var ctx = new JobContext
        {
            Items = items, Params = parameters, Settings = settings, Tools = tools,
            Progress = progress, BatchProgress = batchProgress, Planner = new OutputPlanner(settings),
        };
        try
        {
            progress.Report(0);
            if (action.Run is null) throw new InvalidOperationException($"{action.Id} has no run handler");
            await Task.Run(() => action.Run(ctx, ct), ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            foreach (var t in ctx.Targets) OutputPlanner.Commit(t);
            var outputs = ctx.Targets.Select(t => t.FinalPath).ToList();
            var msg = ctx.Message;
            if (ctx.Targets.Any(t => t.Fallback))
                msg = Join(msg, $"Source folder isn't writable, saved to {Path.GetDirectoryName(outputs[0])}");
            progress.Report(1);
            var status = ctx.Skipped && outputs.Count == 0 ? JobStatus.Skipped : JobStatus.Done;
            return new JobResult(status, outputs, msg, ctx.ClipboardText);
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            return JobResult.Canceled;
        }
        catch (Exception ex)
        {
            Log.Error($"{action.Id} failed on {items[0].Path}", ex);
            return new JobResult(JobStatus.Failed, [], Friendly(ex), null);
        }
        finally
        {
            foreach (var t in ctx.Targets)
            {
                if (!t.Committed) OutputPlanner.Discard(t);
                OutputPlanner.Release(t);
            }
            _gate.Release();
        }
    }

    static string Join(string? a, string b) => string.IsNullOrEmpty(a) ? b : $"{a} · {b}";

    public static string Friendly(Exception ex) => ex switch
    {
        ToolException => ex.Message,
        IOException io when io.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027) => "Out of disk space.",
        IOException io when io.HResult == unchecked((int)0x80070020) => "The file is in use by another program.",
        UnauthorizedAccessException => "Access denied: " + ex.Message,
        FileNotFoundException => "The file no longer exists.",
        _ => ex.Message,
    };
}
