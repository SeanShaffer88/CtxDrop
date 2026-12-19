using System.Text.Json;

namespace CtxDrop.UI;

internal sealed partial class SettingsForm
{
    Control BuildAppearanceTransferControls()
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = true };
        var export = new Button { Name = "ExportAppearancePreferences", AutoSize = true,
            Text = Loc.T("settings.exportAppearance", "Export appearance…") };
        var import = new Button { Name = "ImportAppearancePreferences", AutoSize = true,
            Text = Loc.T("settings.importAppearance", "Review appearance import…") };
        export.Click += (_, _) => ExportAppearance();
        import.Click += (_, _) => ReviewAppearanceImport();
        row.Controls.AddRange([export, import]);
        return row;
    }

    void ExportAppearance()
    {
        using var dialog = new SaveFileDialog
        {
            Title = Loc.T("settings.exportAppearance", "Export appearance…"),
            Filter = Loc.T("settings.preferencesJsonFiles", "CtxDrop appearance files (*.json)|*.json"),
            FileName = "CtxDrop-appearance.json",
            AddExtension = true, DefaultExt = "json", CheckPathExists = true, OverwritePrompt = false,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            AppearanceTransfer.ExportFile(dialog.FileName, SettingsStore.ReviewAppearance());
            MessageBox.Show(this, Loc.T("settings.appearanceExported", "Appearance preferences exported."), "CtxDrop",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) when (IsTransferError(ex))
        {
            ShowTransferError(Loc.T("settings.appearanceExportFailed",
                "CtxDrop could not export these preferences. Choose a new local JSON file. Existing files are not replaced."),
                ex);
        }
    }

    void ReviewAppearanceImport()
    {
        using var dialog = new OpenFileDialog
        {
            Title = Loc.T("settings.importAppearance", "Review appearance import…"),
            Filter = Loc.T("settings.preferencesJsonFiles", "CtxDrop appearance files (*.json)|*.json"),
            CheckFileExists = true, CheckPathExists = true, Multiselect = false,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        bool saved = false;
        try
        {
            var proposed = AppearanceTransfer.ImportFile(dialog.FileName);
            var before = SettingsStore.ReviewAppearance();
            if (before == proposed)
            {
                MessageBox.Show(this, Loc.T("settings.appearanceNoChange", "These appearance preferences are already in use."),
                    "CtxDrop", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var review = MakeAppearanceImportReview(before, proposed);
            if (TaskDialog.ShowDialog(this, review.Page) != review.Apply) return;
            if (!SettingsStore.ApplyReviewedAppearance(before, proposed)) return;
            saved = true;

            _target.ApplyImportedAppearance(proposed);
            MessageBox.Show(this, Loc.T("settings.appearanceImported",
                "Appearance preferences imported. Reopen Settings to see the new selections."),
                "CtxDrop", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Close();
        }
        catch (Exception ex) when (IsTransferError(ex))
        {
            ShowTransferError(saved
                ? Loc.T("settings.appearanceRefreshFailed", "Appearance preferences were saved. Reopen CtxDrop to apply them.")
                : Loc.T("settings.appearanceImportFailed", "CtxDrop could not import these preferences. No appearance changes were applied."), ex);
            if (saved) Close();
        }
    }

    internal static (TaskDialogPage Page, TaskDialogButton Apply, TaskDialogButton Cancel) MakeAppearanceImportReview(
        AppearancePreferences before, AppearancePreferences proposed)
    {
        var apply = new TaskDialogButton(Loc.T("settings.appearanceApply", "Apply appearance"));
        var cancel = TaskDialogButton.Cancel;
        string Note(string label, string oldValue, string newValue) =>
            Loc.F("settings.appearanceReviewValue", "{0}: {1} → {2}", label, oldValue, newValue);
        string Tint(int n) => n.ToString(CultureInfo.CurrentCulture) + "%";
        string Accent(string hex) => hex.Length == 0 ? Loc.T("settings.appearanceDefaultAccent", "Default color") : hex;
        string lines = string.Join(Environment.NewLine, new[] {
            Note(Loc.T("settings.appearanceMenuTheme", "Menu and window theme"), before.Theme, proposed.Theme),
            Note(Loc.T("settings.dropBoxTheme", "Drop Box Theme"), before.TileTheme, proposed.TileTheme),
            Note(Loc.T("settings.appearanceAccent", "Accent"), Accent(before.Accent), Accent(proposed.Accent)),
            Note(Loc.T("settings.backgroundOpacity", "Background Opacity"), Tint(before.GlassOpacity), Tint(proposed.GlassOpacity)),
            Note(Loc.T("settings.appearanceLanguage", "Language"), before.Language, proposed.Language),
        });
        var page = new TaskDialogPage
        {
            Caption = "CtxDrop",
            Heading = Loc.T("settings.appearanceReview", "Review appearance changes"),
            Text = Loc.T("settings.appearanceReviewScope", "Only these appearance preferences can change.") +
                Environment.NewLine + Environment.NewLine + lines,
            Buttons = { apply, cancel },
            DefaultButton = cancel,
            AllowCancel = true,
        };
        return (page, apply, cancel);
    }

    static bool IsTransferError(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or JsonException or NotSupportedException;

    void ShowTransferError(string message, Exception ex)
    {
        // File system exceptions can contain the user's private paths. Our validation errors have
        // fixed messages, not data copied from the imported file.
        if (ex is InvalidDataException) message += Environment.NewLine + Environment.NewLine + ex.Message;
        MessageBox.Show(this, message, "CtxDrop", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
}
