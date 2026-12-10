namespace CtxDrop.UI;

/// <summary>
/// Saves a setting changed from the UI and, when it can't be saved (config.json has an error or can't be written),
/// says so once instead of silently forgetting it. Asks again only after a save has worked in between, so dragging
/// the drop target around with a broken file doesn't bring up a dialog on every move.
/// </summary>
internal static class SettingsNotice
{
    static bool _shown; // UI thread only

    /// <summary>Saves <paramref name="change"/>; returns false (after telling the user, once) if it wasn't saved.</summary>
    public static bool Remember(IWin32Window? owner, Action<Settings> change)
    {
        var why = SettingsStore.Update(change);
        if (why is null) { _shown = false; return true; }
        if (_shown) return false;
        _shown = true;
        var open = new TaskDialogButton(Loc.T("target.settings", "&Open settings file"));
        var page = new TaskDialogPage
        {
            Caption = "CtxDrop",
            Heading = Loc.T("settings.notSaved", "CtxDrop did not save this change"),
            Text = Loc.F("settings.notSavedText", "It applies until CtxDrop closes. {0}", why),
            Icon = TaskDialogIcon.Warning,
            Buttons = { open, TaskDialogButton.Close },
        };
        var clicked = owner is null ? TaskDialog.ShowDialog(page) : TaskDialog.ShowDialog(owner, page);
        if (clicked == open) ShellOps.OpenInNotepad(AppPaths.ConfigFile);
        return false;
    }
}
