namespace CtxDrop.UI;

/// <summary>
/// The undo backups, as a plain list the user manages: every run that created files
/// recorded one batch in a folder on disk. Restore undoes a batch; Delete makes its run
/// un-undoable and frees the space. Standard controls only, so the list reads and works
/// the same for every user.
/// </summary>
internal sealed class BackupsForm : Form
{
    readonly Settings _settings;
    readonly Func<IWin32Window, TaskDialogPage, TaskDialogButton> _showRestoreConfirmation;
    readonly Func<IWin32Window, string, string?> _pickCopyPath;
    readonly ListBox _list = new() { Dock = DockStyle.Top, Height = 190 };
    readonly TextBox _report = new()
    {
        Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
        ScrollBars = ScrollBars.Vertical, WordWrap = true,
    };
    readonly Button _saveCopy = new() { AutoSize = true };
    readonly Button _restore = new() { AutoSize = true };
    readonly Button _delete = new() { AutoSize = true };
    List<BackupBatch> _batches = [];
    bool _copying;

    /// <summary>True when hosted as a page of the Manage window: Close asks the
    /// host to hide the page (<see cref="Finished"/>) instead of closing a dialog.
    /// Both modes ask before restoring or deleting a backup.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool Embedded { get; set; }

    /// <summary>Raised when the page is done and wants to give the window back
    /// (embedded mode only; a dialog just closes).</summary>
    internal event Action? Finished;

    public BackupsForm(Settings settings)
        : this(settings, static (owner, page) => TaskDialog.ShowDialog(owner, page))
    {
    }

    internal BackupsForm(Settings settings, Func<IWin32Window, TaskDialogPage, TaskDialogButton> showRestoreConfirmation,
        Func<IWin32Window, string, string?>? pickCopyPath = null)
    {
        _settings = settings;
        _showRestoreConfirmation = showRestoreConfirmation;
        _pickCopyPath = pickCopyPath ?? PickCopyPath;
        Text = Loc.T("backups.title", "Undo backups");
        Icon = Theme.AppIcon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(580, 430);
        Font = SystemFonts.MessageBoxFont;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Padding = new Padding(14);

        var root = new Label
        {
            Dock = DockStyle.Top, AutoSize = true, UseMnemonic = false, Padding = new Padding(0, 0, 0, 8), TabIndex = 0,
            Text = Loc.F("backups.root", "Backup folder: {0}", BackupStore.Root(settings)),
        };
        _list.BackColor = Theme.Bg;
        _list.ForeColor = Theme.Text;
        _list.AccessibleName = Loc.T("backups.listName", "Backup list");
        _list.TabIndex = 1;
        _list.DoubleClick += (_, _) => { if (_restore.Enabled) RestoreSelected(); };
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _report.BackColor = Theme.Bg;
        _report.ForeColor = Theme.Text;
        _report.AccessibleName = Loc.T("backups.reportName", "Report");
        _report.TabIndex = 3;

        _saveCopy.Text = Loc.T("backups.saveCopy", "Save a copy…");
        _saveCopy.AccessibleDescription = Loc.T("backups.copyKeepsCurrent", "Your current file stays unchanged.");
        _saveCopy.TabIndex = 0;
        _saveCopy.Click += async (_, _) => await SaveCopySelectedAsync();
        _restore.Text = Loc.T("backups.restore", "&Restore");
        _restore.Tag = "primary"; // the window's main action wears the accent
        _restore.TabIndex = 1;
        _restore.Click += (_, _) => RestoreSelected();
        _delete.Text = Loc.T("backups.delete", "&Delete");
        _delete.TabIndex = 2;
        _delete.Click += (_, _) => DeleteSelected();
        var close = new Button { Text = Loc.T("backups.close", "&Close"), AutoSize = true, DialogResult = DialogResult.Cancel, TabIndex = 3 };
        close.Click += (_, _) => { if (Embedded) Finished?.Invoke(); };
        CancelButton = close;

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true, Padding = new Padding(0, 8, 0, 0), TabIndex = 2,
        };
        buttons.Controls.Add(close);
        buttons.Controls.Add(_delete);
        buttons.Controls.Add(_restore);
        buttons.Controls.Add(_saveCopy);

        Controls.Add(_report);
        Controls.Add(buttons);
        Controls.Add(_list);
        Controls.Add(root);

        // One painter for the whole tree, and the list draws its own rows:
        // a stock list box keeps the system window color and selection blue
        // whatever the window wears. (The colors set on _list and _report
        // above are the dialog's own start; the painter settles them.)
        Theme.PaintTree(this);
        Theme.OwnerDrawList(_list);

        Reload("");
    }

    void Reload(string report)
    {
        _batches = BackupStore.List(_settings);
        _list.Items.Clear();
        foreach (var b in _batches)
            _list.Items.Add(Loc.F("backups.line", "{0} · {1} · {2} in, {3} out · {4}",
                b.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture),
                b.ActionTitle, b.Inputs.Count, b.Outputs.Count, FormatSize(BackupStore.SizeOf(b))));
        if (_batches.Count > 0) _list.SelectedIndex = 0;
        _report.Text = _batches.Count == 0
            ? Loc.T("backups.empty", "There are no backups. CtxDrop makes a backup when a run creates files.")
            : report;
        UpdateButtons();
    }

    void UpdateButtons()
    {
        var batch = Selected;
        _saveCopy.Enabled = !_copying && BackupCopy.SingleOriginal(batch) is not null;
        _restore.Enabled = !_copying && batch is { Status: "completed" };
        _delete.Enabled = !_copying && batch is not null;
    }

    BackupBatch? Selected => _list.SelectedIndex >= 0 && _list.SelectedIndex < _batches.Count
        ? _batches[_list.SelectedIndex] : null;

    async Task SaveCopySelectedAsync()
    {
        if (_copying || Selected is not { } batch || BackupCopy.SingleOriginal(batch) is not { } original) return;
        var name = Path.GetFileName(original.Path);
        var suffix = Loc.T("backups.copySuffix", " (backup)");
        var suggested = OutputPlanner.SafeStem(Path.GetFileNameWithoutExtension(name) + suffix) + Path.GetExtension(name);
        var destination = _pickCopyPath(this, suggested);
        if (destination is null) return;

        _copying = true;
        UpdateButtons();
        _report.Text = Loc.T("backups.copyProgress", "Saving a backup copy…");
        var result = await Task.Run(() => BackupCopy.Save(batch, destination));
        _copying = false;
        if (IsDisposed) return;
        _report.Text = result switch
        {
            BackupCopy.Result.Saved => Loc.F("backups.copySaved", "Saved a copy to {0}. Your current file stayed unchanged.", destination),
            BackupCopy.Result.NameTaken => Loc.T("backups.copyNameTaken", "That name is in use. Choose a different name. No file was replaced."),
            _ => Loc.T("backups.copyUnavailable", "Cannot save a copy. Check that the backup is available and choose a folder outside Backups."),
        };
        UpdateButtons();
    }

    static string? PickCopyPath(IWin32Window owner, string suggested)
    {
        using var picker = new SaveFileDialog
        {
            Title = Loc.T("backups.copyKeepsCurrent", "Your current file stays unchanged."),
            FileName = suggested,
            AddExtension = false,
            CheckPathExists = true,
            OverwritePrompt = false, // The copy never replaces an existing file.
            RestoreDirectory = true,
        };
        return picker.ShowDialog(owner) == DialogResult.OK ? picker.FileName : null;
    }

    void RestoreSelected()
    {
        if (_copying || Selected is not { Status: "completed" } batch) return;
        var restore = new TaskDialogButton(Loc.T("backups.restore", "&Restore"));
        var page = FileChangeConfirmation.Create(
            Loc.T("backups.confirmRestore", "Restore this backup?"),
            Loc.F("backups.restoreEffects", "{0}\n\nRestore can replace current files with saved copies. It can delete files that this run made.", batch.ActionTitle),
            restore);
        if (_showRestoreConfirmation(this, page) != restore) return;
        try
        {
            var lines = BackupStore.Restore(batch);
            Reload(string.Join(Environment.NewLine, lines));
        }
        catch (BackupStore.RestoreBlockedException ex)
        {
            Log.Error("Restore from Backups stopped", ex);
            Reload(ex.Message);
        }
    }

    void DeleteSelected()
    {
        if (_copying || Selected is not { } batch) return;
        var yes = new TaskDialogButton(Loc.T("backups.delete", "&Delete"));
        var page = FileChangeConfirmation.Create(
            Loc.T("backups.confirmDelete", "Delete this backup? Then you cannot undo the run."), batch.ActionTitle, yes);
        if (TaskDialog.ShowDialog(this, page) != yes) return;
        BackupStore.Delete(batch);
        Reload("");
    }

    static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024):0.#} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):0.##} GB",
    };
}
