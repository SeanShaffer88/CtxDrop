namespace CtxDrop.Core;

/// <summary>The configured output policy, not a guarantee of a file's final path.
/// Older records without a policy may prove only an explicit fixed directory.</summary>
public sealed record RunOutputRoute(string Location, string? Value)
{
    internal static RunOutputRoute? FromSettings(Settings settings) => settings.OutputLocation switch
    {
        "beside" => new("beside", null),
        "subfolder" when !string.IsNullOrWhiteSpace(settings.SubfolderName)
            && Path.GetFileName(settings.SubfolderName) == settings.SubfolderName
            && settings.SubfolderName is not ("." or "..")
            => new("subfolder", settings.SubfolderName),
        "folder" when !string.IsNullOrWhiteSpace(settings.OutputFolder)
            => Fixed(Environment.ExpandEnvironmentVariables(settings.OutputFolder)),
        _ => null,
    };

    internal static RunOutputRoute? Fixed(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return null;
        try { return new("folder", Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        { return null; }
    }

    internal bool Matches(RunOutputRoute? other) =>
        other is not null && Location == other.Location && PathIdentity.Comparer.Equals(Value, other.Value);
}

/// <summary>Shared failed-file retry policy for the result notice and Recent Runs.
/// Only an ordinary per-file action that leaves inputs alone may replay its saved parameters.
/// A multi-input job can fail without saying which individual inputs it already used.
/// </summary>
internal static class FailedRunRetry
{
    public static bool IsSafeAction(DropAction? action) =>
        action is { Mode: ActionMode.PerFile, Run: not null, Instant: null,
            Chain: null, Descriptor: null, Selection: null }
        && !EffectLine.ChangesOriginals(action) && !SensitiveParameters.HasSensitiveParameters(action);

    public static PendingRun? Seed(RunRecord? run, DropAction? action, Settings settings,
        Func<string, InputFingerprint>? probe = null, IReadOnlySet<string>? shownFailures = null)
    {
        if (run is null || run.RequiresPrivateInput || !IsSafeAction(action)
            || action!.Id != run.ActionId || run.Parameters is null
            || SensitiveParameters.HasSensitiveParameters(run.ActionId, run.Parameters)) return null;

        if (run.MixedOutputRoute) return null;
        var route = run.OutputRoute ?? RunOutputRoute.Fixed(run.OutputDir);
        if (route is null || !route.Matches(RunOutputRoute.FromSettings(settings))) return null;
        probe ??= InputFingerprint.Take;
        var paths = new Dictionary<string, InputFingerprint>(PathIdentity.Comparer);
        foreach (var group in run.Files.Where(file => !string.IsNullOrWhiteSpace(file.InputPath))
                     .GroupBy(file => file.InputPath, PathIdentity.Comparer))
        {
            // Ambiguous or contradictory history is not proof that only a failure ran.
            if (group.Count() != 1) continue;
            var file = group.First();
            if (file.State == RunFileState.Failed && Path.IsPathFullyQualified(file.InputPath)
                && (shownFailures is null || shownFailures.Contains(file.InputPath))
                && file.Fingerprint.Size >= 0 && probe(file.InputPath).Matches(file.Fingerprint))
                paths.Add(file.InputPath, file.Fingerprint);
        }
        if (paths.Count == 0) return null;
        return new PendingRun
        {
            ActionId = run.ActionId,
            Paths = [.. paths.Keys],
            Parameters = new Dictionary<string, string>(run.Parameters),
            RetryInputs = paths,
            RetryRoute = route,
        };
    }

    public static List<InputItem> Revalidate(PendingRun seed, DropAction? action, Settings settings, IEnumerable<InputItem> targets,
        Func<string, InputFingerprint>? probe = null)
    {
        if (seed.RetryInputs is not { } expected || !IsSafeAction(action) || action!.Id != seed.ActionId
            || seed.RetryRoute is not { } route || !route.Matches(RunOutputRoute.FromSettings(settings)))
            return [];
        probe ??= InputFingerprint.Take;
        return targets.Where(item => item.Readable && expected.TryGetValue(item.Path, out var fingerprint)
            && fingerprint.Size >= 0 && probe(item.Path).Matches(fingerprint)).ToList();
    }
}
