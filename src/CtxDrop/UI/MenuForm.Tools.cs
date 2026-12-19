namespace CtxDrop.UI;

internal sealed partial class MenuForm
{
    // ── FFmpeg, settings, errors ─────────────────────────────────────────────────

    bool PromptForFfmpeg()
    {
        string? path;
        _modal = true;
        try { path = FfmpegSetup.Prompt(this); }
        finally { _modal = false; }
        Activate();
        if (path is null) return false;

        if (!string.Equals(path, FfmpegInstaller.ExePath(), StringComparison.OrdinalIgnoreCase)) _settings.FfmpegPath = path;
        _tools = _tools with { Ffmpeg = path };
        RebuildRows();
        return true;
    }

    /// <summary>LibreOffice is too big to fetch for the user: say what it's for and where to get it.</summary>
    void ExplainOffice()
    {
        var open = new TaskDialogButton(Loc.T("office.open", "Open download page"));
        var copy = new TaskDialogButton(Loc.T("office.copy", "Copy winget command"));
        var page = new TaskDialogPage
        {
            Caption = "CtxDrop",
            Heading = Loc.T("office.heading", "Document conversions need LibreOffice"),
            Text = Loc.F("office.text", "LibreOffice is a free office program. CtxDrop uses it to convert Word, Excel, PowerPoint and OpenDocument files. Install LibreOffice. Then try again.\n\nYou can also use this command in a terminal: {0}",
                "winget install " + OfficeLocator.WingetId),
            Icon = TaskDialogIcon.Information,
            Buttons = { open, copy, TaskDialogButton.Close },
        };
        if (!ShowTask(page, out var clicked)) return;
        if (clicked == open) ShellOps.OpenUrl(OfficeLocator.DownloadUrl);
        else if (clicked == copy) ShellOps.CopyText("winget install " + OfficeLocator.WingetId);
    }

    /// <summary>The settings window. The menu stays open behind it, like it does
    /// for the Manage window.</summary>
    void OpenSettings()
    {
        _modal = true;
        try { _host.OpenSettingsWindow(this); }
        finally { _modal = false; }
        if (!IsDisposed) Activate();
    }

    /// <summary>The Manage window: chains, watches and history in one place. A
    /// chain save can add, rename or remove the very rows this menu shows, so
    /// when the chains page saved, the settings, the registry and the rows are
    /// all reloaded before the menu continues.</summary>
    void OpenManage()
    {
        using var dlg = new ManageForm(_host, ManagePage.Chains);
        _modal = true;
        try { dlg.ShowDialog(this); }
        finally { _modal = false; }
        if (IsDisposed) return;
        Activate();
        if (dlg.ChainsChanged)
        {
            var (s, _) = SettingsStore.Load();
            _settings = s;
            _actions = ActionRegistry.Create(_settings);
            var known = _actions.Select(a => a.Id).ToHashSet();
            _settings.PinnedActions = ActionLists.Prune(_settings.PinnedActions, known);
            _settings.RecentActions = ActionLists.Prune(_settings.RecentActions, known, ActionLists.MaxRecent);
            RebuildRows();
        }
        // A retry from the Recent runs page opens as a menu of its own, now that
        // the modal Manage window is out of its way.
        if (dlg.RetrySeed is { } seed) _host.OpenMenu(seed.Paths, null, resumeRun: seed, autoResume: true);
        else if (!dlg.ChainsChanged) _filter.Focus();
    }

    void ShowError(string heading, string text)
    {
        var page = new TaskDialogPage { Caption = "CtxDrop", Heading = heading, Text = text, Icon = TaskDialogIcon.Error, Buttons = { TaskDialogButton.OK } };
        ShowTask(page, out _);
    }

    bool ShowTask(TaskDialogPage page, out TaskDialogButton clicked)
    {
        _modal = true;
        try { clicked = TaskDialog.ShowDialog(this, page); return true; }
        finally { _modal = false; }
    }

    void ShowJobDetails(JobRow job)
    {
        if (job.Result is not { } r) return;
        if (JobFailure.ShareableCode(r) is { } code)
        {
            var copy = new TaskDialogButton(Loc.T("button.copyErrorCode", "Copy error code"));
            var page = new TaskDialogPage
            {
                Caption = "CtxDrop", Heading = Loc.F("error.jobFailed", "{0} failed", job.Name),
                Text = Loc.F("error.jobCode", "Error code: {0}", code) + "\n\n" + r.Message,
                Icon = TaskDialogIcon.Error, Buttons = { copy, TaskDialogButton.Close },
            };
            if (ShowTask(page, out var clicked) && clicked == copy) ShellOps.CopyText($"CtxDrop: {code}");
        }
        else if (r.Outputs.Count > 0) ShellOps.Reveal(r.Outputs[0]);
    }
}
