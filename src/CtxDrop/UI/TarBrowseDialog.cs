namespace CtxDrop.UI;

/// <summary>One task: inspect an explicitly selected TAR. No extraction or saved report.</summary>
internal sealed class TarBrowseDialog : Form
{
    readonly InputItem item;
    readonly TextBox filter = new()
    {
        Dock = DockStyle.Fill, AccessibleName = Loc.T("tarBrowse.filter", "Filter TAR members"),
        PlaceholderText = Loc.T("tarBrowse.placeholder", "Filter by name"), Enabled = false
    };
    readonly ListView members = new()
    {
        Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true,
        HideSelection = false, AccessibleName = Loc.T("tarBrowse.members", "TAR members"),
        ShowItemToolTips = true, MultiSelect = false
    };
    readonly Label heading = new()
    {
        Text = Loc.T("tarBrowse.intro", "Uncompressed USTAR only. Metadata is inspected; file contents are not verified or extracted."),
        Dock = DockStyle.Fill, AutoSize = true, UseMnemonic = false
    };
    readonly StatusLabel status = new()
    {
        Dock = DockStyle.Fill, AutoSize = true, UseMnemonic = false, AccessibleRole = AccessibleRole.StatusBar
    };
    readonly Button close;
    readonly Func<InputItem, CancellationToken, Task<TarBrowse.Snapshot>> inspect;
    CancellationTokenSource? active;
    TarBrowse.Snapshot? snapshot;

    internal TarBrowseDialog(InputItem input, Func<InputItem, CancellationToken, Task<TarBrowse.Snapshot>>? reader = null)
    {
        item = input;
        inspect = reader ?? TarBrowse.Inspect;
        Text = Loc.T("action.archive.tar.browse", "Browse TAR contents");
        Icon = Theme.AppIcon; Font = SystemFonts.MessageBoxFont;
        StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
        AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(700, 430);
        BackColor = Theme.Bg; ForeColor = Theme.Text;
        members.BackColor = filter.BackColor = Theme.Surface;
        members.ForeColor = filter.ForeColor = Theme.Text;
        members.Columns.Add(Loc.T("tarBrowse.path", "Member path"), 390);
        members.Columns.Add(Loc.T("tarBrowse.type", "Type"), 90);
        members.Columns.Add(Loc.T("tarBrowse.bytes", "Bytes"), 95, HorizontalAlignment.Right);
        close = Theme.MakeButton(Loc.T("button.close", "Close"), Font, (_, _) => Dismiss());
        close.AutoSize = true;
        close.Anchor = AnchorStyles.Right;
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(12)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(heading, 0, 0);
        layout.Controls.Add(filter, 0, 1);
        layout.Controls.Add(members, 0, 2);
        layout.Controls.Add(status, 0, 3);
        layout.Controls.Add(close, 0, 4);
        Controls.Add(layout);
        filter.TabIndex = 0; members.TabIndex = 1; close.TabIndex = 2;
        filter.TextChanged += (_, _) => Populate();
        members.ClientSizeChanged += (_, _) => FitColumns();
        ClientSizeChanged += (_, _) => FitText(layout);
        DpiChanged += (_, _) => BeginInvoke(() => FitWindow(layout));
        Shown += async (_, _) => { FitWindow(layout); await InspectAsync(); };
    }

    void FitWindow(TableLayoutPanel layout)
    {
        var area = Screen.FromControl(this).WorkingArea;
        var preferred = ZipSelectionDialog.PreferredWindowSize(DeviceDpi, area.Size);
        MinimumSize = Size.Empty;
        Size = preferred;
        MinimumSize = new Size(Math.Min(preferred.Width, 460 * DeviceDpi / 96),
            Math.Min(preferred.Height, 300 * DeviceDpi / 96));
        Location = new Point(Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - Width)),
            Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - Height)));
        FitText(layout); FitColumns();
    }

    void FitText(TableLayoutPanel layout)
    {
        int width = Math.Max(1, ClientSize.Width - layout.Padding.Horizontal - 12);
        heading.MaximumSize = status.MaximumSize = new Size(width, 0);
    }

    void FitColumns()
    {
        int scale(int logical) => Math.Max(1, logical * DeviceDpi / 96);
        int available = Math.Max(1, members.ClientSize.Width - scale(24));
        int type = Math.Max(scale(70), available / 6);
        int bytes = Math.Max(scale(90), available / 5);
        members.Columns[0].Width = Math.Max(scale(130), available - type - bytes);
        members.Columns[1].Width = type; members.Columns[2].Width = bytes;
    }

    internal async Task InspectAsync()
    {
        if (active is not null || IsDisposed) return;
        using var request = new CancellationTokenSource();
        active = request;
        snapshot = null; members.Items.Clear(); filter.Enabled = false;
        close.Text = Loc.T("button.cancel", "Cancel");
        close.Focus();
        status.ShowText(Loc.T("tarBrowse.busy", "Checking TAR metadata. Nothing is being extracted."));
        try
        {
            var found = await Task.Run(() => inspect(item, request.Token), request.Token);
            if (IsDisposed || Disposing || request.IsCancellationRequested) return;
            snapshot = found; filter.Enabled = true;
            Populate();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (ToolException ex)
        {
            // TarBrowse exposes fixed validation text only; no raw exception or selected path.
            if (!IsDisposed && !Disposing) status.ShowText(ex.Message);
        }
        catch (Exception)
        {
            if (!IsDisposed && !Disposing)
                status.ShowText(Loc.T("tarBrowse.refused", "Cannot inspect this TAR. Nothing was extracted."));
        }
        finally
        {
            active = null;
            if (!IsDisposed && !Disposing)
            {
                close.Text = Loc.T("button.close", "Close");
                if (request.IsCancellationRequested)
                    status.ShowText(Loc.T("inventory.cancelled", "Inspection cancelled."));
                if (filter.Enabled) filter.Focus(); else close.Focus();
            }
        }
    }

    void Populate()
    {
        if (snapshot is null) return;
        members.BeginUpdate();
        try
        {
            members.Items.Clear();
            foreach (var member in snapshot.Members.Where(m => m.Name.Contains(filter.Text, StringComparison.OrdinalIgnoreCase)))
            {
                var row = new ListViewItem(member.Name) { ToolTipText = member.Name };
                row.SubItems.Add(member.Directory ? Loc.T("tarBrowse.folder", "Folder") : Loc.T("tarBrowse.file", "File"));
                row.SubItems.Add(member.Length.ToString("N0"));
                members.Items.Add(row);
            }
        }
        finally { members.EndUpdate(); }
        status.ShowText(Loc.F("tarBrowse.summary", "{0:N0} shown of {1:N0} members. {2:N0} payload bytes in the archive. Nothing extracted.",
            members.Items.Count, snapshot.Members.Count, snapshot.PayloadBytes));
    }

    void Dismiss()
    {
        if (active is { } request) request.Cancel(); else Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!e.Cancel) active?.Cancel();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) active?.Cancel();
        base.Dispose(disposing);
    }
    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (keyData != Keys.Escape) return base.ProcessDialogKey(keyData);
        Dismiss();
        return true;
    }

    sealed class StatusLabel : Label
    {
        internal void ShowText(string text)
        {
            Text = text;
            if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.NameChange, -1);
        }
    }
}
