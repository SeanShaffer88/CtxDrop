namespace CtxDrop.UI;

/// <summary>
/// The one watch rule, in plain controls: an on/off switch, a folder, one action,
/// and its parameter source, plus the live state. The dialog works on copies —
/// nothing is written and the running watch does not change until the user saves.
/// </summary>
internal sealed class WatchForm : Form
{
    readonly AppHost _host;
    readonly Settings _settings;
    readonly List<DropAction> _actions;
    readonly CheckBox _enabled = new() { AutoSize = true };
    readonly TextBox _folder = new() { ReadOnly = true, Dock = DockStyle.Fill };
    readonly ComboBox _action = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    readonly ComboBox _preset = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    readonly Label _status = new() { AutoSize = true, UseMnemonic = false };

    public WatchForm(AppHost host)
    {
        _host = host;
        (_settings, _) = SettingsStore.Load();
        _actions = Automation.RunnableActions(_settings);
        Text = Loc.T("watch.title", "Watch folder");
        Icon = Theme.AppIcon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(540, 318);
        Font = SystemFonts.MessageBoxFont;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Padding = new Padding(14);

        _enabled.Text = Loc.T("watch.enable", "&Watch this folder");
        _enabled.TabIndex = 0;
        _folder.TabIndex = 2;
        _folder.AccessibleName = Loc.T("watch.folderName", "Folder");
        var browse = new Button { Text = Loc.T("watch.browse", "&Browse…"), AutoSize = true, TabIndex = 3 };
        browse.Click += (_, _) => Browse();
        _action.TabIndex = 5;
        _action.AccessibleName = Loc.T("watch.actionName", "Action");
        _action.SelectedIndexChanged += (_, _) => FillPresets(selectSaved: false);
        _preset.TabIndex = 7;
        _preset.AccessibleName = Loc.T("watch.presetName", "Preset");

        var note = new Label
        {
            Text = Loc.T("watch.note", "Files already in the folder are checked when you turn the watch on. Subfolders are not watched."),
            AutoSize = true, UseMnemonic = false, MaximumSize = new Size(512, 0),
        };

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 6, TabIndex = 0 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int r = 0; r < 6; r++) grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(_enabled, 0, 0);
        grid.SetColumnSpan(_enabled, 3);
        grid.Controls.Add(RowLabel(Loc.T("watch.folder", "&Folder:"), 1), 0, 1);
        grid.Controls.Add(_folder, 1, 1);
        grid.Controls.Add(browse, 2, 1);
        grid.Controls.Add(RowLabel(Loc.T("watch.action", "&Action:"), 4), 0, 2);
        grid.Controls.Add(_action, 1, 2);
        grid.SetColumnSpan(_action, 2);
        grid.Controls.Add(RowLabel(Loc.T("watch.preset", "&Preset:"), 6), 0, 3);
        grid.Controls.Add(_preset, 1, 3);
        grid.SetColumnSpan(_preset, 2);
        grid.Controls.Add(note, 0, 4);
        grid.SetColumnSpan(note, 3);
        grid.Controls.Add(_status, 0, 5);
        grid.SetColumnSpan(_status, 3);

        var save = new Button { Text = Loc.T("watch.save", "&Save"), AutoSize = true, TabIndex = 0 };
        save.Click += (_, _) => Save();
        var cancel = new Button
        {
            Text = Loc.T("watch.cancel", "Ca&ncel"), AutoSize = true,
            DialogResult = DialogResult.Cancel, TabIndex = 1,
        };
        CancelButton = cancel;
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true, Padding = new Padding(0, 8, 0, 0), TabIndex = 1,
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(save);

        Controls.Add(grid);
        Controls.Add(buttons);

        _enabled.Checked = _settings.Watch.Enabled;
        _folder.Text = _settings.Watch.Folder;
        foreach (var a in _actions) _action.Items.Add(Loc.ActionTitle(a));
        int at = _actions.FindIndex(a => a.Id.Equals(_settings.Watch.ActionId, StringComparison.OrdinalIgnoreCase));
        if (at >= 0) _action.SelectedIndex = at;
        else if (_actions.Count > 0) _action.SelectedIndex = 0;
        FillPresets(selectSaved: true);
        RefreshStatus();
        _host.Watch.StateChanged += OnWatchStateChanged;
        FormClosed += (_, _) => _host.Watch.StateChanged -= OnWatchStateChanged;
    }

    static Label RowLabel(string text, int tabIndex) => new()
    {
        Text = text, AutoSize = true, TabIndex = tabIndex,
        Anchor = AnchorStyles.Left, TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(0, 4, 8, 4),
    };

    void OnWatchStateChanged()
    {
        if (IsDisposed) return;
        BeginInvoke(RefreshStatus);
    }

    void RefreshStatus() => _status.Text = Loc.F("watch.statusLine",
        "Status: {0} · Files run this session: {1}", StateText(), _host.Watch.FilesRunThisSession);

    string StateText() => _host.Watch.State switch
    {
        WatchState.Watching => Loc.T("watch.stateWatching", "Watching"),
        WatchState.FolderMissing => Loc.T("watch.stateMissing", "Folder missing — the watch is paused"),
        WatchState.Stopped => Loc.T("watch.stateStopped", "Stopped after an error"),
        _ => Loc.T("watch.stateOff", "Off"),
    };

    void Browse()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = Loc.T("watch.folderName", "Folder"),
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(_folder.Text) ? _folder.Text : "",
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) _folder.Text = dlg.SelectedPath;
    }

    void FillPresets(bool selectSaved)
    {
        _preset.Items.Clear();
        _preset.Items.Add(Loc.T("watch.presetLast", "Last used values"));
        _preset.SelectedIndex = 0;
        if (_action.SelectedIndex < 0 || _action.SelectedIndex >= _actions.Count) return;
        var action = _actions[_action.SelectedIndex];
        if (!_settings.ParameterPresets.TryGetValue(action.Id, out var presets)) return;
        foreach (var p in presets)
        {
            _preset.Items.Add(p.Name);
            if (selectSaved && string.Equals(p.Name, _settings.Watch.Preset, StringComparison.Ordinal))
                _preset.SelectedIndex = _preset.Items.Count - 1;
        }
    }

    void Save()
    {
        var action = _action.SelectedIndex >= 0 && _action.SelectedIndex < _actions.Count
            ? _actions[_action.SelectedIndex] : null;
        if (_enabled.Checked && (string.IsNullOrWhiteSpace(_folder.Text) || action is null))
        {
            _status.Text = Loc.T("watch.needFolderAction", "Pick a folder and an action first.");
            return;
        }
        var enabled = _enabled.Checked;
        var folder = _folder.Text.Trim();
        var actionId = action?.Id ?? _settings.Watch.ActionId;
        var preset = _preset.SelectedIndex > 0 ? _preset.SelectedItem as string : null;
        SettingsStore.Update(s =>
        {
            s.Watch.Enabled = enabled;
            s.Watch.Folder = folder;
            s.Watch.ActionId = actionId;
            s.Watch.Preset = preset;
        });
        _host.ApplyWatchSettings();
        DialogResult = DialogResult.OK;
        Close();
    }
}
