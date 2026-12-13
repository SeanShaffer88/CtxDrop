namespace CtxDrop.UI;

/// <summary>Native confirmation for an existing action that changes or deletes files.</summary>
internal static class FileChangeConfirmation
{
    public static TaskDialogPage Create(string heading, string text, TaskDialogButton confirm)
    {
        var cancel = TaskDialogButton.Cancel;
        return new TaskDialogPage
        {
            Caption = "CtxDrop",
            Heading = heading,
            Text = text,
            Icon = TaskDialogIcon.Warning,
            Buttons = { confirm, cancel },
            // Win32 otherwise makes the first button the default for Enter.
            DefaultButton = cancel,
        };
    }
}
