namespace CtxDrop.Core;

/// <summary>
/// The two ordered action-id lists that mark the menu's existing category leaves: the user's favorites
/// (<see cref="Settings.PinnedActions"/>, in pin order) and the recent actions
/// (<see cref="Settings.RecentActions"/>, newest first). The list math is pure so it
/// can be tested without a window; <see cref="RecordRun"/> is the one place a finished
/// launch is written down, and every surface (menu, CLI, MCP) reaches it through
/// <see cref="JobRunner"/>.
/// </summary>
public static class ActionLists
{
    /// <summary>How many recent actions the menu remembers.</summary>
    public const int MaxRecent = 5;

    static readonly object Gate = new();

    /// <summary>The recent list after running <paramref name="id"/>: it moves to the front,
    /// the rest keep their order, and the list is capped at <see cref="MaxRecent"/>.</summary>
    public static List<string> PushRecent(IReadOnlyList<string> current, string id)
    {
        var next = new List<string> { id };
        foreach (var other in current)
            if (other != id) next.Add(other);
        if (next.Count > MaxRecent) next.RemoveRange(MaxRecent, next.Count - MaxRecent);
        return next;
    }

    /// <summary>
    /// Cleans a stored list against the live registry: blank and unknown ids drop out,
    /// duplicates keep their first place, and the result is capped. Used when the menu
    /// loads, so an action removed by a pack change leaves the lists silently.
    /// </summary>
    public static List<string> Prune(IEnumerable<string> ids, IReadOnlySet<string> validIds, int max = int.MaxValue)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var kept = new List<string>();
        foreach (var id in ids)
        {
            if (string.IsNullOrWhiteSpace(id) || !validIds.Contains(id) || !seen.Add(id)) continue;
            kept.Add(id);
            if (kept.Count >= max) break;
        }
        return kept;
    }

    /// <summary>
    /// Records that <paramref name="actionId"/> ran: the in-memory lists on
    /// <paramref name="settings"/> move at once, and the change is saved unless nothing
    /// moved. Never throws and never blocks a run on the save: a settings write error is
    /// logged and forgotten. Settings that failed to load (a broken config, tests) are
    /// never written, as everywhere else.
    /// </summary>
    public static void RecordRun(Settings settings, string actionId, string? path = null)
    {
        try
        {
            bool changed;
            lock (Gate)
            {
                var next = PushRecent(settings.RecentActions, actionId);
                changed = settings.LastAction != actionId || !next.SequenceEqual(settings.RecentActions);
                settings.RecentActions = next;
                settings.LastAction = actionId;
            }
            if (!changed || settings.LoadFailed) return;
            var saved = SettingsStore.Update(s =>
            {
                s.RecentActions = PushRecent(s.RecentActions, actionId);
                s.LastAction = actionId;
            }, path);
            if (saved is { } why) Log.Error($"Recording the recent action wasn't saved: {why}");
        }
        catch (Exception ex)
        {
            Log.Error($"Recording the recent action {actionId} failed", ex);
        }
    }
}
