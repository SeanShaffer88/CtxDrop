namespace CtxDrop.UI;

/// <summary>One explicit Windows root, with no shell picker or drive discovery.</summary>
internal sealed class DriveInfoForm : Form
{
    internal static string Caption => Loc.T("drive.title", "Inspect drive");
    internal static string[] Choices() =>
        Enumerable.Range('A', 26).Select(letter => $@"{(char)letter}:\").ToArray();

    readonly ComboBox _roots = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Theme.Surface, ForeColor = Theme.Text,
        AccessibleName = Loc.T("drive.root", "Local fixed drive"), Width = 90, TabIndex = 1,
    };
    readonly Button _inspect;
    readonly Button _dismiss;
    readonly Func<string, CancellationToken, string> _read;
    readonly StatusLabel _status = new() { AutoSize = true, Dock = DockStyle.Fill, UseMnemonic = false };
    CancellationTokenSource? _active;

    internal DriveInfoForm(Func<string, CancellationToken, string>? read = null)
    {
        _read = read ?? ((root, token) => ReadSummary(root, token));
        Text = Caption;
        Icon = Theme.AppIcon;
        Font = SystemFonts.MessageBoxFont;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(550, 250);
        MinimumSize = new Size(400, 260);

        _inspect = Theme.MakeButton(Loc.T("drive.inspect", "Inspect"), Font, async (_, _) => await InspectAsync());
        _inspect.TabIndex = 2;
        _inspect.Enabled = false;
        _dismiss = Theme.MakeButton(Loc.T("button.close", "Close"), Font, (_, _) =>
        {
            if (_active is { } active) active.Cancel();
            else Close();
        });
        _dismiss.Anchor = AnchorStyles.Right;
        _dismiss.TabIndex = 2;
        _roots.Items.AddRange(Choices());
        _roots.SelectedIndex = -1;
        _roots.SelectedIndexChanged += (_, _) =>
        {
            _status.ShowText("");
            _inspect.Enabled = _active is null && _roots.SelectedIndex >= 0;
        };

        var header = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, TabIndex = 0 };
        header.Controls.Add(new Label { Text = _roots.AccessibleName, AutoSize = true, Anchor = AnchorStyles.Left });
        header.Controls.Add(_roots);
        header.Controls.Add(_inspect);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(12) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(_status, 0, 1);
        layout.Controls.Add(_dismiss, 0, 2);
        Controls.Add(layout);
        AcceptButton = _inspect;
        ActiveControl = _roots;
        Shown += (_, _) => _roots.Focus();
    }

    internal async Task InspectAsync()
    {
        if (_active is not null || _roots.SelectedItem is not string root) return;
        using var active = new CancellationTokenSource();
        _active = active;
        _roots.Enabled = _inspect.Enabled = false;
        _dismiss.Text = Loc.T("button.cancel", "Cancel");
        _dismiss.Focus();
        _status.ShowText(Loc.T("drive.busy", "Inspecting drive…"));
        try
        {
            var summary = await Task.Run(() => _read(root, active.Token));
            if (!IsDisposed && !Disposing)
                _status.ShowText(active.IsCancellationRequested ? Cancelled : summary);
        }
        finally
        {
            _active = null;
            if (!IsDisposed && !Disposing)
            {
                _dismiss.Text = Loc.T("button.close", "Close");
                _roots.Enabled = _inspect.Enabled = true;
                _roots.Focus();
            }
        }
    }

    static string Cancelled => Loc.T("inventory.cancelled", "Inspection cancelled.");

    internal static string ReadSummary(string root, CancellationToken token, FixedDriveInfo.IVolume? api = null)
    {
        try
        {
            var report = FixedDriveInfo.Read(root, token, api);
            token.ThrowIfCancellationRequested();
            return Loc.F("drive.report", "File system on {0}  {1}\nCapacity for user  {2:N0} bytes\nFree on volume  {3:N0} bytes\nAvailable to user  {4:N0} bytes",
                report.drive, report.file_system, report.capacity_bytes, report.free_bytes, report.available_bytes);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return Cancelled; }
        catch (Exception)
        {
            // Never expose Windows exception text, device names or mappings.
            return Loc.T("drive.refused", "Cannot read this drive. Choose an available local fixed drive and try again.");
        }
    }

    sealed class StatusLabel : Label
    {
        internal void ShowText(string text)
        {
            Text = text;
            if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.NameChange, -1);
        }
    }

    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (keyData != Keys.Escape) return base.ProcessDialogKey(keyData);
        _dismiss.PerformClick();
        return true;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!e.Cancel) _active?.Cancel();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _active?.Cancel();
        base.Dispose(disposing);
    }
}
