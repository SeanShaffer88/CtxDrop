namespace CtxDrop.UI;

internal sealed partial class SettingsForm
{
    SettingsPage BuildShortcuts(Control windowsShortcuts, Control fileClick)
    {
        // Retain the existing held-click controls and their handlers, while
        // letting measured compact pages break between its logical rows.
        var heldRows = fileClick.Controls.Cast<Control>().ToArray();
        fileClick.Controls.Clear(); fileClick.Dispose();
        return new SettingsPage(Loc.T("settings.shortcuts", "Shortcuts"), separate: true)
            .Add(Loc.T("settings.keyboard", "Keyboard"),
                [Labeled(Loc.T("target.hotkey", "&Hotkey"), _hotkey), _hotkeyNote, ..heldRows])
            .Add(Loc.T("settings.windowsShortcuts", "Windows Shortcuts"), windowsShortcuts);
    }
}
