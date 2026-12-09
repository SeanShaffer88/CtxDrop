namespace CtxDrop.UI;

/// <summary>
/// The global hotkey, registered on a message-only window owned by the host, so the
/// registration lives as long as the process: it survives the drop target closing to
/// the tray and the box being hidden, and one Apply call swaps the chord at once.
/// A chord another app owns never blocks startup: registration fails soft, the
/// failure is logged, and <see cref="InUse"/> tells the menu to show its note.
/// </summary>
internal sealed class GlobalHotkey : NativeWindow, IDisposable
{
    const int WmHotkey = 0x0312;
    const int HotkeyId = 1;
    static readonly IntPtr HwndMessage = new(-3); // HWND_MESSAGE: the window lives only in the message queue

    bool _registered;

    public GlobalHotkey() => CreateHandle(new CreateParams { Parent = HwndMessage });

    /// <summary>Raised on the UI thread when the user presses the chord.</summary>
    public event Action? Pressed;

    /// <summary>The saved choice now in force (a <see cref="HotkeyChord"/> id), after fallback.</summary>
    public string ChordId { get; private set; } = HotkeyChord.DefaultId;

    /// <summary>True when the current chord could not be registered because another app owns it.</summary>
    public bool InUse { get; private set; }

    /// <summary>Applies a saved chord value: unregisters the old chord, registers the new
    /// one (unless it is Off). A failed registration leaves the hotkey off for this run.</summary>
    public void Apply(string? savedId)
    {
        ChordId = HotkeyChord.Normalize(savedId);
        InUse = false;
        if (_registered)
        {
            Native.UnregisterHotKey(Handle, HotkeyId);
            _registered = false;
        }
        if (HotkeyChord.For(ChordId) is not { } chord) return; // Off
        _registered = Native.RegisterHotKey(Handle, HotkeyId, chord.Modifiers | HotkeyChord.ModNoRepeat, chord.VirtualKey);
        if (!_registered)
        {
            InUse = true;
            Log.Info($"Global hotkey {chord.Label} is used by another app; the hotkey is off for this run.");
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotkey && (int)m.WParam == HotkeyId) Pressed?.Invoke();
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (_registered)
        {
            Native.UnregisterHotKey(Handle, HotkeyId);
            _registered = false;
        }
        ReleaseHandle();
    }
}
