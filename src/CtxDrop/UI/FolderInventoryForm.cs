namespace CtxDrop.UI;

/// <summary>Read-only inspection of exactly the folder chosen in the picker.</summary>
internal sealed class FolderInventoryForm : Form
{
    internal static string Caption => Loc.T("inventory.title", "Inspect folder");
    readonly Button _choose;
    readonly Button _dismiss;
    readonly StatusLabel _status = new() { AutoSize = true, Dock = DockStyle.Fill, UseMnemonic = false };
    readonly ListBox _rows = new()
    {
        Dock = DockStyle.Fill, HorizontalScrollbar = true, IntegralHeight = false,
        BackColor = Theme.Bg, ForeColor = Theme.Text, TabIndex = 1,
    };
    readonly Func<string, CancellationToken, FolderInventory.Report> _scan;
    CancellationTokenSource? _active;

    internal FolderInventoryForm(Func<string, CancellationToken, FolderInventory.Report>? scan = null)
    {
        _scan = scan ?? ((path, token) => FolderInventory.Scan(path, token));
        Text = Caption;
        Icon = Theme.AppIcon;
        Font = SystemFonts.MessageBoxFont;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(630, 370);
        MinimumSize = new Size(420, 300);

        _choose = Theme.MakeButton(Loc.T("inventory.choose", "Choose folder…"), Font, async (_, _) =>
        {
            if (_active is not null) return;
            using var picker = new FolderBrowserDialog
            {
                Description = Loc.T("inventory.picker", "Choose one folder on a local NTFS drive."),
                UseDescriptionForTitle = true, ShowNewFolderButton = false,
            };
            if (picker.ShowDialog(this) == DialogResult.OK)
                await InspectAsync(picker.SelectedPath);
        });
        _choose.AutoSize = true;
        _choose.TabIndex = 0;
        _dismiss = Theme.MakeButton(Loc.T("button.close", "Close"), Font, (_, _) =>
        {
            if (_active is { } active) active.Cancel();
            else Close();
        });
        _dismiss.AutoSize = true;
        _dismiss.TabIndex = 0;
        _rows.AccessibleName = Loc.T("inventory.entries", "Folder entries");
        _status.AccessibleRole = AccessibleRole.StaticText;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(12) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(_choose, 0, 0);
        layout.Controls.Add(_status, 0, 1);
        layout.Controls.Add(_rows, 0, 2);
        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, TabIndex = 2,
        };
        footer.Controls.Add(_dismiss);
        layout.Controls.Add(footer, 0, 3);
        Controls.Add(layout);
        AcceptButton = _choose;

        ActiveControl = _choose;
        Shown += (_, _) => _choose.Focus();
        SetStatus(Loc.T("inventory.intro", "See relative names, empty folders, and possible temporary files. Nothing is changed."));
    }

    internal async Task InspectAsync(string path)
    {
        if (_active is not null || IsDisposed) return;
        using var active = new CancellationTokenSource();
        _active = active;
        _rows.Items.Clear();
        _dismiss.Text = Loc.T("button.cancel", "Cancel");
        _choose.Enabled = false;
        _dismiss.Focus();
        SetStatus(Loc.T("inventory.scanning", "Inspecting folder…"));
        try
        {
            var report = await Task.Run(() => _scan(path, active.Token), active.Token);
            if (active.IsCancellationRequested)
                SetStatus(Loc.T("inventory.cancelled", "Inspection cancelled."));
            else if (!IsDisposed && !Disposing)
            {
                _rows.Items.AddRange(report.Entries.Select(RowText).Cast<object>().ToArray());
                SetStatus(Summary(report));
            }
        }
        catch (OperationCanceledException) when (active.IsCancellationRequested)
        {
            SetStatus(Loc.T("inventory.cancelled", "Inspection cancelled."));
        }
        catch (ToolException)
        {
            SetStatus(Loc.T("inventory.refused", "Cannot inspect this folder. Choose an existing local NTFS folder, not a drive root, link, or online-only folder."));
        }
        finally
        {
            _active = null;
            if (!IsDisposed && !Disposing)
            {
                _dismiss.Text = Loc.T("button.close", "Close");
                _choose.Enabled = true;
                if (_rows.Items.Count != 0) _rows.Focus();
                else _choose.Focus();
            }
        }
    }

    internal static string Summary(FolderInventory.Report report)
    {
        if (report.RootEmpty == true)
            return Loc.T("inventory.empty", "The selected folder is empty.");
        var count = Loc.F("inventory.count", "Entries listed: {0}.", report.Entries.Length);
        var lines = new List<string> { count };
        if (report.Truncated)
        {
            lines.Add(Loc.T("inventory.incomplete", "Inspection stopped at a limit. Some entries were not checked."));
            foreach (var limit in report.Limits)
                lines.Add(limit switch
                {
                    "depth" => Loc.T("inventory.depth", "Folder depth limit reached."),
                    "entries" => Loc.T("inventory.entryLimit", "Entry limit reached."),
                    "time" => Loc.T("inventory.time", "Time limit reached."),
                    _ => Loc.T("inventory.otherLimit", "Inspection limit reached."),
                });
        }
        if (report.Skipped)
            lines.Add(Loc.T("inventory.skipped", "Some entries were skipped. See any notes below."));
        return string.Join(" ", lines);
    }

    internal static string RowText(FolderInventory.Row row)
    {
        var note = row.SkipReason switch
        {
            "target-not-checked" => Loc.T("inventory.link", "Link not followed"),
            "offline-or-recall" => Loc.T("inventory.offline", "Online-only item skipped"),
            "system" => Loc.T("inventory.system", "System item skipped"),
            "depth-limit" => Loc.T("inventory.depth", "Folder depth limit reached."),
            not null => Loc.T("inventory.unreadable", "Not inspected"),
            _ when row.Empty == true => Loc.T("inventory.emptyRow", "Empty folder"),
            _ when row.LikelyTemporary => Loc.T("inventory.tmp", "Possible temporary file"),
            _ when row.Kind == "directory" => Loc.T("inventory.folder", "Folder"),
            _ => null,
        };
        return note is null ? row.Path : $"{row.Path}  —  {note}";
    }

    void SetStatus(string text)
    {
        if (IsDisposed || Disposing) return;
        _status.Text = text;
        _status.Announce();
    }

    sealed class StatusLabel : Label
    {
        internal void Announce()
        {
            if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.NameChange, -1);
        }
    }

    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            _dismiss.PerformClick();
            return true;
        }
        return base.ProcessDialogKey(keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!e.Cancel) _active?.Cancel();
    }
}
