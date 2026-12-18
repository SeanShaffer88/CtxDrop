namespace CtxDrop.UI;

internal sealed partial class AppHost
{
    FileClickHook? fileClickHook;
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
            string? path;
            try { path = await ExplorerFileResolver.ResolveAsync(point, cancellation).WaitAsync(TimeSpan.FromSeconds(2), cancellation).ConfigureAwait(false); }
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
            if (path is null || cancellation.IsCancellationRequested || _exiting) return;
            _ui.BeginInvoke(() =>
            {
                if (_exiting || cancellation.IsCancellationRequested || generation != fileClickGeneration || AnyModalOpen() ||
                    _forms.OfType<MenuForm>().Any(menu => menu.FileClickBusy)) return;
                OpenMenu([path], null, capturedPoint: point);
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (exception is InvalidOperationException or ObjectDisposedException) { }
        finally { Volatile.Write(ref fileClickBusy, 0); }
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
