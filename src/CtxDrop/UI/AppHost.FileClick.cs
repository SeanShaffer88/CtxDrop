namespace CtxDrop.UI;

internal sealed partial class AppHost
{
    FileClickHook? fileClickHook;
    ContextMenuStrip? fileClickBackgroundMenu;
    bool fileClickChoosing;
    CancellationTokenSource fileClickCancellation = new();
    int fileClickBusy, fileClickGeneration;
    bool fileClickTimedOut;
    public string FileClickStatus { get; private set; } = "Disabled";

    public string? SetFileClick(FileClickSettings value)
    {
        value = value.Copy(); value.Normalize();
        if (value.Enabled && FileClickGesture.Conflicts(value, HotkeyChordId)) return "This shortcut already toggles the drop box.";
        if (value.Enabled && fileClickTimedOut) return "File lookup stopped responding. Restart CtxDrop before enabling this feature.";
        if (value.Enabled && !ProbeChord(value)) return "Another application has registered that shortcut. Choose a different chord.";
        SettingsStore.Update(settings => settings.FileClick = value.Copy());
        ApplyFileClick(value);
        return fileClickHook?.Failure;
    }
    void ApplyFileClick(FileClickSettings settings)
    {
        Interlocked.Increment(ref fileClickGeneration);
        fileClickBackgroundMenu?.Close();
        fileClickCancellation.Cancel(); fileClickCancellation.Dispose(); fileClickCancellation = new();
        fileClickHook?.Dispose(); fileClickHook = null;
        if (!settings.Enabled || fileClickTimedOut || FileClickGesture.Conflicts(settings, HotkeyChordId)) { FileClickStatus = "Disabled"; return; }
        if (!ProbeChord(settings)) { FileClickStatus = "Another application has registered this shortcut. Choose another."; return; }
        int generation = fileClickGeneration;
        var cancellation = fileClickCancellation.Token;
        fileClickHook = new FileClickHook(settings, point =>
        {
            if (_exiting || cancellation.IsCancellationRequested || Interlocked.CompareExchange(ref fileClickBusy, 1, 0) != 0) return;
            _ = Task.Run(() => ResolveClickAsync(point, generation, cancellation));
        });
        FileClickStatus = fileClickHook.Failure ?? (settings.VirtualKey == 0 ? "Ready - Ctrl + Alt + click" : "Ready · no detected shortcut conflict");
    }
    async Task ResolveClickAsync(Point point, int generation, CancellationToken cancellation)
    {
        try
        {
            ExplorerClickTarget? target;
            try { target = await ExplorerFileResolver.ResolveTargetAsync(point, cancellation).WaitAsync(TimeSpan.FromSeconds(2), cancellation).ConfigureAwait(false); }
            catch (TimeoutException)
            {
                if (!_exiting && !cancellation.IsCancellationRequested) _ui.BeginInvoke(() =>
                {
                    if (generation != fileClickGeneration) return;
                    fileClickTimedOut = true; fileClickHook?.Dispose(); fileClickHook = null;
                    FileClickStatus = "File lookup timed out. Restart CtxDrop to enable it again.";
                });
                return;
            }
            if (target is null || cancellation.IsCancellationRequested || _exiting) return;
            _ui.BeginInvoke(() =>
            {
                if (_exiting || cancellation.IsCancellationRequested || generation != fileClickGeneration || fileClickChoosing || AnyModalOpen() ||
                    _forms.OfType<MenuForm>().Any(menu => menu.FileClickBusy)) return;
                fileClickBackgroundMenu?.Close();
                if (target.IsBackground) OpenFileClickBackgroundMenu(target.Path, point, generation);
                else OpenMenu([target.Path], null, capturedPoint: point);
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (exception is InvalidOperationException or ObjectDisposedException) { }
        finally { Volatile.Write(ref fileClickBusy, 0); }
    }
    void OpenFileClickBackgroundMenu(string folder, Point point, int generation)
    {
        var menu = new ContextMenuStrip { Renderer = new ThemedMenuRenderer() };
        fileClickBackgroundMenu = menu;
        void Add(string label, Action action) => menu.Items.Add(label, null, (_, _) =>
        {
            menu.Close();
            _ui.BeginInvoke(() =>
            {
                if (_exiting || generation != fileClickGeneration || AnyModalOpen()) return;
                try { action(); }
                catch (Exception error) when (error is IOException or InvalidOperationException or System.Runtime.InteropServices.ExternalException)
                { Log.Error("Could not open the background action.", error); }
            });
        });
        Add(Loc.T("tray.choose", "Choose files..."), () =>
        {
            fileClickChoosing = true;
            try { ChooseFiles(null, new Rectangle(point, new Size(1, 1)), folder); }
            finally { fileClickChoosing = false; }
        });
        // Build the menu without reading even clipboard metadata. Only this deliberate
        // click activates the same paste flow as the drop target and tray.
        Add(Loc.T("target.paste", "Paste from clipboard"), PasteFromTray);
        Add(Loc.T("action.file.copypath", "Copy path"), () => ShellOps.CopyText(folder));
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(fileClickBackgroundMenu, menu)) fileClickBackgroundMenu = null;
            if (!_exiting && !_ui.IsDisposed) _ui.BeginInvoke(menu.Dispose);
        };
        menu.Show(point);
    }

    static bool ProbeChord(FileClickSettings value)
    {
        // The mouse chord has no key to register. Leave it to the pass-through hook.
        if (value.VirtualKey == 0) return true;
        var window = new NativeWindow();
        try
        {
            window.CreateHandle(new CreateParams { Parent = new IntPtr(-3) });
            if (!Native.RegisterHotKey(window.Handle, 47, value.Modifiers | HotkeyChord.ModNoRepeat, value.VirtualKey)) return false;
            Native.UnregisterHotKey(window.Handle, 47); return true;
        }
        finally { window.DestroyHandle(); }
    }
}
