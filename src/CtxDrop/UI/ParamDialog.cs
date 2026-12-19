namespace CtxDrop.UI;

/// <summary>"Customize…" form generated from an action's parameter definitions.</summary>
internal sealed class ParamDialog : Form
{
    readonly DropAction _action;
    readonly Dictionary<string, Control> _inputs = [];
    readonly ComboBox _presets = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
    readonly TextBox _presetName = new() { Width = 120, PlaceholderText = Loc.T("preset.name", "Preset name"), AccessibleName = Loc.T("preset.name", "Preset name") };
    readonly Label _error = new() { AutoSize = true, Visible = false, UseMnemonic = false };
    readonly Settings _settings;
    readonly Action<Action<Settings>> _remember;

    public Dictionary<string, string> Values { get; private set; } = [];

    public ParamDialog(DropAction action, IReadOnlyDictionary<string, string> initial, int fileCount,
        Settings settings, Action<Action<Settings>> remember)
        : this(action, initial, fileCount, settings, remember, batchReview: false) { }

    public ParamDialog(DropAction action, IReadOnlyDictionary<string, string> initial, int fileCount,
        Settings settings, Action<Action<Settings>> remember, bool batchReview)
    {
        _action = action;
        _settings = settings;
        _remember = remember;
        Text = Loc.ActionTitle(action).TrimEnd('…') + (fileCount > 1 ? " (" + Loc.N("count.files", fileCount, "{0} file", "{0} files") + ")" : "");
        Icon = Theme.AppIcon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Font = SystemFonts.MessageBoxFont;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Padding = new Padding(14);
        TopMost = true;

        var table = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(0, 0, 0, 8) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        int fieldTab = 0; // Tab visits the fields in row order
        foreach (var p in action.Params)
        {
            var value = p.Sensitive ? "" : initial.TryGetValue(p.Key, out var v) ? v : p.Default;
            Control input;
            switch (p.Kind)
            {
                case ParamKind.Bool:
                    input = new CheckBox { Text = Loc.ParamLabel(p), Checked = value == "true", AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(3, 6, 3, 6), TabIndex = fieldTab++ };
                    table.Controls.Add(input);
                    table.SetColumnSpan(input, 2);
                    _inputs[p.Key] = input;
                    continue;
                case ParamKind.Int or ParamKind.Number:
                    var num = new NumericUpDown
                    {
                        Minimum = (decimal)p.Min, Maximum = (decimal)(p.Max > p.Min ? p.Max : 1_000_000),
                        DecimalPlaces = p.Kind == ParamKind.Number ? 2 : 0,
                        Increment = p.Kind == ParamKind.Number ? 0.5m : 1, Width = 120,
                        BackColor = Theme.Surface, ForeColor = Theme.Text,
                    };
                    if (decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                        num.Value = Math.Clamp(d, num.Minimum, num.Maximum);
                    input = num;
                    break;
                case ParamKind.Choice:
                    var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, BackColor = Theme.Surface, ForeColor = Theme.Text };
                    var choices = (p.Choices ?? []).Select(v => new Choice(v, Loc.ChoiceLabel(p, v))).ToArray();
                    combo.Items.AddRange(choices);
                    combo.SelectedItem = choices.FirstOrDefault(ch => ch.Value == value);
                    input = combo;
                    break;
                default:
                    input = new TextBox { Text = value, Width = 160, UseSystemPasswordChar = p.Sensitive, PlaceholderText = Loc.ParamHint(p) ?? "", BackColor = Theme.Surface, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
                    break;
            }
            // The label is a separate control with no mnemonic, so a screen reader would find
            // the input unnamed without this: the input carries its label as its accessible name.
            input.AccessibleName = Loc.ParamLabel(p);
            input.TabIndex = fieldTab++;
            var label = new Label { Text = Loc.ParamLabel(p), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 12, 3), ForeColor = Theme.Text, UseMnemonic = false };
            table.Controls.Add(label);
            if (p.Sensitive && p.Key.EndsWith("_file", StringComparison.Ordinal) && input is TextBox privatePath)
            {
                var browse = Theme.MakeButton(Loc.T("param.privateBrowse", "Browse…"), Font, (_, _) =>
                {
                    using var picker = new OpenFileDialog { Title = Loc.T("param.privateFile", "Choose private password file"), CheckFileExists = true };
                    if (picker.ShowDialog(this) == DialogResult.OK) privatePath.Text = picker.FileName;
                });
                browse.AccessibleName = Loc.T("param.privateFile", "Choose private password file");
                var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
                row.Controls.Add(input); row.Controls.Add(browse); table.Controls.Add(row);
            }
            else table.Controls.Add(input);
            if (p.Hint != null && p.Kind is ParamKind.Int or ParamKind.Number) new ToolTip().SetToolTip(input, Loc.ParamHint(p));
            _inputs[p.Key] = input;
        }

        _error.ForeColor = Theme.Danger;
        if (SensitiveParameters.HasSensitiveParameters(action))
        {
            var privacy = new Label { Text = Loc.T("param.privateNotice", "Private inputs are used for this run only. They are not saved in presets or a resume queue."), AutoSize = true, MaximumSize = new Size(380, 0), UseMnemonic = false };
            table.Controls.Add(privacy); table.SetColumnSpan(privacy, 2);
        }
        table.Controls.Add(_error);
        table.SetColumnSpan(_error, 2);

        var presetButtons = new FlowLayoutPanel
        {
            AutoSize = true, Dock = DockStyle.Top, WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 0, 0, 8),
        };
        if (action.Params.Count > 0)
        {
            RefreshPresets();
            _presets.AccessibleName = Loc.T("preset.name", "Preset name");
            _presets.TabIndex = 0;
            _presetName.TabIndex = 1;
            var apply = Theme.MakeButton(Loc.T("preset.load", "Load"), Font, (_, _) => ApplyPreset());
            var save = Theme.MakeButton(Loc.T("preset.save", "Save"), Font, (_, _) => SavePreset());
            var delete = Theme.MakeButton(Loc.T("preset.delete", "Delete"), Font, (_, _) => DeletePreset());
            apply.TabIndex = 2;
            save.TabIndex = 3;
            delete.TabIndex = 4;
            presetButtons.Controls.AddRange([_presets, _presetName, apply, save, delete]);
        }

        var reset = Theme.MakeButton(Loc.T("param.resetOptions", "Reset options"), Font, (_, _) => ResetOptions());
        reset.Name = "ResetActionOptions";
        reset.AccessibleDescription = Loc.T("param.resetOptionsHint", "Restore default values and forget the last-used options for this action. Saved presets stay.");
        reset.TabIndex = 2;
        var okText = batchReview ? Loc.T("review.batchNext", "Review files") : Loc.T("button.run", "Run");
        var ok = Theme.MakeButton(okText, Font, (_, _) => Accept());
        var cancel = Theme.MakeButton(Loc.T("button.cancel", "Cancel"), Font, (_, _) => { DialogResult = DialogResult.Cancel; Close(); });
        ok.TabIndex = 0; // the panel flows right-to-left, so Run reads first, then Cancel
        cancel.TabIndex = 1;
        ok.MinimumSize = cancel.MinimumSize = new Size(84, 0);
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Top, WrapContents = false };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        if (action.Params.Count > 0) buttons.Controls.Add(reset);
        else reset.Dispose();
        CancelButton = cancel;

        // Tab order follows the reading order: presets, then fields, then Run/Cancel.
        presetButtons.TabIndex = 0;
        table.TabIndex = 1;
        buttons.TabIndex = 2;
        Controls.Add(buttons);
        Controls.Add(table);
        if (action.Params.Count > 0) Controls.Add(presetButtons);
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter && ActiveControl is not Button) { e.SuppressKeyPress = true; Accept(); } };
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.ApplyChrome(Handle, Theme.Dark, rounded: false);
    }

    void Accept()
    {
        var values = ReadValues();
        if (values is null) return;
        Values = values;
        DialogResult = DialogResult.OK;
        Close();
    }

    Dictionary<string, string>? ReadValues()
    {
        var values = new Dictionary<string, string>();
        foreach (var p in _action.Params)
        {
            var c = _inputs[p.Key];
            string v = c switch
            {
                CheckBox cb => cb.Checked ? "true" : "false",
                NumericUpDown n => n.Value.ToString(CultureInfo.InvariantCulture),
                ComboBox cb => (cb.SelectedItem as Choice)?.Value ?? p.Default,
                _ => c.Text.Trim(),
            };
            if (p.Kind == ParamKind.Time)
            {
                if (v.Length == 0 && !p.Optional) { Fail(Loc.F("param.required", "{0} must have a value.", Loc.ParamLabel(p))); return null; }
                if (v.Length > 0 && !Ffmpeg.TryParseTime(v, out _)) { Fail(Loc.F("param.badTime", "{0}: use seconds (12.5) or m:ss (1:05).", Loc.ParamLabel(p))); return null; }
            }
            if (p.Sensitive && !p.Optional && v.Length == 0) { Fail(Loc.F("param.required", "{0} must have a value.", Loc.ParamLabel(p))); return null; }
            values[p.Key] = v;
        }
        _error.Visible = false;
        return values;
    }

    void RefreshPresets(string? select = null)
    {
        _presets.Items.Clear();
        if (_settings.ParameterPresets.TryGetValue(_action.Id, out var presets))
            foreach (var preset in presets) _presets.Items.Add(preset.Name);
        if (select != null) _presets.SelectedItem = select;
        if (_presets.SelectedIndex < 0 && _presets.Items.Count > 0) _presets.SelectedIndex = 0;
    }

    void ApplyPreset()
    {
        if (_presets.SelectedItem is not string name ||
            !_settings.ParameterPresets.TryGetValue(_action.Id, out var presets)) return;
        var values = presets.FirstOrDefault(p => p.Name == name)?.Values;
        if (values is not null) ApplyValues(values);
    }

    void ResetOptions()
    {
        ApplyValues(_action.Params.ToDictionary(p => p.Key, p => p.Default));
        var id = _action.Id;
        _settings.LastParams.Remove(id);
        _remember(s => s.LastParams.Remove(id));
    }

    void ApplyValues(IReadOnlyDictionary<string, string> values)
    {
        foreach (var p in _action.Params)
        {
            if (p.Sensitive) { if (_inputs.TryGetValue(p.Key, out var secret)) secret.Text = ""; continue; }
            if (!values.TryGetValue(p.Key, out var value) || !_inputs.TryGetValue(p.Key, out var control)) continue;
            switch (control)
            {
                case CheckBox cb: cb.Checked = value == "true"; break;
                case NumericUpDown n when decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d):
                    n.Value = Math.Clamp(d, n.Minimum, n.Maximum); break;
                case ComboBox cb: cb.SelectedItem = cb.Items.OfType<Choice>().FirstOrDefault(x => x.Value == value); break;
                case TextBox tb: tb.Text = value; break;
            }
        }
        _error.Visible = false;
    }

    void SavePreset()
    {
        var name = _presetName.Text.Trim();
        if (name.Length is < 1 or > 40) { Fail(Loc.T("preset.nameRequired", "Enter a preset name (1–40 characters).")); return; }
        var values = ReadValues();
        if (values is null) return;
        var presets = _settings.ParameterPresets.TryGetValue(_action.Id, out var existing) ? existing : [];
        var updated = presets.Where(p => !p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (updated.Count >= 20) { Fail(Loc.T("preset.tooMany", "This action already has 20 presets. Delete one first.")); return; }
        updated.Add(new ParameterPreset { Name = name, Values = SensitiveParameters.ForPersistence(_action, values) });
        _settings.ParameterPresets[_action.Id] = updated;
        var id = _action.Id;
        _remember(s => s.ParameterPresets[id] = updated);
        RefreshPresets(name);
    }

    void DeletePreset()
    {
        if (_presets.SelectedItem is not string name ||
            !_settings.ParameterPresets.TryGetValue(_action.Id, out var presets)) return;
        var updated = presets.Where(p => p.Name != name).ToList();
        if (updated.Count == 0) _settings.ParameterPresets.Remove(_action.Id);
        else _settings.ParameterPresets[_action.Id] = updated;
        var id = _action.Id;
        _remember(s => { if (updated.Count == 0) s.ParameterPresets.Remove(id); else s.ParameterPresets[id] = updated; });
        RefreshPresets();
    }

    sealed record Choice(string Value, string Label)
    {
        public override string ToString() => Label;
    }

    void Fail(string message)
    {
        _error.Text = message;
        _error.Visible = true;
    }
}
