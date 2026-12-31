namespace CtxDrop.Core;

/// <summary>The broad external extraction route is intentionally unavailable until
/// archive manifest, tool identity, bounded execution and final output are proved.</summary>
internal static class ArchiveExtractionGate
{
    internal const string ActionId = "archive.extract7z";
    internal const string Reason = "7-Zip extraction is paused for safety until archive contents and complete output can be verified. Use the supported ZIP or TAR routes.";

    internal static bool IsExtraction(string? id) => string.Equals(id, ActionId, StringComparison.OrdinalIgnoreCase);

    // Change availability only after the full independent archive gates pass.
    // Never change IsExtraction to reopen the route.
    internal static bool IsBlocked(string? id) => IsExtraction(id);

    // Keep this independent of the availability gate, so a future qualified route
    // cannot accidentally inherit the generic external-tool warning-success policy.
    internal static void RequireCompleteProcess(ProcessResult result, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (result.Stalled || result.ExitCode != 0)
            throw new ToolException("7-Zip did not complete extraction successfully. No result was published.");
    }
}

/// <summary>One refusal contract shared by menu, planning, jobs and saved chains.
/// The existing subtitle reason and IDs are preserved.</summary>
internal static class ActionSafetyGate
{
    internal static string? Refusal(string? id) => ArchiveExtractionGate.IsBlocked(id)
        ? ArchiveExtractionGate.Reason
        : id is not null && SubtitleConversionGate.IsBlocked(id) ? SubtitleConversionGate.Reason : null;

    internal static string? Refusal(ChainDef chain) =>
        chain.Steps.Select(step => Refusal(step.ActionId)).FirstOrDefault(reason => reason is not null);

    internal static string? Refusal(DropAction action) =>
        Refusal(action.Id) ?? (action.Chain is { } chain ? Refusal(chain) : null);

    internal static string? UiRefusal(DropAction action) => Refusal(action) switch
    {
        ArchiveExtractionGate.Reason => Loc.T("archive.extractPaused", "7-Zip extraction is paused for safety until archive contents and complete output can be verified. Use the supported ZIP or TAR routes."),
        var reason => reason
    };
}
