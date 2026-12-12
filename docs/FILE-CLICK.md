# Hold a shortcut and click a file

This optional Windows entry point opens the existing CtxDrop menu for one clicked file in Explorer or on the desktop. Enable **Hold shortcut and click a file** in Settings → Integrations, then capture a chord. It is separate from the shortcut that toggles the drop box. CtxDrop must remain running.

Choose Ctrl, Alt or Shift with a letter, digit or F1–F24 key, excluding F12. Windows-key chords, Alt+F4 and CtxDrop's existing toggle shortcut are excluded. F12 is reserved for the debugger, and Alt+F4 closes a Windows window; invalid saved chords are disabled instead of activating a replacement. CtxDrop checks for registered shortcut conflicts when enabling and launching; other applications' unregistered gestures can still conflict. The ordinary primary-button click continues to Explorer. Nothing runs automatically.

Reserved-key references: [RegisterHotKey](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-registerhotkey) and [Windows keyboard shortcuts](https://support.microsoft.com/en-us/accessibility/windows/keyboard-shortcuts-in-windows).

The clicked file alone enters the menu, even when other files are selected. Blank pane background, directories, virtual items, unavailable cloud placeholders and unrelated applications do not open a menu. The menu uses the original click location and the existing display/DPI clamp. If item identity or view correspondence cannot be established, the request is refused.

While enabled, one event-driven mouse hook keeps the latest coordinates in memory. It checks current state of the configured key and modifiers only when the primary button is released. There is no keyboard hook, character recording, mouse polling, hover file scanning or coordinate history. Synthetic mouse events are allowed for accessibility; they still require the same chord and file checks. Capturing a shortcut listens only inside the capture dialog.

Lookup uses background UI Automation and Shell COM apartments. At most one lookup is active; extra requests are dropped, and results arriving after cancellation or configuration changes are ignored. A two-second response timeout disables this feature until restart. Windows COM providers cannot reliably be forcibly canceled inside the process; a stalled background worker can remain until process exit, without spawning replacements or blocking the UI/exit. This is a response and worker-count bound, not a hard abort guarantee.

Development qualification uses an explicit owned Explorer/Desktop fixture. Set `CTXDROP_FILE_CLICK_POINT=X,Y` and `CTXDROP_FILE_CLICK_EXPECTED` to its absolute file path, or `<none>` for a negative case, then run the `NativeFileClickProbe` test. With both variables absent, that test performs no desktop inspection. This probe qualifies resolution at an observed point; physical shortcut-and-click behavior and hook lifecycle require separate native checks.
