namespace CtxDrop.UI;

/// <summary>
/// Owns the process's windows. Every launch path — argv, a forwarded second launch, a drop
/// on the floating target — ends in <see cref="Open"/> → <see cref="OpenMenu"/>.
/// The process exits when its last window closes.
/// </summary>
internal sealed class AppHost : ApplicationContext
{
    readonly Control _ui = new();
    readonly List<Form> _forms = [];
    readonly GlobalHotkey _hotkey = new();
    DropTargetForm? _target;
    NotifyIcon? _trayIcon;
    ContextMenuStrip? _trayMenu;
    ToolStripMenuItem? _trayWatchStatus;
    volatile bool _exiting;

    public JobRunner Runner { get; }

    /// <summary>The folder watch. It starts at launch when the saved rule is on —
    /// without the startup scan; that scan runs only when the user turns the watch on.</summary>
    public FolderWatchService Watch { get; }

    public AppHost()
    {
        _ui.CreateControl();
        _ = _ui.Handle; // marshaling target for requests from the instance pipe
        var (settings, _) = SettingsStore.Load();
        Runner = new JobRunner(settings.MaxParallelJobs);
        _hotkey.Pressed += ToggleDropTarget;
        _hotkey.Apply(settings.Hotkey);
        Watch = new FolderWatchService(AcceptsWatchedFile, RunWatchedFileAsync, () => !AnyModalOpen());
        if (settings.Watch.Enabled) Watch.Start(settings.Watch, scanExisting: false);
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
            else if (SettingsStore.Load().Settings.DropTarget.UseSystemTray) UseSystemTray();
            else t.Hide();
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

    public void OpenMenu(IReadOnlyList<string> paths, Rectangle? anchor, string? preferredActionId = null, PendingRun? resumeRun = null)
    {
        var menu = new MenuForm(this, paths, anchor, preferredActionId, resumeRun);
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
        RemoveTray();
        if (_target is { IsDisposed: false })
        {
            _target.Show();
            _target.BringToFront();
            _target.Activate(); // keyboard focus, so Enter/Menu key reach its menu
            return;
        }
        _target = new DropTargetForm(this);
        Track(_target);
        _target.Show();
        _target.Activate();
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
        _trayMenu.Items.Add(Loc.T("tray.choose", "Choose files…"), null, (_, _) => ChooseFiles());
        _trayMenu.Items.Add(Loc.T("tray.showTarget", "Show drop target"), null, (_, _) => ShowDropTargetFromTray());
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayWatchStatus = new ToolStripMenuItem { Enabled = false };
        _trayMenu.Items.Add(_trayWatchStatus);
        _trayMenu.Items.Add(Loc.T("tray.watch", "Watch folder…"), null, (_, _) => OpenWatchDialog(null));
        _trayMenu.Opening += (_, _) => RefreshTrayWatch();
        _trayMenu.Items.Add(Loc.T("target.settings", "&Open settings file"), null, (_, _) =>
        {
            if (!File.Exists(AppPaths.ConfigFile)) SettingsStore.TrySave(new Settings());
            ShellOps.OpenInNotepad(AppPaths.ConfigFile);
        });
        _trayMenu.Items.Add(Loc.T("target.exit", "&Exit"), null, (_, _) => ExitApp());
        _trayIcon = new NotifyIcon
        {
            Icon = Theme.AppIcon,
            Text = "CtxDrop",
            ContextMenuStrip = _trayMenu,
            Visible = true,
        };
        _trayIcon.DoubleClick += (_, _) => ShowDropTargetFromTray();
    }

    void RefreshTrayWatch()
    {
        if (_trayWatchStatus is null) return;
        _trayWatchStatus.Text = Watch.State switch
        {
            WatchState.Watching => Loc.T("watch.statusWatching", "Watch: on"),
            WatchState.FolderMissing => Loc.T("watch.statusMissing", "Watch: folder missing"),
            WatchState.Stopped => Loc.T("watch.statusStopped", "Watch: stopped after an error"),
            _ => Loc.T("watch.statusOff", "Watch: off"),
        };
    }

    /// <summary>The watch dialog, shared by the tray menu and the drop box menu. It writes
    /// nothing until the user saves; on save it calls <see cref="ApplyWatchSettings"/>.</summary>
    public void OpenWatchDialog(IWin32Window? owner)
    {
        using var dlg = new WatchForm(this);
        dlg.ShowDialog(owner);
    }

    /// <summary>
    /// Applies the saved watch rule after the dialog saves. Turning the watch on — or
    /// pointing it at a new folder — starts it with the one startup scan. A save that
    /// only changes the action or the preset restarts nothing: every run reads the
    /// settings fresh, so the change applies from the next file on.
    /// </summary>
    public void ApplyWatchSettings()
    {
        var (settings, _) = SettingsStore.Load();
        if (!settings.Watch.Enabled) { Watch.Stop(); return; }
        if (Watch.State is WatchState.Off or WatchState.Stopped
            || Watch.ConfiguredFolder != settings.Watch.Folder)
            Watch.Start(settings.Watch, scanExisting: true);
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

    /// <summary>The watch's accept filter: the saved action must take this file.</summary>
    bool AcceptsWatchedFile(string path)
    {
        var (settings, _) = SettingsStore.Load();
        var action = Automation.RunnableActions(settings)
            .FirstOrDefault(a => a.Id.Equals(settings.Watch.ActionId, StringComparison.OrdinalIgnoreCase));
        if (action is null) return false;
        var (items, _, _) = Automation.Inspect([path], settings);
        return items.Count == 1 && WatchFiles.Accepts(action, items[0]);
    }

    /// <summary>One watch run, through the same headless path the CLI and MCP use, so
    /// backup, verify, progress, and undo all work as usual. Marked as a watch run in the log.</summary>
    async Task RunWatchedFileAsync(string path, CancellationToken ct)
    {
        var (settings, _) = SettingsStore.Load();
        var watch = settings.Watch;
        if (!watch.Enabled || watch.ActionId.Length == 0) return;
        Log.Info($"Watch run: {path} through {watch.ActionId}.");
        try
        {
            var result = await Automation.RunAsync(
                new Automation.RunRequest(watch.ActionId, [path], WatchParams(settings), null),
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

    /// <summary>The parameter source for watch runs: the saved preset when one is named
    /// and still exists, else the action's last-used values, else its defaults.</summary>
    static IReadOnlyDictionary<string, string> WatchParams(Settings settings)
    {
        var watch = settings.Watch;
        if (watch.Preset is { } name
            && settings.ParameterPresets.TryGetValue(watch.ActionId, out var presets)
            && presets.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.Ordinal)) is { } preset)
            return preset.Values;
        return settings.LastParams.TryGetValue(watch.ActionId, out var last)
            ? last
            : new Dictionary<string, string>();
    }

    void ShowDropTargetFromTray()
    {
        SettingsStore.Update(s => s.DropTarget.UseSystemTray = false);
        RemoveTray();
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

    /// <summary>The one file-picker flow: the tray menu and the drop target both end here.</summary>
    public void ChooseFiles(IWin32Window? owner, Rectangle? anchor)
    {
        using var dialog = new OpenFileDialog { Multiselect = true, Title = Loc.T("target.chooseTitle", "Choose files for CtxDrop") };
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
        if (disposing)
        {
            _hotkey.Dispose();
            Watch.Dispose();
            _ui.Dispose();
        }
        base.Dispose(disposing);
    }
}
