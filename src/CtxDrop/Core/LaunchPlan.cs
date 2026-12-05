namespace CtxDrop.Core;

public enum LaunchMode { DropTarget, Menu }

/// <summary>
/// Decides what a launch does. Paths (from dragging onto the exe, Send To, or a forwarded
/// second instance) go straight to the action menu; no paths opens the floating drop target.
/// </summary>
public sealed record LaunchPlan(LaunchMode Mode, IReadOnlyList<string> Paths)
{
    public static LaunchPlan From(IReadOnlyList<string> args)
    {
        var paths = args.Where(a => !string.IsNullOrWhiteSpace(a) && !IsSwitch(a)).ToList();
        return paths.Count == 0 ? new(LaunchMode.DropTarget, []) : new(LaunchMode.Menu, paths);
    }

    // Explorer always passes absolute paths, so only "--x" / "/x" with no path separators count as switches.
    static bool IsSwitch(string a) =>
        (a.StartsWith("--", StringComparison.Ordinal) || (a.StartsWith('/') && a.Length > 1))
        && a.IndexOfAny(['\\', ':']) < 0;
}
