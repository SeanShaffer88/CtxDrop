namespace CtxDrop.UI;

/// <summary>
/// The watch rules, in plain controls: a list of rules on top, and the selected
/// rule's editor under it — an on/off switch, a folder, one action, and its
/// parameter source, plus the rule's live state. The dialog works on copies —
/// nothing is written and the running watches do not change until the user saves.
/// </summary>
internal sealed class WatchForm : Form
{
    /// <summary>One rule as the dialog edits it: a copy of the saved rule, whether it
    /// came from the saved settings, and the running watch for its folder, if any.</summary>
    sealed class Entry
    {
        public required WatchSettings Rule;
        public bool Saved;
        public FolderWatchService? Service;
    }

    readonly AppHost _host;
    readonly Settings _settings;
    readonly List<DropAction> _actions;
    readonly List<Entry> _entries = [];
    readonly ListBox _list = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    readonly CheckBox _enabled = new() { AutoSize = true };
    readonly TextBox _folder = new() { ReadOnly = true, Dock = DockStyle.Fill };
    readonly ComboBox _action = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    readonly ComboBox _preset = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    readonly TextBox _match = new() { Dock = DockStyle.Fill };
    readonly ListBox _previewList = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    readonly Label _status = new() { AutoSize = true, UseMnemonic = false };
    Entry? _current;

    /// <summary>True when hosted as a page of the Manage window: a save still
    /// saves, but the end of a save or a Cancel asks the host to hide the page
    /// (<see cref="Finished"/>) instead of closing a dialog.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool Embedded { get; set; }

    /// <summary>Raised when the page is done and wants to give the window back
    /// (embedded mode only; a dialog just closes).</summary>
    internal event Action? Finished;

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
        ClientSize = new Size(560, 648);
        Font = SystemFonts.MessageBoxFont;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Padding = new Padding(14);

        foreach (var rule in _settings.WatchRules)
            _entries.Add(new Entry
            {
                Rule = Copy(rule),
                Saved = true,
                Service = rule.Folder.Length > 0 ? _host.WatchServiceFor(rule.Folder) : null,
            });
        if (_entries.Count == 0) _entries.Add(new Entry { Rule = new WatchSettings() });

        _list.TabIndex = 0;
        _list.AccessibleName = Loc.T("watch.rulesName", "Rules");
        _list.SelectedIndexChanged += (_, _) => SelectEntry(_list.SelectedIndex);
        var add = new Button { Text = Loc.T("watch.add", "Add &rule"), AutoSize = true, TabIndex = 1 };
        add.Click += (_, _) => AddRule();
        var remove = new Button { Text = Loc.T("watch.remove", "Remo&ve rule"), AutoSize = true, TabIndex = 2 };
        remove.Click += (_, _) => RemoveRule();
        var listButtons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, AutoSize = true,
            TabIndex = 1, Padding = new Padding(8, 0, 0, 0),
        };
        listButtons.Controls.Add(add);
        listButtons.Controls.Add(remove);
        var listArea = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, TabIndex = 0 };
        listArea.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        listArea.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        listArea.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        listArea.Controls.Add(_list, 0, 0);
        listArea.Controls.Add(listButtons, 1, 0);

        _enabled.Text = Loc.T("watch.enable", "&Watch this folder");
        _enabled.TabIndex = 3;
        _folder.TabIndex = 5;
        _folder.AccessibleName = Loc.T("watch.folderName", "Folder");
        var browse = new Button { Text = Loc.T("watch.browse", "&Browse…"), AutoSize = true, TabIndex = 6 };
        browse.Click += (_, _) => Browse();
        _action.TabIndex = 8;
        _action.AccessibleName = Loc.T("watch.actionName", "Action");
        _action.SelectedIndexChanged += (_, _) => FillPresets(null);
        _preset.TabIndex = 10;
        _preset.AccessibleName = Loc.T("watch.presetName", "Preset");
        _match.TabIndex = 12;
        _match.AccessibleName = Loc.T("watch.match", "&Match:").Replace("&", "").TrimEnd(':');

        var note = new Label
        {
            Text = Loc.T("watch.note", "When you start the watch, CtxDrop examines the files that are already in the folder. CtxDrop does not watch subfolders.")
                + " " + Loc.T("watch.matchHint", "Type extensions such as .png and name patterns such as IMG_*. Put a comma between the items. If the match list is empty, CtxDrop uses all files."),
            AutoSize = true, UseMnemonic = false, MaximumSize = new Size(532, 0),
        };

        var editor = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 6, TabIndex = 2 };
        editor.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        editor.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int r = 0; r < 6; r++) editor.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        editor.Controls.Add(_enabled, 0, 0);
        editor.SetColumnSpan(_enabled, 3);
        editor.Controls.Add(RowLabel(Loc.T("watch.folder", "&Folder:"), 4), 0, 1);
        editor.Controls.Add(_folder, 1, 1);
        editor.Controls.Add(browse, 2, 1);
        editor.Controls.Add(RowLabel(Loc.T("watch.action", "&Action:"), 7), 0, 2);
        editor.Controls.Add(_action, 1, 2);
        editor.SetColumnSpan(_action, 2);
        editor.Controls.Add(RowLabel(Loc.T("watch.preset", "&Preset:"), 9), 0, 3);
        editor.Controls.Add(_preset, 1, 3);
        editor.SetColumnSpan(_preset, 2);
        editor.Controls.Add(RowLabel(Loc.T("watch.match", "&Match:"), 11), 0, 4);
        editor.Controls.Add(_match, 1, 4);
        editor.SetColumnSpan(_match, 2);
        editor.Controls.Add(_status, 0, 5);
        editor.SetColumnSpan(_status, 3);

        var previewButton = new Button { Text = Loc.T("watch.preview", "Prev&iew"), AutoSize = true, TabIndex = 13 };
        previewButton.Click += (_, _) => ShowPreview();
        _previewList.TabIndex = 14;
        _previewList.AccessibleName = Loc.T("watch.preview", "Prev&iew").Replace("&", "");
        var previewHead = new FlowLayoutPanel { AutoSize = true, TabIndex = 3 };
        previewHead.Controls.Add(previewButton);
        var previewPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, TabIndex = 3 };
        previewPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        previewPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 110));
        previewPanel.Controls.Add(previewHead, 0, 0);
        previewPanel.Controls.Add(_previewList, 0, 1);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, TabIndex = 0 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 118));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(listArea, 0, 0);
        root.Controls.Add(editor, 0, 1);
        root.Controls.Add(previewPanel, 0, 2);
        root.Controls.Add(note, 0, 3);

        var save = new Button { Text = Loc.T("watch.save", "&Save"), AutoSize = true, TabIndex = 0, Tag = "primary" };
        save.Click += (_, _) => Save();
        var cancel = new Button
        {
            Text = Loc.T("watch.cancel", "Ca&ncel"), AutoSize = true,
            DialogResult = DialogResult.Cancel, TabIndex = 1,
        };
        cancel.Click += (_, _) => { if (Embedded) Finished?.Invoke(); };
        CancelButton = cancel;
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true, Padding = new Padding(0, 8, 0, 0), TabIndex = 1,
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(save);

        Controls.Add(root);
        Controls.Add(buttons);

        Theme.PaintTree(this);
        Theme.OwnerDrawList(_list);
        Theme.OwnerDrawList(_previewList);

        foreach (var a in _actions) _action.Items.Add(Loc.ActionTitle(a));
        RefreshList(-1);
        if (_entries.Count > 0) _list.SelectedIndex = 0;
        foreach (var svc in _entries.Select(e => e.Service).OfType<FolderWatchService>().Distinct())
            svc.StateChanged += OnWatchStateChanged;
        FormClosed += (_, _) =>
        {
            foreach (var svc in _entries.Select(e => e.Service).OfType<FolderWatchService>().Distinct())
                svc.StateChanged -= OnWatchStateChanged;
        };
    }

    static WatchSettings Copy(WatchSettings rule) => new()
    {
        Enabled = rule.Enabled, Folder = rule.Folder, ActionId = rule.ActionId, Preset = rule.Preset,
        Match = rule.Match,
    };

    static Label RowLabel(string text, int tabIndex) => new()
    {
        Text = text, AutoSize = true, TabIndex = tabIndex,
        Anchor = AnchorStyles.Left, TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(0, 4, 8, 4),
    };

    /// <summary>The row text for one rule: its folder and its action, or a plain
    /// placeholder while the rule has no folder yet.</summary>
    string RuleLabel(Entry entry)
    {
        if (entry.Rule.Folder.Length == 0) return Loc.T("watch.newRule", "New rule");
        var action = _actions.FirstOrDefault(
            a => a.Id.Equals(entry.Rule.ActionId, StringComparison.OrdinalIgnoreCase));
        return action is null ? entry.Rule.Folder : $"{entry.Rule.Folder} — {Loc.ActionTitle(action)}";
    }

    void RefreshList(int keepSelection)
    {
        _list.Items.Clear();
        foreach (var entry in _entries) _list.Items.Add(RuleLabel(entry));
        if (keepSelection >= 0 && keepSelection < _entries.Count) _list.SelectedIndex = keepSelection;
    }

    /// <summary>Moves the editor to another rule: the old rule keeps what the editor
    /// shows, then the new rule fills the editor.</summary>
    void SelectEntry(int index)
    {
        CommitEditor();
        _current = index >= 0 && index < _entries.Count ? _entries[index] : null;
        if (_current is null) return;
        _enabled.Checked = _current.Rule.Enabled;
        _folder.Text = _current.Rule.Folder;
        int at = _actions.FindIndex(a => a.Id.Equals(_current.Rule.ActionId, StringComparison.OrdinalIgnoreCase));
        _action.SelectedIndex = at >= 0 ? at : _actions.Count > 0 ? 0 : -1;
        FillPresets(_current.Rule.Preset);
        _match.Text = _current.Rule.Match;
        _previewList.Items.Clear();
        RefreshStatus();
    }

    /// <summary>Writes the editor controls back into the current rule copy.</summary>
    void CommitEditor()
    {
        if (_current is null) return;
        _current.Rule.Enabled = _enabled.Checked;
        _current.Rule.Folder = _folder.Text.Trim();
        _current.Rule.ActionId = _action.SelectedIndex >= 0 && _action.SelectedIndex < _actions.Count
            ? _actions[_action.SelectedIndex].Id : _current.Rule.ActionId;
        _current.Rule.Preset = _preset.SelectedIndex > 0 ? _preset.SelectedItem as string : null;
        _current.Rule.Match = _match.Text.Trim();
        int at = _entries.IndexOf(_current);
        if (at >= 0 && at < _list.Items.Count) _list.Items[at] = RuleLabel(_current);
    }

    /// <summary>Shows what the rule being edited would do with the files now in its
    /// folder: one row per file, taken or skipped (and why). A taken row shows the
    /// output file name the run will produce — planned with the run's own naming
    /// code and the rule's own parameter values — or the output folder when the
    /// name is only known at run time; a name that had to move past a taken one
    /// says so. The check is the watch's own, so the list cannot promise what a
    /// real run would not do. Long folders stop at a cap, with a count line.</summary>
    void ShowPreview()
    {
        CommitEditor();
        _previewList.Items.Clear();
        if (_current is null) return;
        var rule = _current.Rule;
        var action = _action.SelectedIndex >= 0 && _action.SelectedIndex < _actions.Count
            ? _actions[_action.SelectedIndex] : null;
        var rows = WatchFiles.Preview(rule.Folder, rule.Match, action, _settings,
            WatchFiles.RunValues(_settings, rule));
        const int cap = 50;
        foreach (var row in rows.Take(cap))
            _previewList.Items.Add(row.Accepted
                ? row.OutputName is { } planned
                    ? row.Collision
                        ? Loc.F("watch.previewTakeCollision", "{0} → {1} · the first name is in use", row.Name, planned)
                        : Loc.F("watch.previewTake", "{0} → {1}", row.Name, planned)
                    : Loc.F("watch.previewTake", "{0} → {1}", row.Name, row.OutputDir)
                : Loc.F("watch.previewSkip", "{0} — skipped: {1}", row.Name,
                    row.SkipReason switch
                    {
                        "match" => Loc.T("watch.previewNoMatch", "the match rule does not include it"),
                        "output" => Loc.T("watch.previewOutput", "it is in the output folder"),
                        _ => Loc.T("watch.previewNoAction", "the action cannot use it"),
                    }));
        if (rows.Count > cap)
            _previewList.Items.Add(Loc.F("watch.previewMore", "… and {0} more files", rows.Count - cap));
    }

    void AddRule()
    {
        CommitEditor();
        _entries.Add(new Entry { Rule = new WatchSettings() });
        RefreshList(-1);
        _list.SelectedIndex = _entries.Count - 1;
    }

    void RemoveRule()
    {
        if (_current is null) return;
        int at = _entries.IndexOf(_current);
        _entries.RemoveAt(at);
        _current = null;
        RefreshList(-1);
        if (_entries.Count > 0) _list.SelectedIndex = Math.Min(at, _entries.Count - 1);
        else RefreshStatus();
    }

    void OnWatchStateChanged()
    {
        if (IsDisposed) return;
        BeginInvoke(RefreshStatus);
    }

    void RefreshStatus()
    {
        if (_current is null)
        {
            _status.Text = "";
            return;
        }
        _status.Text = _current.Service is { } svc
            ? Loc.F("watch.statusLine", "Status: {0} · Files run this session: {1}",
                StateText(svc.State), svc.FilesRunThisSession)
            : Loc.F("watch.statusLine", "Status: {0} · Files run this session: {1}",
                _current.Saved ? Loc.T("watch.stateOff", "Off") : Loc.T("watch.stateNew", "Not saved"), 0);
    }

    static string StateText(WatchState state) => state switch
    {
        WatchState.Watching => Loc.T("watch.stateWatching", "On"),
        WatchState.FolderMissing => Loc.T("watch.stateMissing", "Folder missing — the watch is paused"),
        WatchState.Stopped => Loc.T("watch.stateStopped", "Stopped after an error"),
        WatchState.Paused => Loc.T("watch.statePaused", "Paused"),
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
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _folder.Text = dlg.SelectedPath;
            CommitEditor();
        }
    }

    void FillPresets(string? selectName)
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
            if (selectName is not null && string.Equals(p.Name, selectName, StringComparison.Ordinal))
                _preset.SelectedIndex = _preset.Items.Count - 1;
        }
    }

    void Save()
    {
        CommitEditor();
        foreach (var entry in _entries)
        {
            var rule = entry.Rule;
            if (rule.Enabled && (rule.Folder.Length == 0 || rule.ActionId.Length == 0))
            {
                _list.SelectedIndex = _entries.IndexOf(entry);
                _status.Text = Loc.T("watch.needFolderAction", "Choose a folder and an action first.");
                return;
            }
        }
        var rules = _entries.Select(e => Copy(e.Rule)).ToList();
        SettingsStore.Update(s => s.WatchRules = rules);
        _host.ApplyWatchSettings();
        if (Embedded) { Finished?.Invoke(); return; }
        DialogResult = DialogResult.OK;
        Close();
    }
}
