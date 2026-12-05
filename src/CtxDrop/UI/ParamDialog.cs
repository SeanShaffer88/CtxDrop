namespace CtxDrop.UI;

/// <summary>"Customize…" form generated from an action's parameter definitions.</summary>
internal sealed class ParamDialog : Form
{
    readonly DropAction _action;
    readonly Dictionary<string, Control> _inputs = [];
    readonly Label _error = new() { AutoSize = true, Visible = false, UseMnemonic = false };

    public Dictionary<string, string> Values { get; private set; } = [];

    public ParamDialog(DropAction action, IReadOnlyDictionary<string, string> initial, int fileCount)
    {
        _action = action;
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

        foreach (var p in action.Params)
        {
            var value = initial.TryGetValue(p.Key, out var v) ? v : p.Default;
            Control input;
            switch (p.Kind)
            {
                case ParamKind.Bool:
                    input = new CheckBox { Text = Loc.ParamLabel(p), Checked = value == "true", AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(3, 6, 3, 6) };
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
                    input = new TextBox { Text = value, Width = 160, PlaceholderText = Loc.ParamHint(p) ?? "", BackColor = Theme.Surface, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
                    break;
            }
            var label = new Label { Text = Loc.ParamLabel(p), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 12, 3), ForeColor = Theme.Text, UseMnemonic = false };
            table.Controls.Add(label);
            table.Controls.Add(input);
            if (p.Hint != null && p.Kind is ParamKind.Int or ParamKind.Number) new ToolTip().SetToolTip(input, Loc.ParamHint(p));
            _inputs[p.Key] = input;
        }

        _error.ForeColor = Theme.Danger;
        table.Controls.Add(_error);
        table.SetColumnSpan(_error, 2);

        var ok = Theme.MakeButton(Loc.T("button.run", "Run"), Font, (_, _) => Accept());
        var cancel = Theme.MakeButton(Loc.T("button.cancel", "Cancel"), Font, (_, _) => { DialogResult = DialogResult.Cancel; Close(); });
        ok.MinimumSize = cancel.MinimumSize = new Size(84, 0);
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Top, WrapContents = false };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        CancelButton = cancel;

        Controls.Add(buttons);
        Controls.Add(table);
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
                if (v.Length == 0 && !p.Optional) { Fail(Loc.F("param.required", "{0} is required.", Loc.ParamLabel(p))); return; }
                if (v.Length > 0 && !Ffmpeg.TryParseTime(v, out _)) { Fail(Loc.F("param.badTime", "{0}: use seconds (12.5) or m:ss (1:05).", Loc.ParamLabel(p))); return; }
            }
            values[p.Key] = v;
        }
        Values = values;
        DialogResult = DialogResult.OK;
        Close();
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
