namespace CtxDrop.Core;

/// <summary>Keep the standalone conversion ID and parameters without exposing an unqualified writer.</summary>
internal static class SubtitleConversionGate
{
    internal const string ActionId = "sub.convert";
    internal const string Reason = "Subtitle format conversion is paused until CtxDrop can save the converted file safely. You can still change subtitle timing.";

    internal static bool IsBlocked(string id) => id.Equals(ActionId, StringComparison.OrdinalIgnoreCase);

    internal static bool IsBlocked(DropAction action) =>
        IsBlocked(action.Id) || action.Chain?.Steps.Any(step => IsBlocked(step.ActionId)) == true;
}
