namespace CtxDrop.UI;

/// <summary>
/// Owns the process's windows. Every launch path — argv, a forwarded second launch, a drop
/// on the floating target — ends in <see cref="Open"/> → <see cref="OpenMenu"/>.
/// The process exits when its last window closes.
/// </summary>
internal sealed partial class AppHost : ApplicationContext
{
    readonly Control _ui = new();
    readonly List<Form> _forms = [];
    readonly GlobalHotkey _hotkey = new();
    DropTargetForm? _target;
    NotifyIcon? _trayIcon;
    ContextMenuStrip? _trayMenu;
    ToolStripMenuItem? _trayWatchStatus;
    ToolStripMenuItem? _trayToggleTarget, _trayTopMost, _trayPauseWatches;
    bool _watchesPaused;
    volatile bool _exiting;
    int _disposeStarted;

    public JobRunner Runner { get; }

    sealed class WatchRuntime
    {
        public required string Folder;
        public required FolderWatchService Service;
    }

    readonly List<WatchRuntime> _watches = [];

    /// <summary>The running folder watches, one per enabled rule. Each service is anchored
    /// to its rule's folder: a folder change replaces the service, while an action or preset
    /// change restarts nothing — every run reads the saved rule fresh.</summary>
    public IReadOnlyList<FolderWatchService> Watches => _watches.Select(w => w.Service).ToList();

    /// <summary>The running watch for one folder, or null when that folder is not watched.</summary>
    public FolderWatchService? WatchServiceFor(string folder) =>
        _watches.FirstOrDefault(w => w.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase))?.Service;

    public AppHost() : this(null) { }

    internal AppHost(Settings? initialSettings)
    {
        _ui.CreateControl();
        _ = _ui.Handle; // marshaling target for requests from the instance pipe
        var settings = initialSettings ?? SettingsStore.Load().Settings;
        Runner = new JobRunner(settings.MaxParallelJobs);
        _hotkey.Pressed += ToggleDropTarget;
        _hotkey.Apply(settings.Hotkey);
        ApplyFileClick(settings.FileClick);
        // The watches start at launch without the startup scan; that scan runs only
        // when the user turns a watch on in the dialog.
        foreach (var rule in EnabledRules(settings)) StartWatch(rule, scanExisting: false);
        // The Send To chain links follow the saved chains; the sync logs its own
        // failures and never blocks the launch.
        ShellOps.SyncChainShortcuts(settings);
    }

    /// <summary>The enabled rules, one per folder: two rules on one folder would fight
    /// over the same files, so the first one wins.</summary>
    static List<WatchSettings> EnabledRules(Settings settings) =>
        settings.WatchRules.Where(r => r.Enabled)
            .GroupBy(r => r.Folder, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First()).ToList();

    void StartWatch(WatchSettings rule, bool scanExisting)
    {
        var folder = rule.Folder;
        var service = new FolderWatchService(
            path => AcceptsWatchedFile(folder, path),
            (path, ct) => RunWatchedFileAsync(folder, path, ct),
            () => !AnyModalOpen());
        _watches.Add(new WatchRuntime { Folder = folder, Service = service });
        service.Start(rule, scanExisting);
        if (_watchesPaused) service.Pause();
    }

    void StopWatch(WatchRuntime runtime)
    {
        _watches.Remove(runtime);
        runtime.Service.Dispose();
    }

    /// <summary>The global hotkey choice now in force (a <see cref="HotkeyChord"/> id).</summary>
    public string HotkeyChordId => _hotkey.ChordId;

    /// <summary>True when another app owns the current chord, so the hotkey is off for this run.</summary>
    public bool HotkeyInUse => _hotkey.InUse;

    /// <summary>Saves a new hotkey choice and applies it at once; no restart.</summary>
    public void SetHotkey(string id)
    {
        SettingsStore.Update(s => s.Hotkey = id);
        _hotkey.Apply(id);
        ApplyFileClick(SettingsStore.Load().Settings.FileClick);
    }

    /// <summary>
    /// The global hotkey: hides the visible box (to the tray when tray mode is on, a plain
    /// hide otherwise), or shows a hidden or tray-bound box in front with keyboard focus.
    /// </summary>
    public void ToggleDropTarget()
    {
        if (_target is { IsDisposed: false } t)
        {
            if (!t.Visible) { t.Show(); t.BringToFront(); t.Activate(); }
            else t.Hide();
            RefreshTrayMenu();
            return;
        }
        if (_trayIcon != null) ShowDropTargetFromTray();
        else ShowDropTarget();
    }

    public void Open(IReadOnlyList<string> args)
    {
        var plan = LaunchPlan.From(args);
        if (plan.Mode == LaunchMode.Menu) OpenMenu(plan.Paths, null);
        else
        {
            var pending = PendingRuns.Load();
            if (pending.Count > 0)
                foreach (var run in pending) OpenMenu(run.Paths, null, resumeRun: run);
            else ShowDropTarget();
        }
    }

    public void OpenMenu(IReadOnlyList<string> paths, Rectangle? anchor, string? preferredActionId = null, PendingRun? resumeRun = null, bool autoResume = false, Point? capturedPoint = null)
    {
        var menu = new MenuForm(this, paths, anchor, preferredActionId, resumeRun, autoResume, capturedPoint);
        Track(menu);
        menu.ShowNear();
    }

    public void ShowDropTarget()
    {
        var (settings, _) = SettingsStore.Load();
        if (settings.DropTarget.UseSystemTray)
        {
            ShowTray();
            return;
        }
        if (settings.DropTarget.TrayIconEnabled) ShowTray();
        else RemoveTray();
        if (_target is { IsDisposed: false })
        {
            // A target made for the Settings window was never tracked; track it
            // now that it is a real window, so its close counts like any other.
            if (!_forms.Contains(_target)) Track(_target);
            _target.Show();
            _target.BringToFront();
            _target.Activate(); // keyboard focus, so Enter/Menu key reach its menu
            RefreshTrayMenu();
            return;
        }
        _target = new DropTargetForm(this);
        Track(_target);
        _target.Show();
        _target.Activate();
        RefreshTrayMenu();
    }

    public void UseSystemTray()
    {
        SettingsStore.Update(s => s.DropTarget.UseSystemTray = true);
        ShowTray();
        if (_target is { IsDisposed: false }) _target.Close();
    }

    void ShowTray()
    {
        if (_trayIcon != null) return;
        _trayMenu = new ContextMenuStrip { Renderer = new ThemedMenuRenderer() };
        _trayMenu.Items.Add(Loc.T("tray.choose", "Choose files..."), null, (_, _) => ChooseFiles());
        _trayMenu.Items.Add(FolderInventoryForm.Caption + "…", null, (_, _) => OpenInspector(() => new FolderInventoryForm()));
        _trayMenu.Items.Add(DriveInfoForm.Caption + "…", null, (_, _) => OpenInspector(() => new DriveInfoForm()));
        _trayMenu.Items.Add(Loc.T("target.paste", "Paste from clipboard"), null, (_, _) => PasteFromTray());
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add(Loc.T("button.manage", "Manage..."), null, (_, _) => OpenManage(null, ManagePage.Chains));
        _trayMenu.Items.Add(Loc.T("target.settingsOpen", "Settings..."), null, (_, _) => OpenSettingsWindow(null));
        _trayMenu.Items.Add(Loc.T("manage.recent", "Recent runs"), null, (_, _) => OpenManage(null, ManagePage.Recent));
        _trayTopMost = new ToolStripMenuItem(Loc.T("target.onTop", "Always on top")) { CheckOnClick = true };
        _trayTopMost.Click += (_, _) => SetAlwaysOnTop(_trayTopMost.Checked);
        _trayMenu.Items.Add(_trayTopMost);
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayToggleTarget = new ToolStripMenuItem();
        _trayToggleTarget.Click += (_, _) => ToggleDropTargetFromTray();
        _trayMenu.Items.Add(_trayToggleTarget);
        _trayMenu.Items.Add(Loc.T("tray.resetPosition", "Reset Drop-Box position"), null, (_, _) => ResetDropTargetPosition());
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayPauseWatches = new ToolStripMenuItem();
        _trayPauseWatches.Click += (_, _) => ToggleWatchPause();
        _trayMenu.Items.Add(_trayPauseWatches);
        _trayWatchStatus = new ToolStripMenuItem { Enabled = false };
        _trayMenu.Items.Add(_trayWatchStatus);
        _trayMenu.Items.Add(Loc.T("tray.watch", "Watch folder..."), null, (_, _) => OpenManage(null, ManagePage.Watches));
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add(Loc.T("target.exit", "Quit"), null, (_, _) => ExitApp());
        _trayMenu.Opening += (_, _) => RefreshTrayMenu();
        _trayIcon = new NotifyIcon
        {
            Icon = Theme.AppIcon,
            Text = "CtxDrop",
            ContextMenuStrip = _trayMenu,
            Visible = true,
        };
        _trayIcon.DoubleClick += (_, _) => ToggleDropTargetFromTray();
        RefreshTrayMenu();
    }

    void RefreshTrayMenu()
    {
        if (_trayIcon is null) return;
        bool visible = _target is { IsDisposed: false, Visible: true };
        if (_trayToggleTarget is not null)
            _trayToggleTarget.Text = visible
                ? Loc.T("tray.hideTarget", "Hide Drop-Box")
                : Loc.T("tray.showTarget", "Show Drop-Box");
        if (_trayTopMost is not null)
            _trayTopMost.Checked = SettingsStore.Load().Settings.DropTarget.AlwaysOnTop;
        RefreshTrayWatch();
    }

    void RefreshTrayWatch()
    {
        if (_trayWatchStatus is null) return;
        var states = _watches.Select(w => w.Service.State).ToList();
        int watching = states.Count(s => s == WatchState.Watching);
        if (_trayPauseWatches is not null)
        {
            _trayPauseWatches.Checked = _watchesPaused;
            _trayPauseWatches.Enabled = _watches.Count > 0;
            _trayPauseWatches.Text = _watchesPaused
                ? Loc.T("tray.resumeWatches", "Resume all watches")
                : Loc.T("tray.pauseWatches", "Pause all watches");
        }
        _trayWatchStatus.Text =
            _watchesPaused ? Loc.T("watch.statusPaused", "Watch: paused")
            : states.Contains(WatchState.Stopped) ? Loc.T("watch.statusStopped", "Watch: stopped after an error")
            : watching > 0 && _watches.Count > 1 ? Loc.N("watch.watching", watching, "Watch: on - {0} folder", "Watch: on - {0} folders")
            : watching > 0 ? Loc.T("watch.statusWatching", "Watch: on")
            : states.Contains(WatchState.FolderMissing) ? Loc.T("watch.statusMissing", "Watch: folder missing")
            : Loc.T("watch.statusOff", "Watch: off");
    }

    public void SetAlwaysOnTop(bool on)
    {
        if (_target is { IsDisposed: false } target) target.SetTopMost(on);
        else SettingsStore.Update(s => s.DropTarget.AlwaysOnTop = on);
        RefreshTrayMenu();
    }

    public void SetTrayIconEnabled(bool enabled)
    {
        SettingsStore.Update(s =>
        {
            s.DropTarget.TrayIconEnabled = enabled;
            if (!enabled) s.DropTarget.UseSystemTray = false;
        });
        if (enabled) ShowTray();
        else
        {
            RemoveTray();
            if (_target is not { IsDisposed: false, Visible: true }) ShowDropTarget();
        }
    }

    void PasteFromTray()
    {
        var target = SettingsTarget;
        target.PasteFromClipboard();
    }

    void ToggleDropTargetFromTray()
    {
        if (_target is { IsDisposed: false, Visible: true })
        {
            _target.Hide();
            RefreshTrayMenu();
        }
        else ShowDropTargetFromTray();
    }

    void ResetDropTargetPosition()
    {
        SettingsTarget.ResetPosition(Screen.FromPoint(Cursor.Position));
        if (_target is { IsDisposed: false, Visible: true })
        {
            _target.BringToFront();
            _target.Activate();
        }
    }

    void ToggleWatchPause()
    {
        _watchesPaused = !_watchesPaused;
        foreach (var watch in _watches)
        {
            if (_watchesPaused) watch.Service.Pause();
            else watch.Service.Resume();
        }
        RefreshTrayMenu();
    }
    /// <summary>
    /// The drop target the Settings window acts on: the live one when there is
    /// one. In tray mode there may be none yet — then one is made for the
    /// purpose and stays unshown; it becomes the tile the next time the target
    /// is shown, so the settings it writes are the settings the tile reads.
    /// </summary>
    public DropTargetForm SettingsTarget =>
        _target is { IsDisposed: false } ? _target : _target = new DropTargetForm(this);

    /// <summary>The settings window, over whichever window asked for it. Its
    /// appearance controls act on <see cref="SettingsTarget"/>.</summary>
    public void OpenSettingsWindow(IWin32Window? owner)
    {
        var target = SettingsTarget;
        var dialogOwner = owner ?? (target.Visible ? target : null);
        using var dlg = new SettingsForm(target);
        dlg.KeepAbove(dialogOwner as Form);
        dlg.ShowDialog(dialogOwner);
    }

    /// <summary>The Manage window (chains, watches, history in one place),
    /// opened on the page the caller names. A retry the Recent runs page asked
    /// for starts once the window has closed: the run opens as a menu of its
    /// own, which a modal dialog would block.</summary>
    public void OpenManage(IWin32Window? owner, ManagePage page)
    {
        using var dlg = new ManageForm(this, page);
        dlg.ShowDialog(owner);
        if (dlg.RetrySeed is { } seed) OpenMenu(seed.Paths, null, resumeRun: seed, autoResume: true);
    }

    /// <summary>
    /// Applies the saved watch rules after the dialog saves. A rule that is new, points
    /// at a new folder, or sits stopped starts with the one startup scan. A save that
    /// only changes a rule's action or preset restarts nothing: every run reads the
    /// settings fresh, so the change applies from the next file on. A rule that is
    /// gone or off stops.
    /// </summary>
    public void ApplyWatchSettings()
    {
        var (settings, _) = SettingsStore.Load();
        var enabled = EnabledRules(settings);
        foreach (var runtime in _watches.ToList())
            if (!enabled.Any(r => r.Folder.Equals(runtime.Folder, StringComparison.OrdinalIgnoreCase)))
                StopWatch(runtime);
        foreach (var rule in enabled)
        {
            var runtime = _watches.FirstOrDefault(
                w => w.Folder.Equals(rule.Folder, StringComparison.OrdinalIgnoreCase));
            if (runtime is null) StartWatch(rule, scanExisting: true);
            else if (runtime.Service.State is WatchState.Off or WatchState.Stopped)
            {
                runtime.Service.Start(rule, scanExisting: true);
                if (_watchesPaused) runtime.Service.Pause();
            }
        }
    }

    /// <summary>True while any window in this process is modal (an options dialog, a
    /// confirm box). Watch runs wait for it to close instead of dropping their file.</summary>
    bool AnyModalOpen()
    {
        try
        {
            if (_ui.InvokeRequired) return (bool)_ui.Invoke(new Func<bool>(AnyModalOpen));
            return Application.OpenForms.Cast<Form>().Any(f => f.Modal);
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
        {
            return true; // shutting down or not ready: defer, never run blind
        }
    }

    /// <summary>The saved rule for one watched folder, read fresh at run time, or null
    /// when the rule is off or gone.</summary>
    static WatchSettings? RuleFor(Settings settings, string folder) =>
        settings.WatchRules.FirstOrDefault(r => r.Enabled
            && r.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase));

    /// <summary>The watch's accept filter: the rule's match list must take this file,
    /// and the rule's saved action must take it too.</summary>
    bool AcceptsWatchedFile(string folder, string path)
    {
        var (settings, _) = SettingsStore.Load();
        var rule = RuleFor(settings, folder);
        if (rule is null) return false;
        if (!WatchFiles.Matches(rule.Match, path)) return false;
        var action = Automation.RunnableActions(settings)
            .FirstOrDefault(a => a.Id.Equals(rule.ActionId, StringComparison.OrdinalIgnoreCase));
        if (action is null) return false;
        var (items, _, _) = Automation.Inspect([path], settings);
        return items.Count == 1 && WatchFiles.Accepts(action, items[0]);
    }

    /// <summary>One watch run, through the same headless path the CLI and MCP use, so
    /// backup, verify, progress, and undo all work as usual. Marked as a watch run in the log.</summary>
    async Task RunWatchedFileAsync(string folder, string path, CancellationToken ct)
    {
        var (settings, _) = SettingsStore.Load();
        var rule = RuleFor(settings, folder);
        if (rule is null || rule.ActionId.Length == 0) return;
        var outputDir = WatchFiles.WatchOutputDir(folder);
        Log.Info($"Watch run: {path} through {rule.ActionId}; outputs go to {outputDir}.");
        // A chain runs with no parameters of its own — each step carries its saved
        // preset — which is the same call the run-chain verb makes.
        var action = Automation.RunnableActions(settings)
            .FirstOrDefault(a => a.Id.Equals(rule.ActionId, StringComparison.OrdinalIgnoreCase));
        var values = action?.Chain is not null
            ? new Dictionary<string, string>()
            : WatchFiles.RunValues(settings, rule);
        try
        {
            var result = await Automation.RunAsync(
                new Automation.RunRequest(rule.ActionId, [path], values, outputDir),
                settings, null, ct).ConfigureAwait(false);
            Log.Info($"Watch run finished for {path}: ok={result["ok"]}.");
        }
        catch (AutomationException ex)
        {
            Log.Error($"Watch run skipped for {path}: {ex.Message}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Error($"Watch run failed for {path}", ex);
        }
    }

    /// <summary>The parameter source for watch runs: the rule's saved preset when one is named
    /// and still exists, else the action's last-used values, else its defaults.</summary>
    void ShowDropTargetFromTray()
    {
        SettingsStore.Update(s => { s.DropTarget.UseSystemTray = false; s.DropTarget.TrayIconEnabled = true; });
        ShowTray();
        ShowDropTarget();
    }

    void RemoveTray()
    {
        if (_trayIcon == null) return;
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _trayIcon = null;
        _trayMenu?.Dispose();
        _trayMenu = null;
    }

    void ChooseFiles() => ChooseFiles(null, null);

    void OpenInspector<T>(Func<T> create) where T : Form
    {
        if (_forms.OfType<T>().FirstOrDefault() is { } existing)
        {
            if (existing.WindowState == FormWindowState.Minimized) existing.WindowState = FormWindowState.Normal;
            existing.Activate();
            return;
        }
        var form = create();
        Track(form);
        form.Show();
    }

    /// <summary>The one file-picker flow: the tray menu and the drop target both end here.</summary>
    public void ChooseFiles(IWin32Window? owner, Rectangle? anchor) => ChooseFiles(owner, anchor, null);

    void ChooseFiles(IWin32Window? owner, Rectangle? anchor, string? initialDirectory)
    {
        using var dialog = new OpenFileDialog { Multiselect = true, Title = Loc.T("target.chooseTitle", "Choose files for CtxDrop") };
        if (initialDirectory is not null) dialog.InitialDirectory = initialDirectory;
        if (dialog.ShowDialog(owner) == DialogResult.OK && dialog.FileNames.Length > 0) OpenMenu(dialog.FileNames, anchor);
    }

    /// <summary>Exit from the drop target: close everything; running menus ask before stopping work.</summary>
    public void ExitApp()
    {
        RemoveTray();
        foreach (var f in _forms.ToList())
        {
            if (f is MenuForm m) m.CloseForExit();
            else f.Close();
        }
        if (_forms.Count == 0) ExitThread();
    }

    /// <summary>Called on the pipe thread when a second launch forwards its arguments.</summary>
    public bool OpenFromRemote(string[] args)
    {
        if (_exiting) return false;
        try
        {
            // Never block the pipe thread on a busy UI thread: queue the work and wait a bounded time.
            // If the UI is slow (a modal dialog, a long layout), the request is still queued and will
            // open, so report success rather than letting the caller start a second instance.
            var pending = _ui.BeginInvoke(new Func<bool>(() =>
            {
                if (_exiting) return false;
                Open(args);
                return true;
            }));
            return !pending.AsyncWaitHandle.WaitOne(4000) || (bool)_ui.EndInvoke(pending)!;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            return false;
        }
    }

    void Track(Form f)
    {
        _forms.Add(f);
        f.FormClosed += (_, _) =>
        {
            _forms.Remove(f);
            if (_forms.Count == 0 && _trayIcon == null)
            {
                _exiting = true;
                ExitThread();
            }
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && Interlocked.Exchange(ref _disposeStarted, 1) == 0)
        {
            _exiting = true;
            _hotkey.Dispose();
            fileClickCancellation.Cancel(); fileClickHook?.Dispose(); fileClickCancellation.Dispose();
            fileClickBackgroundMenu?.Dispose(); fileClickBackgroundMenu = null;
            foreach (var runtime in _watches) runtime.Service.Dispose();
            _watches.Clear();
            _ui.Dispose();
        }
        base.Dispose(disposing);
    }
}
