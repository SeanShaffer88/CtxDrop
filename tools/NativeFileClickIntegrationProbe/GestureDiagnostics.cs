using System.Runtime.ExceptionServices;

internal sealed record LeaseDiagnostics(string Phase, int RequestedInputs, int AcceptedInputs, ushort[] OwnedKeysDown,
    bool OwnedMouseDown, bool ReleaseAttempted, bool Released, string? ReleaseKind, int LastSendError, Dictionary<string, bool>? KnownStates);
internal sealed record GestureResult(LeaseDiagnostics BeforeCleanup, LeaseDiagnostics AfterCleanup, string? PrimaryError, string? CleanupError);
internal sealed record DesktopBootstrapEvidence(long Window, uint ProcessId, string ClassName, string path, int[] RuntimeId);

internal static class GestureDiagnostics
{
    internal static DesktopBootstrapEvidence BootstrapEvidence(ShellForeground foreground, string path, int[] runtimeId) =>
        new(foreground.Window.ToInt64(), foreground.ProcessId, foreground.ClassName, path, runtimeId);

    internal static bool NeedsCleanup(int ownedKeys, bool ownedMouse) => ownedKeys != 0 || ownedMouse;

    internal static async Task Execute(Func<Task> primary, Func<ValueTask> cleanup, Func<LeaseDiagnostics> snapshot, Action<GestureResult> retain)
    {
        Exception? primaryError = null, cleanupError = null;
        try { await primary(); } catch (Exception error) { primaryError = error; }
        var before = snapshot();
        try { await cleanup(); } catch (Exception error) { cleanupError = error; }
        finally { retain(new(before, snapshot(), primaryError?.ToString(), cleanupError?.ToString())); }
        if (primaryError is not null && cleanupError is not null) throw new AggregateException("Gesture and owned-input cleanup both failed.", primaryError, cleanupError);
        if (primaryError is not null) ExceptionDispatchInfo.Capture(primaryError).Throw();
        if (cleanupError is not null) ExceptionDispatchInfo.Capture(cleanupError).Throw();
    }
}
