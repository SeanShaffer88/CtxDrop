namespace CtxDrop.UI;

/// <summary>Collects an existing folder without creating anything. The review still must be confirmed.</summary>
internal sealed class BatchOutputFolderDialog : Form
{
    internal string? SelectedDirectory { get; private set; }

    public BatchOutputFolderDialog(string? current)
    {
        Text = Loc.T("review.batchChooseFolder", "Choose output folder…");
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        AutoScaleMode = AutoScaleMode.Font;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var caption = new Label
        {
            Text = Loc.T("review.batchFolderInput", "Existing folder for this run only"),
            AutoSize = true,
        };
        var folder = new TextBox { Width = 425, Text = current ?? "", AccessibleName = caption.Text };
        var browse = new Button { Text = Loc.T("review.batchBrowse", "Browse…"), AutoSize = true };
        var error = new Label { AutoSize = true, MaximumSize = new Size(410, 0), AccessibleRole = AccessibleRole.Alert };
        var use = new Button { Text = Loc.T("review.batchUseFolder", "Use folder"), AutoSize = true };
        var reset = new Button { Text = Loc.T("review.batchUseSettings", "Use Settings folders"), AutoSize = true, DialogResult = DialogResult.Retry, Visible = current is not null };
        var cancel = new Button { Text = Loc.T("button.cancel", "Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel };
        var pathRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        pathRow.Controls.AddRange([folder, browse]);
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        buttons.Controls.AddRange([cancel, use, reset]);
        var content = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Padding = new Padding(12), Dock = DockStyle.Fill };
        content.Controls.Add(caption);
        content.Controls.Add(pathRow);
        content.Controls.Add(error);
        content.Controls.Add(buttons);
        Controls.Add(content);

        AcceptButton = use;
        CancelButton = cancel;
        browse.Click += (_, _) =>
        {
            using var picker = new FolderBrowserDialog
            {
                Description = caption.Text,
                AutoUpgradeEnabled = false,
                ShowNewFolderButton = false,
            };
            if (BatchOutputReview.ValidateFolder(folder.Text) is { } path)
                picker.SelectedPath = path;
            if (picker.ShowDialog(this) == DialogResult.OK) folder.Text = picker.SelectedPath;
        };
        folder.TextChanged += (_, _) => error.Text = "";
        use.Click += (_, _) =>
        {
            SelectedDirectory = BatchOutputReview.ValidateFolder(folder.Text);
            if (SelectedDirectory is null)
            {
                error.Text = Loc.T("review.batchInvalidFolder", "Choose an existing, regular local folder outside protected locations.");
                error.AccessibilityObject.RaiseAutomationNotification(
                    System.Windows.Forms.Automation.AutomationNotificationKind.Other,
                    System.Windows.Forms.Automation.AutomationNotificationProcessing.ImportantMostRecent, error.Text);
                folder.Focus();
                return;
            }
            DialogResult = DialogResult.OK;
        };
        Shown += (_, _) => folder.Focus();
    }
}
