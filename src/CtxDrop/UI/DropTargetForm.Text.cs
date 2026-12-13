using System.Runtime.InteropServices;

namespace CtxDrop.UI;

internal sealed partial class DropTargetForm
{
    ContextMenuStrip? _textMenu;

    /// <summary>Read only on an explicit Paste command. Files and images keep their existing routes.</summary>
    internal void PasteFromClipboard()
    {
        try
        {
            var data = Clipboard.GetDataObject();
            if (data?.GetDataPresent(DataFormats.FileDrop) == true)
            {
                if (data.GetData(DataFormats.FileDrop) is string[] paths)
                {
                    var files = paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToArray();
                    if (files.Length > 0) _host.OpenMenu(files, Visible ? Bounds : null);
                }
                return;
            }
            if (data?.GetDataPresent(DataFormats.Bitmap) == true && data.GetData(DataFormats.Bitmap) is Image image)
            {
                string saved;
                using (image)
                {
                    saved = ClipboardFile(".png");
                    image.Save(saved, System.Drawing.Imaging.ImageFormat.Png);
                }
                _host.OpenMenu([saved], Visible ? Bounds : null);
                return;
            }

            PresentTextTransfer(TextTransfer.Read(data, out var text), text,
                Visible ? PointToScreen(new Point(0, Height)) : Cursor.Position);
        }
        catch (Exception ex) when (ex is ExternalException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            // Do not report exception data from foreign clipboard objects or text.
            TextNotice(Loc.T("target.textReadFailed", "Cannot read this item. Try again."));
        }
    }

    void PresentTextTransfer(TextTransfer.State state, string? text, Point screenPoint)
    {
        if (IsDisposed) return;
        _textMenu?.Close();
        if (state != TextTransfer.State.Ready || text is null)
        {
            TextNotice(state switch
            {
                TextTransfer.State.Protected => Loc.T("target.textProtected", "The source marked this text private. CtxDrop left it unchanged."),
                TextTransfer.State.TooLarge => Loc.T("target.textTooLarge", "This text is too long. Try a shorter selection."),
                _ => Loc.T("target.pasteEmpty", "The clipboard has nothing that CtxDrop can use"),
            });
            return;
        }

        var menu = new ContextMenuStrip
        {
            Renderer = new ThemedMenuRenderer(),
            AccessibleName = Loc.T("target.textActions", "Text actions"),
        };
        _textMenu = menu;
        menu.Items.Add(Loc.T("target.textCopy", "&Copy text"), null, (_, _) => CopyIntakeText(text));
        if (TextIntake.DescribeLink(text) is { } link)
        {
            if (link.Clean is { } clean)
                menu.Items.Add(Loc.T("target.textCopyCleanLink", "Copy c&lean link"), null, (_, _) => CopyIntakeText(clean));
            menu.Items.Add(Loc.T("target.textCopyMarkdown", "Copy as &Markdown link"), null, (_, _) => CopyIntakeText(link.Markdown));
        }
        else
        {
            var trimmed = text.Trim();
            if (trimmed != text)
                menu.Items.Add(Loc.T("target.textCopyTrimmed", "Copy &trimmed text"), null, (_, _) => CopyIntakeText(trimmed));
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Loc.T("target.textSave", "&Save text for file actions…"), null, (_, _) => SaveIntakeText(text));
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_textMenu, menu)) _textMenu = null;
            // Let the menu finish dispatching a click before dropping its handlers and payload.
            if (menu.IsHandleCreated) menu.BeginInvoke(menu.Dispose);
            else menu.Dispose();
        };
        menu.Show(screenPoint);
    }

    void CopyIntakeText(string text)
    {
        try { Clipboard.SetText(text, TextDataFormat.UnicodeText); }
        catch (ExternalException) { TextNotice(Loc.T("target.textCopyFailed", "Cannot copy right now. Try again.")); }
    }

    void SaveIntakeText(string text)
    {
        using var dialog = new SaveFileDialog
        {
            Title = Loc.T("target.textSave", "&Save text for file actions…").Replace("&", "", StringComparison.Ordinal),
            Filter = Loc.T("target.textFileFilter", "Text files (*.txt)") + "|*.txt",
            DefaultExt = "txt",
            AddExtension = true,
            CheckPathExists = true,
            RestoreDirectory = true,
            OverwritePrompt = false, // Even explicit Save does not replace an existing file.
        };
        if (dialog.ShowDialog(Visible ? this : null) != DialogResult.OK) return;
        try
        {
            TextIntake.SaveNew(dialog.FileName, text);
            _host.OpenMenu([dialog.FileName], Visible ? Bounds : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            TextNotice(Loc.T("target.textSaveFailed", "Cannot save a new text file here. Choose a new name or another folder."));
        }
    }

    void TextNotice(string message)
    {
        if (Visible) _tip.Show(message, this, 0, -S(28), 2500);
        else MessageBox.Show(message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
