namespace CtxDrop.UI;

/// <summary>
/// The chain editor: the saved chains in a narrow list on the left, the picked
/// chain's name and its numbered steps on the right, and an add-step row
/// (action + its parameter preset) under the steps. When no chain is picked —
/// because there are none, or the pick was cleared — the editor area gives
/// way to one clear offer: a Create a chain button in the accent, where the
/// blank panes used to be. The dialog works on copies — nothing is written
/// until the user saves, and a save is refused while a chain has no name, a
/// name another chain already uses, or fewer than two steps. The whole tree
/// is painted from the palette by Theme.PaintTree, and both lists draw their
/// own rows through Theme.OwnerDrawList.
/// </summary>
internal sealed class ChainsForm : Form
{
    readonly Settings _settings;
    readonly List<DropAction> _actions;
    readonly List<ChainDef> _chains;
    bool _loading;

    readonly ListBox _chainList = new() { Dock = DockStyle.Fill };
    readonly TextBox _name = new() { Dock = DockStyle.Fill };
    readonly ListBox _stepList = new() { Dock = DockStyle.Fill };
    readonly ComboBox _action = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    readonly ComboBox _preset = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    readonly Label _status = new() { AutoSize = true, UseMnemonic = false };
    readonly Panel _empty = new() { Dock = DockStyle.Fill, Visible = false };
    readonly TableLayoutPanel _editor;

    /// <summary>True when hosted as a page of the Manage window: a save still
    /// saves (and says so through <see cref="Saved"/>), but the end of a save or
    /// a Cancel asks the host to hide the page (<see cref="Finished"/>) instead
    /// of closing a dialog.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool Embedded { get; set; }

    /// <summary>Raised after a save lands, in dialog and embedded mode alike.</summary>
    internal event Action? Saved;

    /// <summary>Raised when the page is done and wants to give the window back
    /// (embedded mode only; a dialog just closes).</summary>
    internal event Action? Finished;

    public ChainsForm()
    {
        (_settings, _) = SettingsStore.Load();
        _actions = Automation.RunnableActions(_settings).Where(a => a.Chain is null).ToList();
        _chains = _settings.Chains.Select(Copy).ToList();

        Text = Loc.T("chains.title", "Chains");
        Icon = Theme.AppIcon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(700, 560);
        Font = SystemFonts.MessageBoxFont;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Padding = new Padding(14);

        _chainList.TabIndex = 0;
        _chainList.AccessibleName = Loc.T("chains.title", "Chains");
        _chainList.SelectedIndexChanged += (_, _) => LoadChain(_chainList.SelectedIndex);
        var newButton = new Button { Text = Loc.T("chains.new", "&New"), AutoSize = true, TabIndex = 1 };
        newButton.Click += (_, _) => NewChain();
        var deleteButton = new Button { Text = Loc.T("chains.delete", "&Delete"), AutoSize = true, TabIndex = 2 };
        deleteButton.Click += (_, _) => DeleteChain();
        var leftButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
        leftButtons.Controls.Add(newButton);
        leftButtons.Controls.Add(deleteButton);
        var left = new Panel { Dock = DockStyle.Fill };
        left.Controls.Add(_chainList);
        left.Controls.Add(leftButtons);

        _name.TabIndex = 1;
        _name.AccessibleName = Loc.T("chains.nameName", "Name");
        _name.TextChanged += (_, _) => NameEdited();
        _stepList.TabIndex = 3;
        _stepList.AccessibleName = Loc.T("chains.stepsName", "Steps");
        var removeStep = new Button { Text = Loc.T("chains.removeStep", "&Remove step"), AutoSize = true, TabIndex = 4 };
        removeStep.Click += (_, _) => RemoveStep();
        var up = new Button { Text = Loc.T("chains.up", "Move &up"), AutoSize = true, TabIndex = 5 };
        up.Click += (_, _) => MoveStep(-1);
        var down = new Button { Text = Loc.T("chains.down", "Move do&wn"), AutoSize = true, TabIndex = 6 };
        down.Click += (_, _) => MoveStep(1);
        var stepButtons = new FlowLayoutPanel { AutoSize = true, Padding = new Padding(0, 4, 0, 4) };
        stepButtons.Controls.Add(removeStep);
        stepButtons.Controls.Add(up);
        stepButtons.Controls.Add(down);
        _action.TabIndex = 8;
        _action.AccessibleName = Loc.T("chains.actionName", "Action");
        _action.SelectedIndexChanged += (_, _) => FillPresets();
        _preset.TabIndex = 10;
        _preset.AccessibleName = Loc.T("chains.presetName", "Preset");
        var addStep = new Button { Text = Loc.T("chains.add", "&Add step"), AutoSize = true, TabIndex = 11 };
        addStep.Click += (_, _) => AddStep();
        var addRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        addRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        addRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        addRow.Controls.Add(_preset, 0, 0);
        addRow.Controls.Add(addStep, 1, 0);

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 7, TabIndex = 0 };
        right.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.Controls.Add(RowLabel(Loc.T("chains.name", "Na&me:"), 0), 0, 0);
        right.Controls.Add(_name, 1, 0);
        right.Controls.Add(RowLabel(Loc.T("chains.steps", "S&teps:"), 2), 0, 1);
        right.Controls.Add(_stepList, 0, 2);
        right.SetColumnSpan(_stepList, 2);
        right.Controls.Add(stepButtons, 0, 3);
        right.SetColumnSpan(stepButtons, 2);
        right.Controls.Add(RowLabel(Loc.T("chains.action", "Act&ion:"), 7), 0, 4);
        right.Controls.Add(_action, 1, 4);
        right.Controls.Add(RowLabel(Loc.T("chains.preset", "&Preset:"), 9), 0, 5);
        right.Controls.Add(addRow, 1, 5);
        right.Controls.Add(_status, 0, 6);
        right.SetColumnSpan(_status, 2);

        _editor = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, TabIndex = 0 };
        _editor.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));
        _editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _editor.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _editor.Controls.Add(left, 0, 0);
        _editor.Controls.Add(right, 1, 0);

        // The empty state: one centered offer where the blank panes would be.
        // It does what the New button does; the button is the primary action,
        // so it wears the accent.
        var createChain = new Button
        {
            Text = Loc.T("chains.create", "&Create a chain"), AutoSize = true,
            Anchor = AnchorStyles.None, Tag = "primary",
        };
        createChain.Click += (_, _) => NewChain();
        var emptyCenter = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 1 };
        emptyCenter.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        emptyCenter.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        emptyCenter.Controls.Add(createChain, 0, 0);
        _empty.Controls.Add(emptyCenter);

        var save = new Button { Text = Loc.T("chains.save", "&Save"), AutoSize = true, TabIndex = 0, Tag = "primary" };
        save.Click += (_, _) => Save();
        var cancel = new Button
        {
            Text = Loc.T("chains.cancel", "Ca&ncel"), AutoSize = true,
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

        Controls.Add(_editor);
        Controls.Add(_empty);
        Controls.Add(buttons);

        Theme.PaintTree(this);
        Theme.OwnerDrawList(_chainList);
        Theme.OwnerDrawList(_stepList);

        foreach (var a in _actions) _action.Items.Add(Loc.ActionTitle(a));
        if (_actions.Count > 0) _action.SelectedIndex = 0;
        FillPresets();
        RefreshChainList();
        if (_chains.Count > 0) _chainList.SelectedIndex = 0;
        else LoadChain(-1);
    }

    static ChainDef Copy(ChainDef def) => new()
    {
        Name = def.Name,
        Steps = def.Steps.Select(s => new ChainStep { ActionId = s.ActionId, Preset = s.Preset }).ToList(),
    };

    static Label RowLabel(string text, int tabIndex) => new()
    {
        Text = text, AutoSize = true, TabIndex = tabIndex,
        Anchor = AnchorStyles.Left, TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(0, 4, 8, 4),
    };

    ChainDef? Current => _chainList.SelectedIndex >= 0 && _chainList.SelectedIndex < _chains.Count
        ? _chains[_chainList.SelectedIndex] : null;

    string DisplayName(ChainDef def) => def.Name.Trim().Length > 0 ? def.Name : Loc.T("chains.unnamed", "Unnamed");

    void RefreshChainList()
    {
        int selected = _chainList.SelectedIndex;
        _chainList.Items.Clear();
        foreach (var def in _chains) _chainList.Items.Add(DisplayName(def));
        if (selected >= 0 && selected < _chains.Count) _chainList.SelectedIndex = selected;
    }

    void LoadChain(int index)
    {
        _loading = true;
        var def = index >= 0 && index < _chains.Count ? _chains[index] : null;
        _name.Text = def?.Name ?? "";
        _name.Enabled = _stepList.Enabled = def != null;
        RebuildSteps();
        _loading = false;
        RefreshEmptyState();
    }

    /// <summary>Shows the Create a chain offer while no chain is picked, in
    /// place of the editor — never over it. The offer and the editor are both
    /// docked to fill, and shown together the editor paints over the offer:
    /// the shipped window showed the blank panes and no button, standalone
    /// and hosted alike. So only one of them is ever visible; a pick brings
    /// the editor back.</summary>
    void RefreshEmptyState()
    {
        bool empty = Current is null;
        _empty.Visible = empty;
        _editor.Visible = !empty;
    }

    void NameEdited()
    {
        if (_loading || Current is not { } def) return;
        def.Name = _name.Text;
        _chainList.Items[_chainList.SelectedIndex] = DisplayName(def);
    }

    void NewChain()
    {
        _chains.Add(new ChainDef());
        RefreshChainList();
        _chainList.SelectedIndex = _chains.Count - 1;
        _name.Focus();
        _name.SelectAll();
    }

    void DeleteChain()
    {
        if (Current is not { } def) return;
        int at = _chainList.SelectedIndex;
        _chains.Remove(def);
        RefreshChainList();
        if (_chains.Count > 0) _chainList.SelectedIndex = Math.Min(at, _chains.Count - 1);
        else LoadChain(-1);
    }

    string StepText(ChainStep step)
    {
        var action = _actions.FirstOrDefault(a => a.Id.Equals(step.ActionId, StringComparison.OrdinalIgnoreCase));
        var title = action != null ? Loc.ActionTitle(action) : step.ActionId;
        return step.Preset is { } preset ? $"{title} — {preset}" : title;
    }

    void RebuildSteps()
    {
        _stepList.Items.Clear();
        if (Current is not { } def) return;
        // The rows are numbered — the order is the point of a chain. The
        // number is display text only; the steps themselves do not change.
        for (int i = 0; i < def.Steps.Count; i++)
            _stepList.Items.Add($"{i + 1}. {StepText(def.Steps[i])}");
    }

    void FillPresets()
    {
        _preset.Items.Clear();
        _preset.Items.Add(Loc.T("watch.presetLast", "Last used values"));
        _preset.SelectedIndex = 0;
        if (_action.SelectedIndex < 0 || _action.SelectedIndex >= _actions.Count) return;
        var action = _actions[_action.SelectedIndex];
        if (_settings.ParameterPresets.TryGetValue(action.Id, out var presets))
            foreach (var p in presets) _preset.Items.Add(p.Name);
    }

    void AddStep()
    {
        if (Current is not { } def) return;
        if (_action.SelectedIndex < 0 || _action.SelectedIndex >= _actions.Count) return;
        var action = _actions[_action.SelectedIndex];
        var preset = _preset.SelectedIndex > 0 ? _preset.SelectedItem as string : null;
        def.Steps.Add(new ChainStep { ActionId = action.Id, Preset = preset });
        RebuildSteps();
        _stepList.SelectedIndex = def.Steps.Count - 1;
    }

    void RemoveStep()
    {
        if (Current is not { } def || _stepList.SelectedIndex < 0) return;
        int at = _stepList.SelectedIndex;
        def.Steps.RemoveAt(at);
        RebuildSteps();
        if (def.Steps.Count > 0) _stepList.SelectedIndex = Math.Min(at, def.Steps.Count - 1);
    }

    void MoveStep(int delta)
    {
        if (Current is not { } def || _stepList.SelectedIndex < 0) return;
        int at = _stepList.SelectedIndex, to = at + delta;
        if (to < 0 || to >= def.Steps.Count) return;
        (def.Steps[at], def.Steps[to]) = (def.Steps[to], def.Steps[at]);
        RebuildSteps();
        _stepList.SelectedIndex = to;
    }

    void Save()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var def in _chains)
        {
            if (def.Name.Trim().Length == 0 || !ids.Add(ActionChains.IdFor(def.Name)))
            {
                _status.Text = Loc.T("chains.needName", "Give each chain a different name.");
                return;
            }
            if (def.Steps.Count < 2)
            {
                _status.Text = Loc.T("chains.needSteps", "A chain must have a minimum of two steps.");
                return;
            }
        }
        var chains = _chains.Select(Copy).ToList();
        SettingsStore.Update(s => s.Chains = chains);
        // The Send To chain links follow the saved chains; the sync logs its own
        // failures and never blocks the save.
        var (saved, _) = SettingsStore.Load();
        ShellOps.SyncChainShortcuts(saved);
        Saved?.Invoke();
        if (Embedded) { Finished?.Invoke(); return; }
        DialogResult = DialogResult.OK;
        Close();
    }
}
