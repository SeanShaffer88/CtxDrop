namespace CtxDrop.UI;

/// <summary>
/// The settings window: everything that is setup, in one place, apart from the
/// work. Three sections — Appearance (theme, box style, opacity, language, and
/// the box's switches), Integrations (shortcuts, the hotkey, FFmpeg, the AI
/// tools, the tray switch), and Logs and files. Every control applies at once
/// through the drop box's own setters, so what the window shows is what the box
/// does. Hovering a theme or a style row previews it on the box; if the window
/// closes without a pick, the box goes back to the picked look.
/// </summary>
internal sealed class SettingsForm : Form
{
    readonly DropTargetForm _target;
    readonly AppHost _host;
    bool _loading = true;

    readonly ComboBox _opacity = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    readonly ComboBox _language = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    readonly CheckBox _topMost = new() { AutoSize = true };
    readonly CheckBox _snap = new() { AutoSize = true };
    readonly CheckBox _showLabel = new() { AutoSize = true };
    readonly ComboBox _hotkey = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    readonly Label _hotkeyNote = new() { AutoSize = true, UseMnemonic = false };
    readonly Button _ffmpeg = new() { AutoSize = true };
    readonly Label _aiStatus = new() { AutoSize = true, UseMnemonic = false };
    readonly Button _log = new() { AutoSize = true };

    static readonly int[] Opacities = [100, 85, 70, 50, 35];

    public SettingsForm(DropTargetForm target)
    {
        _target = target;
        _host = target.Host;
        var (settings, _) = SettingsStore.Load();

        Text = Loc.T("button.settings", "Settings");
        Icon = Theme.AppIcon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(520, 748);
        Font = SystemFonts.MessageBoxFont;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Padding = new Padding(14);

        // ── Appearance ──────────────────────────────────────────────────────
        // The pickers are radio groups, like the menus they replace: the &
        // in the names is a working mnemonic, a hover previews, a check picks.
        var themePanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4 };
        themePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        themePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        for (int r = 0; r < 4; r++) themePanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        int at = 0;
        foreach (var (id, english) in Theme.Names)
        {
            var themeId = id;
            var radio = new RadioButton { Text = Loc.T("theme." + id, english), AutoSize = true };
            radio.MouseEnter += (_, _) => _target.PreviewTheme(themeId);
            radio.CheckedChanged += (_, _) => { if (!_loading && radio.Checked) _target.SetTheme(themeId); };
            if (id == Theme.Current) radio.Checked = true;
            themePanel.Controls.Add(radio, at % 2, at / 2);
            at++;
        }

        var stylePanel = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        foreach (var (id, english) in DropBoxStyle.Names)
        {
            var styleId = id;
            var radio = new RadioButton { Text = Loc.T("style." + id, english), AutoSize = true };
            radio.MouseEnter += (_, _) => _target.PreviewStyle(styleId);
            radio.CheckedChanged += (_, _) => { if (!_loading && radio.Checked) _target.ApplyBoxStyle(styleId); };
            if (id == _target.SavedStyleId) radio.Checked = true;
            stylePanel.Controls.Add(radio);
        }

        foreach (var pct in Opacities) _opacity.Items.Add($"{pct} %");
        _opacity.AccessibleName = PlainLabel("target.opacity", "&Opacity");
        _opacity.SelectedIndex = Math.Max(0, Array.IndexOf(Opacities, _target.OpacityPct));
        _opacity.SelectedIndexChanged += (_, _) =>
        {
            if (!_loading && _opacity.SelectedIndex >= 0) _target.SetOpacity(Opacities[_opacity.SelectedIndex]);
        };

        _language.Items.Add(PlainItem(Loc.T("target.languageAuto", "Same as Windows")));
        foreach (var lang in Loc.Languages) _language.Items.Add(lang.NativeName);
        _language.AccessibleName = PlainLabel("target.language", "L&anguage");
        int langAt = Loc.Languages.ToList().FindIndex(l => l.Code == settings.Language);
        _language.SelectedIndex = langAt >= 0 ? langAt + 1 : 0;
        _language.SelectedIndexChanged += (_, _) =>
        {
            if (_loading || _language.SelectedIndex < 0) return;
            _target.SetLanguage(_language.SelectedIndex == 0 ? "auto" : Loc.Languages[_language.SelectedIndex - 1].Code);
        };

        _topMost.Text = Loc.T("target.onTop", "Alwa&ys on top");
        _topMost.Checked = _target.TopMost;
        _topMost.CheckedChanged += (_, _) => { if (!_loading) _target.SetTopMost(_topMost.Checked); };
        _snap.Text = Loc.T("target.snap", "&Snap to screen edges");
        _snap.Checked = _target.SnapOn;
        _snap.CheckedChanged += (_, _) => { if (!_loading) _target.SetSnap(_snap.Checked); };
        _showLabel.Text = Loc.T("target.showLabel", "Show the Drop &here label");
        _showLabel.Checked = _target.ShowLabelOn;
        _showLabel.CheckedChanged += (_, _) => { if (!_loading) _target.SetShowLabel(_showLabel.Checked); };

        var appearance = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 7 };
        appearance.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        appearance.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int r = 0; r < 7; r++) appearance.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        appearance.Controls.Add(RowLabel(Loc.T("target.theme", "&Theme"), 0), 0, 0);
        appearance.Controls.Add(themePanel, 1, 0);
        appearance.Controls.Add(RowLabel(Loc.T("target.style", "Drop &box style"), 2), 0, 1);
        appearance.Controls.Add(stylePanel, 1, 1);
        appearance.Controls.Add(RowLabel(Loc.T("target.opacity", "&Opacity"), 4), 0, 2);
        appearance.Controls.Add(_opacity, 1, 2);
        appearance.Controls.Add(RowLabel(Loc.T("target.language", "L&anguage"), 5), 0, 3);
        appearance.Controls.Add(_language, 1, 3);
        appearance.Controls.Add(_topMost, 0, 4);
        appearance.SetColumnSpan(_topMost, 2);
        appearance.Controls.Add(_snap, 0, 5);
        appearance.SetColumnSpan(_snap, 2);
        appearance.Controls.Add(_showLabel, 0, 6);
        appearance.SetColumnSpan(_showLabel, 2);
        var appearanceBox = Section(Loc.T("settings.appearance", "Appearance"), appearance);

        // ── Integrations ────────────────────────────────────────────────────
        var sendTo = new Button { Text = Loc.T("target.sendTo", "Add to &Send To menu"), AutoSize = true };
        sendTo.Click += (_, _) => MakeShortcut(ShellOps.SendToShortcut, Loc.T("target.whereSendTo", "Send To"));
        var desktop = new Button { Text = Loc.T("target.desktop", "Create &desktop shortcut"), AutoSize = true };
        desktop.Click += (_, _) => MakeShortcut(ShellOps.DesktopShortcut, Loc.T("target.whereDesktop", "the desktop"));
        var shortcutRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        shortcutRow.Controls.Add(sendTo);
        shortcutRow.Controls.Add(desktop);

        foreach (var choice in HotkeyChord.Choices) _hotkey.Items.Add(choice.Label);
        _hotkey.Items.Add(PlainItem(Loc.T("target.hotkeyOff", "O&ff")));
        _hotkey.AccessibleName = PlainLabel("target.hotkey", "&Hotkey");
        int chordAt = HotkeyChord.Choices.ToList().FindIndex(c => c.Id == _host.HotkeyChordId);
        _hotkey.SelectedIndex = chordAt >= 0 ? chordAt : HotkeyChord.Choices.Count;
        _hotkey.SelectedIndexChanged += (_, _) =>
        {
            if (_loading || _hotkey.SelectedIndex < 0) return;
            _host.SetHotkey(_hotkey.SelectedIndex < HotkeyChord.Choices.Count
                ? HotkeyChord.Choices[_hotkey.SelectedIndex].Id : HotkeyChord.Off);
            _hotkeyNote.Visible = _host.HotkeyInUse;
        };
        _hotkeyNote.Text = Loc.T("target.hotkeyInUse", "That shortcut is used by another app");
        _hotkeyNote.Visible = _host.HotkeyInUse;

        _ffmpeg.Click += (_, _) => { SetUpFfmpeg(); RefreshFfmpeg(); };
        RefreshFfmpeg();

        var exe = Environment.ProcessPath ?? Path.Combine(AppPaths.ExeDir, "CtxDrop.exe");
        var aiClaude = AiButton(Loc.T("target.aiClaudeCode", "&Copy Claude Code command"), () => CopyNotify(AiSetup.ClaudeCode(exe)));
        var aiJson = AiButton(Loc.T("target.aiJson", "Copy &MCP config (Claude Desktop, Cursor…)"), () => CopyNotify(AiSetup.McpJson(exe)));
        var aiCodex = AiButton(Loc.T("target.aiCodex", "Copy Code&x config"), () => CopyNotify(AiSetup.CodexToml(exe)));
        var aiGuide = AiButton(Loc.T("target.aiGuide", "&Open AI guide"), () => ShellOps.OpenUrl(AiSetup.GuideUrl));
        var aiRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        aiRow.Controls.Add(aiClaude);
        aiRow.Controls.Add(aiJson);
        aiRow.Controls.Add(aiCodex);
        aiRow.Controls.Add(aiGuide);

        var tray = new Button { Text = Loc.T("target.useTray", "&Use system tray instead"), AutoSize = true };
        tray.Click += (_, _) => { Close(); _host.UseSystemTray(); };

        var integrations = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 7 };
        integrations.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        integrations.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int r = 0; r < 7; r++) integrations.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        integrations.Controls.Add(shortcutRow, 0, 0);
        integrations.SetColumnSpan(shortcutRow, 2);
        integrations.Controls.Add(RowLabel(Loc.T("target.hotkey", "&Hotkey"), 20), 0, 1);
        integrations.Controls.Add(_hotkey, 1, 1);
        integrations.Controls.Add(_hotkeyNote, 0, 2);
        integrations.SetColumnSpan(_hotkeyNote, 2);
        integrations.Controls.Add(RowLabel("FFmpeg", 22), 0, 3);
        integrations.Controls.Add(_ffmpeg, 1, 3);
        integrations.Controls.Add(RowLabel(Loc.T("target.ai", "A&I tools"), 23), 0, 4);
        integrations.Controls.Add(aiRow, 1, 4);
        integrations.Controls.Add(_aiStatus, 0, 5);
        integrations.SetColumnSpan(_aiStatus, 2);
        integrations.Controls.Add(tray, 0, 6);
        integrations.SetColumnSpan(tray, 2);
        var integrationsBox = Section(Loc.T("settings.integrations", "Integrations"), integrations);

        // ── Logs and files ──────────────────────────────────────────────────
        _log.Text = Loc.T("target.log", "Open lo&g file");
        _log.Enabled = File.Exists(AppPaths.LogFile);
        _log.Click += (_, _) => ShellOps.OpenInNotepad(AppPaths.LogFile);
        var settingsFile = new Button { Text = Loc.T("target.settings", "&Open settings file"), AutoSize = true };
        settingsFile.Click += (_, _) =>
        {
            if (!File.Exists(AppPaths.ConfigFile)) SettingsStore.TrySave(new Settings());
            ShellOps.OpenInNotepad(AppPaths.ConfigFile);
        };
        var logsRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        logsRow.Controls.Add(_log);
        logsRow.Controls.Add(settingsFile);
        var logs = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 1 };
        logs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        logs.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        logs.Controls.Add(logsRow, 0, 0);
        var logsBox = Section(Loc.T("settings.logs", "Logs and files"), logs);

        // ── Root ────────────────────────────────────────────────────────────
        var close = new Button
        {
            Text = Loc.T("button.close", "&Close"), AutoSize = true,
            DialogResult = DialogResult.Cancel, TabIndex = 90,
        };
        CancelButton = close;
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true, Padding = new Padding(0, 8, 0, 0),
        };
        buttons.Controls.Add(close);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(appearanceBox, 0, 0);
        root.Controls.Add(integrationsBox, 0, 1);
        root.Controls.Add(logsBox, 0, 2);

        Controls.Add(root);
        Controls.Add(buttons);

        FormClosed += (_, _) => _target.RestoreAppearance();
        _loading = false;
    }

    static string PlainLabel(string key, string english) => Loc.T(key, english).Replace("&", "").TrimEnd(':');

    /// <summary>
    /// A menu text on its way into a combo box item: combo items draw their text
    /// as-is, so the & marker comes out, and so does the " (&X)" tail the
    /// CJK menu texts carry for their mnemonic.
    /// </summary>
    static string PlainItem(string text)
    {
        text = text.Replace("&", "");
        if (text.Length > 4 && text[^1] == ')' && text[^3] == '(' && text[^4] == ' ')
            text = text[..^4];
        return text.TrimEnd();
    }

    static Label RowLabel(string text, int tabIndex) => new()
    {
        Text = text, AutoSize = true, TabIndex = tabIndex,
        Anchor = AnchorStyles.Left, TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(0, 4, 8, 4),
    };

    static GroupBox Section(string title, Control content)
    {
        var box = new GroupBox
        {
            Text = title, Dock = DockStyle.Fill, AutoSize = true,
            Padding = new Padding(10, 6, 10, 10),
        };
        box.Controls.Add(content);
        return box;
    }

    Button AiButton(string text, Action onClick)
    {
        var button = new Button { Text = text, AutoSize = true };
        button.Click += (_, _) => onClick();
        return button;
    }

    void MakeShortcut(string path, string where)
    {
        try
        {
            ShellOps.CreateShortcut(path);
            MessageBox.Show(this, Loc.F("target.shortcutAdded", "Added to {0}: {1}", where, Path.GetFileName(path)), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            Log.Error("Creating shortcut", ex);
            MessageBox.Show(this, Loc.F("target.shortcutFailed", "Couldn't create the shortcut: {0}", ex.Message), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    void CopyNotify(string text)
    {
        try
        {
            ShellOps.CopyText(text);
            _aiStatus.Text = Loc.T("target.copied", "Copied to the clipboard");
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            Log.Error("Copy", ex);
        }
    }

    void SetUpFfmpeg()
    {
        var (settings, _) = SettingsStore.Load();
        if (FfmpegLocator.Find(settings) is null) FfmpegSetup.Prompt(this, Loc.T("ffmpeg.setUp", "Set up FFmpeg"));
        else FfmpegSetup.Locate(this);
    }

    void RefreshFfmpeg()
    {
        var (settings, _) = SettingsStore.Load();
        var ff = FfmpegLocator.Find(settings);
        _ffmpeg.Text = ff is null
            ? Loc.T("target.ffmpegMissing", "&FFmpeg not found — set up…")
            : Loc.T("target.ffmpegFound", "&FFmpeg found ✓  (locate another…)");
    }
}
