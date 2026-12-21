namespace CtxDrop.UI;

internal static class KeyboardHelp
{
    internal static TaskDialogPage Create()
    {
        var close = TaskDialogButton.Close;
        return new TaskDialogPage
        {
            Caption = "CtxDrop",
            Heading = Loc.T("keyboard.help", "Keyboard shortcuts"),
            Text = Loc.T("keyboard.dropBox", "Drop-Box: Press Enter, the Menu key, or Shift+F10 to open its menu. Press Ctrl+V to paste.") + "\n\n"
                + Loc.T("keyboard.actions", "Action picker: Press Tab to move between controls. In search, type to filter. Press Up or Down to select a category, then Enter or Right to open it. Press Esc to go back or clear the search."),
            Icon = TaskDialogIcon.Information,
            AllowCancel = true,
            Buttons = { close },
            DefaultButton = close,
        };
    }
}
