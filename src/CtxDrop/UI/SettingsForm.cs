using System.Drawing.Drawing2D;

namespace CtxDrop.UI;

/// <summary>
/// The settings window: everything that is setup, in one place, apart from the
/// work. Three sections — Appearance (the tile theme, the popup theme, the
/// accent, box style, size, opacity, language, and the box's switches),
/// Integrations (shortcuts, the hotkey, FFmpeg, the AI tools, the tray switch),
/// and Logs and files. The sections are compact: a bold title and spacing do
/// the work a group box outline used to do, and the window is only as tall as
/// its content — capped at the screen's working area, where the sections
/// scroll and the Close row stays pinned below them. In Appearance the
/// controls sit on the left and a live preview
/// of the tile — at rest and ready for a drop — sits on the right and follows
/// every control, the size included. Every control applies at once through
/// the drop box's own setters, so what the window shows is what the box does.
/// Hovering a tile theme or a style row previews it on the box; hovering a
/// popup theme row previews it on this window's whole tree; if the window
/// closes without a pick, both surfaces go back to the picked look. The whole
/// tree is painted from the palette by Theme.PaintTree — stock controls do
/// not follow a form's colors on their own (v0.20.0 shipped white lists and
/// unreadable captions here before the painter existed). The window paints
/// before it probes: the FFmpeg lookup walks the disk and the PATH, so it
/// runs after the window is up, and later windows reuse its result (see
/// RefreshFfmpeg).
/// </summary>
internal sealed partial class SettingsForm : Form
{
    readonly DropTargetForm _target;
    readonly WindowsGlassSurface? _glass;
    string? _previewPopupTheme;
    readonly FlowLayoutPanel _glassOptions = new() { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
    readonly TrackBar _glassOpacity = new() { Minimum = 40, Maximum = 95, Value = 80, Width = 180, Height = 30, AutoSize = false, TickStyle = TickStyle.None, SmallChange = 1, LargeChange = 5, AccessibleName = Loc.T("settings.backgroundOpacity", "Background Opacity") };
    readonly Label _glassOpacityValue = new() { AutoSize = true };
    readonly Label _glassStatus = new() { AutoSize = true, MaximumSize = new Size(420, 0), UseMnemonic = false };
    readonly AppHost _host;
    bool _loading = true;

    // The Appearance section's live state: what is picked, and what is only
    // hovered. The preview strip paints the hovered value while there is one.
    string _selTileTheme = "system";
    string _selStyle = DropBoxStyle.Tile;
    string? _hoverTileTheme;
    string? _hoverStyle;
    string _customHex = ""; // the custom accent this window knows; "" = none picked yet

    readonly RadioButton _accentMatch = new() { AutoSize = true };
    readonly RadioButton _accentCustom = new() { AutoSize = true };
    readonly Button _accentSwatch = new() { Size = new Size(44, 24), FlatStyle = FlatStyle.Flat, Tag = "skip" };
    readonly TileSwatch _swatchIdle = new() { Size = new Size(120, 120), Anchor = AnchorStyles.None };
    readonly TileSwatch _swatchReady = new() { Size = new Size(120, 120), Anchor = AnchorStyles.None };
    readonly Font _swatchGlyphFont = new(Theme.IconFont, 34, GraphicsUnit.Pixel);
    readonly Font _swatchLabelFont = new("Segoe UI Semibold", 14, GraphicsUnit.Pixel);
    readonly Font _swatchLockFont = new(Theme.IconFont, 12, GraphicsUnit.Pixel);
    readonly Font _sectionFont;

    readonly NumericUpDown _sizeW = new();
    readonly NumericUpDown _sizeH = new();
    readonly ComboBox _opacity = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
    readonly ComboBox _language = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
    readonly CheckBox _topMost = new() { AutoSize = true };
    readonly CheckBox _snap = new() { AutoSize = true };
    readonly CheckBox _showLabel = new() { AutoSize = true };
    readonly CheckBox _trayEnabled = new() { AutoSize = true };
    readonly ComboBox _hotkey = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
    readonly Label _hotkeyNote = new() { AutoSize = true, UseMnemonic = false };
    readonly Button _ffmpeg = new() { AutoSize = true };

    // The FFmpeg probe result, kept across windows (the window itself is
    // made fresh for every open): where FFmpeg was found, or null for not
    // found, from the last probe this run of the app made.
    static string? _ffmpegKnown;
    static bool _ffprobeMissing;
    static bool _ffmpegProbed;
    readonly Label _aiStatus = new() { AutoSize = true, UseMnemonic = false };
    readonly Button _log = new() { AutoSize = true };
    readonly Label _noLog = new() { AutoSize = true, UseMnemonic = false };

    // The sections stack and the panel that scrolls it. Fields, not
    // constructor locals: the scroll range is restated as the content
    // settles (RefreshScrollRange), long after the constructor returns.
    readonly TableLayoutPanel _sections = new() { AutoSize = true, ColumnCount = 1, RowCount = 4 };
    readonly Panel _scroll = new() { Dock = DockStyle.Fill, AutoScroll = true };

    static readonly int[] Opacities = [100, 85, 70, 50, 35];

    public SettingsForm(DropTargetForm target)
    {
        _target = target;
        _host = target.Host;
        var (settings, _) = SettingsStore.Load();
        _selTileTheme = target.SavedTileThemeId;
        _selStyle = target.SavedStyleId;
        _customHex = settings.Accent;
        _swatchIdle.GlyphFont = _swatchGlyphFont; _swatchIdle.LabelFont = _swatchLabelFont; _swatchIdle.LockFont = _swatchLockFont;
        _swatchReady.GlyphFont = _swatchGlyphFont; _swatchReady.LabelFont = _swatchLabelFont; _swatchReady.LockFont = _swatchLockFont;

        Text = Loc.T("button.settings", "Settings");
        Icon = Theme.AppIcon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        Font = SystemFonts.MessageBoxFont;
        Padding = new Padding(14);
        _sectionFont = new Font(Font, FontStyle.Bold);

        // ── Appearance ──────────────────────────────────────────────────────
        // The pickers are radio groups, like the menus they replace: the &
        // in the names is a working mnemonic, a hover previews, a check picks.
        // Both lists offer the six designs and the system option. Saved color-only themes
        // remain compatible, with their nearest design selected in the picker.
        var tileThemePanel = RadioGrid();
        int at = 0;
        foreach (var (id, english) in Theme.Names)
        {
            var themeId = id;
            var radio = new RadioButton { Text = Loc.T("theme." + id, english), AutoSize = true };
            radio.MouseEnter += (_, _) => { _target.PreviewTileTheme(themeId); _hoverTileTheme = themeId; RefreshPreview(); };
            radio.MouseLeave += (_, _) => { _hoverTileTheme = null; _target.RestoreAppearance(); RefreshPreview(); };
            radio.CheckedChanged += (_, _) =>
            {
                if (!radio.Checked) return;
                _selTileTheme = _loading ? _target.SavedTileThemeId : themeId;
                if (!_loading) _target.SetTileTheme(themeId);
                RefreshPreview();
            };
            if (id == Theme.PickerId(_target.SavedTileThemeId)) radio.Checked = true;
            tileThemePanel.Controls.Add(radio, at % 2, at / 2);
            at++;
        }

        // The popup theme previews on this window itself: the whole tree takes
        // the hovered palette's colors without anything being saved or applied.
        var popupThemePanel = RadioGrid();
        at = 0;
        foreach (var (id, english) in Theme.Names)
        {
            var themeId = id;
            var radio = new RadioButton { Text = Loc.T("theme." + id, english), AutoSize = true };
            radio.MouseEnter += (_, _) => PaintSelf(Theme.For(themeId), themeId);
            radio.MouseLeave += (_, _) => PaintSelf(Theme.For(Theme.Current));
            radio.CheckedChanged += (_, _) =>
            {
                if (!_loading && radio.Checked) { _target.SetTheme(themeId); PaintSelf(Theme.For(themeId)); }
            };
            if (id == Theme.PickerId(Theme.Current)) radio.Checked = true;
            popupThemePanel.Controls.Add(radio, at % 2, at / 2);
            at++;
        }

        var stylePanel = new FlowLayoutPanel { AutoSize = true };
        foreach (var (id, english) in DropBoxStyle.Names)
        {
            var styleId = id;
            var radio = new RadioButton { Text = Loc.T("style." + id, english), AutoSize = true };
            radio.MouseEnter += (_, _) => { _target.PreviewStyle(styleId); _hoverStyle = styleId; RefreshPreview(); };
            radio.MouseLeave += (_, _) => { _hoverStyle = null; _target.RestoreAppearance(); RefreshPreview(); };
            radio.CheckedChanged += (_, _) =>
            {
                if (!radio.Checked) return;
                _selStyle = styleId;
                if (!_loading) _target.ApplyBoxStyle(styleId);
                RefreshPreview();
            };
            if (id == _target.SavedStyleId) radio.Checked = true;
            stylePanel.Controls.Add(radio);
        }

        // The accent: Match Windows leaves each theme its own accent; Custom
        // sets one color for every surface. The swatch shows the custom color
        // (or the accent now in effect, as the picker's starting point).
        _accentMatch.Text = Loc.T("settings.accentMatch", "Match &Windows");
        _accentCustom.Text = Loc.T("settings.accentCustom", "&Custom color");
        _accentSwatch.FlatAppearance.BorderColor = Color.Gray;
        if (_customHex.Length > 0) _accentCustom.Checked = true; else _accentMatch.Checked = true;
        _accentMatch.CheckedChanged += (_, _) => { if (!_loading && _accentMatch.Checked) ApplyAccent(""); };
        _accentCustom.CheckedChanged += (_, _) =>
        {
            if (_loading || !_accentCustom.Checked) return;
            if (_customHex.Length > 0) ApplyAccent(_customHex); else PickAccentColor();
        };
        _accentSwatch.Click += (_, _) => PickAccentColor();
        RefreshSwatch();
        var accentRow = new FlowLayoutPanel { AutoSize = true };
        accentRow.Controls.Add(_accentMatch);
        accentRow.Controls.Add(_accentCustom);
        accentRow.Controls.Add(_accentSwatch);

        // The tile's size, in logical pixels: the same value the drag resize
        // saves, edited here through the box's own setter. The two boxes
        // share one visible label, so each carries its own spoken name —
        // a screen reader told only "Size" twice could not tell them apart.
        foreach (var box in new[] { _sizeW, _sizeH })
        {
            box.Minimum = DropBoxStyle.MinSize;
            box.Maximum = DropBoxStyle.MaxSize;
            box.Width = 64;
            box.ValueChanged += (_, _) => SizeEdited();
        }
        _sizeW.AccessibleName = Loc.T("settings.sizeWidth", "Width");
        _sizeH.AccessibleName = Loc.T("settings.sizeHeight", "Height");
        _sizeW.Value = _target.LogicalSize.Width;
        _sizeH.Value = _target.LogicalSize.Height;
        var timesLabel = new Label
        {
            Text = "×", AutoSize = true, UseMnemonic = false,
            Anchor = AnchorStyles.Left, Padding = new Padding(0, 4, 0, 0),
        };
        var sizeRow = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, RowCount = 1 };
        sizeRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        sizeRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        sizeRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        sizeRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sizeRow.Controls.Add(_sizeW, 0, 0);
        sizeRow.Controls.Add(timesLabel, 1, 0);
        sizeRow.Controls.Add(_sizeH, 2, 0);

        // The preview: the tile at rest and ready for a drop, painted by
        // TileFace from the section's current state (see RefreshPreview). It
        // sits beside the controls and keeps the tile's proportions, so the
        // size control's effect shows here as it happens.
        var preview = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, RowCount = 2, Margin = new Padding(18, 2, 0, 0) };
        preview.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        preview.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        preview.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        preview.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var idleLabel = new Label
        {
            Text = Loc.T("settings.previewIdle", "Idle"), AutoSize = true, UseMnemonic = false,
            Anchor = AnchorStyles.None, TextAlign = ContentAlignment.MiddleCenter,
        };
        var readyLabel = new Label
        {
            Text = Loc.T("settings.previewReady", "Ready"), AutoSize = true, UseMnemonic = false,
            Anchor = AnchorStyles.None, TextAlign = ContentAlignment.MiddleCenter,
        };
        preview.Controls.Add(_swatchIdle, 0, 0);
        preview.Controls.Add(_swatchReady, 1, 0);
        preview.Controls.Add(idleLabel, 0, 1);
        preview.Controls.Add(readyLabel, 1, 1);

        foreach (var pct in Opacities) _opacity.Items.Add($"{pct} %");
        _opacity.AccessibleName = Loc.T("target.opacity", "&Opacity").Replace("&", "");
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
        _topMost.CheckedChanged += (_, _) => { if (!_loading) SetTopMost(_topMost.Checked); };
        _snap.Text = Loc.T("target.snap", "&Snap to screen edges");
        _snap.Checked = _target.SnapOn;
        _snap.CheckedChanged += (_, _) => { if (!_loading) _target.SetSnap(_snap.Checked); };
        _showLabel.Text = Loc.T("target.showLabel", "S&how label");
        _showLabel.Checked = _target.ShowLabelOn;
        _showLabel.CheckedChanged += (_, _) =>
        {
            if (!_loading) _target.SetShowLabel(_showLabel.Checked);
            RefreshPreview();
        };
        var switches = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        switches.Controls.Add(_topMost);
        switches.Controls.Add(_snap);
        switches.Controls.Add(_showLabel);

        _glassOpacity.Value = _target.GlassBackgroundOpacity;
        _glassOpacity.ValueChanged += (_, _) => { if (!_loading) { _target.SetGlassBackgroundOpacity(_glassOpacity.Value); _glass?.Refresh(); } UpdateGlassOptions(); };
        var glassOpacityRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        glassOpacityRow.Controls.Add(new Label { Text = Loc.T("settings.backgroundOpacity", "Background Opacity"), AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
        glassOpacityRow.Controls.Add(_glassOpacity); glassOpacityRow.Controls.Add(_glassOpacityValue);
        _glassOptions.Controls.Add(glassOpacityRow);
        _glassOptions.Controls.Add(new Label { Text = Loc.T("settings.glassHint", "Tint strength over Windows glass; text stays opaque."), AutoSize = true });
        _glassOptions.Controls.Add(_glassStatus);
        var appearanceGrid = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, RowCount = 9 };
        appearanceGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        appearanceGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int r = 0; r < 9; r++) appearanceGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        appearanceGrid.Controls.Add(RowLabel(Loc.T("settings.tileTheme", "&Tile theme"), 0), 0, 0);
        appearanceGrid.Controls.Add(tileThemePanel, 1, 0);
        appearanceGrid.Controls.Add(RowLabel(Loc.T("settings.popupTheme", "&Popup theme"), 1), 0, 1);
        appearanceGrid.Controls.Add(popupThemePanel, 1, 1);
        appearanceGrid.Controls.Add(RowLabel(Loc.T("target.style", "Drop &box style"), 2), 0, 2);
        appearanceGrid.Controls.Add(stylePanel, 1, 2);
        appearanceGrid.Controls.Add(RowLabel(Loc.T("settings.size", "Si&ze"), 3), 0, 3);
        appearanceGrid.Controls.Add(sizeRow, 1, 3);
        appearanceGrid.Controls.Add(accentRow, 0, 4);
        appearanceGrid.SetColumnSpan(accentRow, 2);
        appearanceGrid.Controls.Add(RowLabel(Loc.T("target.tileOpacity", "Tile &Opacity"), 4), 0, 5);
        appearanceGrid.Controls.Add(_opacity, 1, 5);
        appearanceGrid.Controls.Add(RowLabel(Loc.T("target.language", "L&anguage"), 5), 0, 6);
        appearanceGrid.Controls.Add(_language, 1, 6);
        appearanceGrid.Controls.Add(switches, 0, 7);
        appearanceGrid.SetColumnSpan(switches, 2);
        appearanceGrid.Controls.Add(_glassOptions, 0, 8);
        appearanceGrid.SetColumnSpan(_glassOptions, 2);

        var appearanceBody = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, RowCount = 1 };
        appearanceBody.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        appearanceBody.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        appearanceBody.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        appearanceBody.Controls.Add(appearanceGrid, 0, 0);
        appearanceBody.Controls.Add(preview, 1, 0);
        var appearanceBox = Section(Loc.T("settings.appearance", "Appearance"), appearanceBody);

        // ── Integrations ────────────────────────────────────────────────────
        var sendTo = new Button { Text = Loc.T("target.sendTo", "Add to &Send To menu"), AutoSize = true };
        sendTo.Click += (_, _) => MakeShortcut(ShellOps.SendToShortcut, Loc.T("target.whereSendTo", "Send To"));
        var desktop = new Button { Text = Loc.T("target.desktop", "Create &desktop shortcut"), AutoSize = true };
        desktop.Click += (_, _) => MakeShortcut(ShellOps.DesktopShortcut, Loc.T("target.whereDesktop", "the desktop"));
        var shortcutRow = new FlowLayoutPanel { AutoSize = true };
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
        _hotkeyNote.Text = Loc.T("target.hotkeyInUse", "Another app uses that shortcut");
        _hotkeyNote.Visible = _host.HotkeyInUse;

        _ffmpeg.Click += (_, _) => { SetUpFfmpeg(); RefreshFfmpeg(reprobe: true); };
        if (_ffmpegProbed) ShowFfmpegState();
        else
        {
            // The window paints first; the probe runs once it is up, and the
            // button shows a looking-for line until the result lands.
            _ffmpeg.Text = Loc.T("target.ffmpegChecking", "CtxDrop does a search for FFmpeg…");
            Shown += (_, _) => BeginInvoke(() => RefreshFfmpeg());
        }

        var exe = Environment.ProcessPath ?? Path.Combine(AppPaths.ExeDir, "CtxDrop.exe");
        var aiClaude = AiButton(Loc.T("target.aiClaudeCode", "&Copy Claude Code command"), () => CopyNotify(AiSetup.ClaudeCode(exe)));
        var aiJson = AiButton(Loc.T("target.aiJson", "Copy &MCP config (Claude Desktop, Cursor…)"), () => CopyNotify(AiSetup.McpJson(exe)));
        var aiCodex = AiButton(Loc.T("target.aiCodex", "Copy Code&x config"), () => CopyNotify(AiSetup.CodexToml(exe)));
        var aiGuide = AiButton(Loc.T("target.aiGuide", "&Open AI guide"), () => ShellOps.OpenUrl(AiSetup.GuideUrl));
        var aiRow = new FlowLayoutPanel { AutoSize = true };
        aiRow.Controls.Add(aiClaude);
        aiRow.Controls.Add(aiJson);
        aiRow.Controls.Add(aiCodex);
        aiRow.Controls.Add(aiGuide);

        _trayEnabled.Text = Loc.T("target.showTray", "Keep tray icon visible");
        var dropTargetSettings = SettingsStore.Load().Settings.DropTarget;
        _trayEnabled.Checked = dropTargetSettings.TrayIconEnabled || dropTargetSettings.UseSystemTray;
        _trayEnabled.CheckedChanged += (_, _) => { if (!_loading) _host.SetTrayIconEnabled(_trayEnabled.Checked); };
        var tray = new Button { Text = Loc.T("target.useTray", "&Use system tray instead"), AutoSize = true };
        tray.Click += (_, _) => { Close(); _host.UseSystemTray(); };

        var integrations = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, RowCount = 9 };
        integrations.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        integrations.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int r = 0; r < 9; r++) integrations.RowStyles.Add(new RowStyle(SizeType.AutoSize));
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
        integrations.Controls.Add(_trayEnabled, 0, 6);
        integrations.SetColumnSpan(_trayEnabled, 2);
        integrations.Controls.Add(tray, 0, 7);
        integrations.SetColumnSpan(tray, 2);
        var fileClick = MakeFileClickControls();
        integrations.Controls.Add(fileClick, 0, 8);
        integrations.SetColumnSpan(fileClick, 2);
        var integrationsBox = Section(Loc.T("settings.integrations", "Integrations"), integrations);

        // ── Logs and files ──────────────────────────────────────────────────
        // No log yet is a fact to state, not a dead button to offer.
        bool hasLog = File.Exists(AppPaths.LogFile);
        _log.Text = Loc.T("target.log", "Open lo&g file");
        _log.Visible = hasLog;
        _log.Click += (_, _) => ShellOps.OpenInNotepad(AppPaths.LogFile);
        _noLog.Text = Loc.T("settings.noLog", "There is no log file");
        _noLog.Visible = !hasLog;
        _noLog.Padding = new Padding(0, 4, 8, 0);
        var settingsFile = new Button { Text = Loc.T("target.settings", "&Open settings file"), AutoSize = true };
        settingsFile.Click += (_, _) =>
        {
            if (!File.Exists(AppPaths.ConfigFile)) SettingsStore.TrySave(new Settings());
            ShellOps.OpenInNotepad(AppPaths.ConfigFile);
        };
        var logsRow = new FlowLayoutPanel { AutoSize = true };
        logsRow.Controls.Add(_log);
        logsRow.Controls.Add(_noLog);
        logsRow.Controls.Add(settingsFile);
        var logsBox = Section(Loc.T("settings.logs", "Logs and files"), logsRow);

        // ── Updates ─────────────────────────────────────────────────────────
        // The only network request CtxDrop makes on its own account, and only on this click.
        var version = new Label
        {
            Text = Loc.F("update.version", "Version {0}", UpdateCheck.CurrentVersion.ToString(3)),
            AutoSize = true, Padding = new Padding(0, 6, 8, 0),
        };
        var check = new Button { Text = Loc.T("update.check", "Chec&k for updates"), AutoSize = true };
        check.Click += async (_, _) => await CheckForUpdatesAsync(check);
        var updateNote = new Label
        {
            Text = Loc.T("update.note", "CtxDrop checks only when you click this button. It does not download or install a file."),
            AutoSize = true, Padding = new Padding(0, 6, 0, 0),
        };
        var updatesRow = new FlowLayoutPanel { AutoSize = true };
        updatesRow.Controls.Add(version);
        updatesRow.Controls.Add(check);
        updatesRow.SetFlowBreak(check, true); // the note goes on its own line, so it does not make the window wider
        updatesRow.Controls.Add(updateNote);
        var updatesBox = Section(Loc.T("settings.updates", "Updates"), updatesRow);

        // ── Root ────────────────────────────────────────────────────────────
        var close = new Button
        {
            Text = Loc.T("button.close", "&Close"), AutoSize = true,
            DialogResult = DialogResult.Cancel, TabIndex = 90,
        };
        CancelButton = close;
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true, Padding = new Padding(0, 4, 0, 0),
        };
        buttons.Controls.Add(close);

        _sections.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int r = 0; r < 4; r++) _sections.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _sections.Controls.Add(appearanceBox, 0, 0);
        _sections.Controls.Add(integrationsBox, 0, 1);
        _sections.Controls.Add(logsBox, 0, 2);
        _sections.Controls.Add(updatesBox, 0, 3);

        // The sections scroll; the button row does not. On a small or scaled
        // screen — or under a language with long words — the content can be
        // taller than the window, and Close must stay on screen while the
        // sections move under it.
        _scroll.Controls.Add(_sections);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(_scroll, 0, 0);
        root.Controls.Add(buttons, 0, 1);

        Controls.Add(root);
        FitToWorkingArea(_sections, buttons);

        // The scroll range is stated, not inferred (RefreshScrollRange):
        // restated whenever the sections change size, and once the window
        // is up, when the layout has settled at the window's real DPI.
        _sections.SizeChanged += (_, _) => RefreshScrollRange();
        Shown += (_, _) => RefreshScrollRange();

        PaintSelf(Theme.For(Theme.Current));

        // A popup theme that was only hovered leaves with the window: this
        // window wears the picked popup theme again before it closes, and the
        // box restores its own picked look (RestoreAppearance).
        FormClosing += (_, _) => PaintSelf(Theme.For(Theme.Current));
        FormClosed += (_, _) => _target.RestoreAppearance();
        _glass = new WindowsGlassSurface(this, () => _previewPopupTheme ?? Theme.Current,
            () => _target.GlassBackgroundOpacity, () => Theme.RgbOf(Theme.For(_previewPopupTheme ?? Theme.Current).Bg),
            logicalRim: 14, refreshed: () => { Theme.PaintTree(this, Theme.For(_previewPopupTheme ?? Theme.Current)); UpdateGlassOptions(); });
        RefreshPreview();
        _loading = false;
    }

    /// <summary>
    /// Sizes the window to its content, capped at the working area of the
    /// screen the drop box sits on: the window never opens larger than the
    /// screen, and any height the screen cannot give goes to the scroll area
    /// instead of off the edge. The working area is in screen pixels; this
    /// window's sizes are logical pixels, scaled by the box's display when
    /// the window opens, so the area is converted by the box's DPI first.
    /// </summary>
    void FitToWorkingArea(Control content, Control buttons)
    {
        var contentSize = content.GetPreferredSize(Size.Empty);
        var buttonSize = buttons.GetPreferredSize(new Size(contentSize.Width, int.MaxValue));
        double scale = _target.DeviceDpi / 96.0;
        var area = Screen.FromRectangle(_target.Bounds).WorkingArea;
        int width = Math.Min(contentSize.Width + Padding.Horizontal, (int)(area.Width / scale));
        int height = Math.Min(contentSize.Height + buttonSize.Height + Padding.Vertical,
            (int)(area.Height / scale));
        ClientSize = new Size(width, height);
    }

    /// <summary>
    /// States the sections' preferred size as the scroll panel's minimum
    /// scroll size. Left unstated, AutoScroll infers the range from the
    /// child control's current bounds — and the sections are an AutoSize
    /// TableLayoutPanel, whose bounds are whatever the last layout pass
    /// left: the layout proof's small screen got an inferred range no
    /// taller than the panel itself, and the panel reported nothing to
    /// scroll while most of the content sat below the fold. The preferred
    /// size is the content's true size — the same measure FitToWorkingArea
    /// sizes the window by — so the range is right by construction. A
    /// no-op when the range already matches, so the size-changed wiring
    /// cannot feed back into itself.
    /// </summary>
    void RefreshScrollRange()
    {
        var size = _sections.GetPreferredSize(Size.Empty);
        if (_scroll.AutoScrollMinSize != size) _scroll.AutoScrollMinSize = size;
    }

    static TableLayoutPanel RadioGrid()
    {
        var panel = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, RowCount = 4 };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int r = 0; r < 4; r++) panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        return panel;
    }

    /// <summary>Paints this window's whole tree with a palette, without applying
    /// or saving it: the popup theme's hover preview, and its restore.</summary>
    void PaintSelf(Theme.Palette palette, string? previewTheme = null)
    {
        _previewPopupTheme = previewTheme;
        Theme.PaintTree(this, palette);
        _glass?.Refresh(); UpdateGlassOptions();
    }

    void UpdateGlassOptions()
    {
        _glassOptions.Visible = (_previewPopupTheme ?? Theme.Current) == "glass" || (_hoverTileTheme ?? _selTileTheme) == "glass";
        _glassOpacityValue.Text = $"{_glassOpacity.Value}%";
        _glassStatus.Text = (_previewPopupTheme ?? Theme.Current) == "glass" ? _glass?.Description ?? "" : _target.GlassDescription;
        _opacity.Enabled = (_hoverTileTheme ?? _selTileTheme) != "glass";
    }

    /// <summary>The size boxes hand their value to the box's own setter, the
    /// same save the drag resize makes; the preview follows at once.</summary>
    void SizeEdited()
    {
        if (_loading) return;
        _target.SetTileSize((int)_sizeW.Value, (int)_sizeH.Value);
        RefreshPreview();
    }

    /// <summary>
    /// Repaints the preview from the section's current state: the hovered
    /// design or tile theme while there is one, else the picked ones; the tile
    /// palette those resolve to; the accent in effect; and the label setting.
    /// The swatches keep the tile size's proportions, so the size control
    /// shows its effect here too. The window's opacity is not simulated.
    /// </summary>
    void SetTopMost(bool on) => _host.SetAlwaysOnTop(on);

    void RefreshPreview()
    {
        UpdateGlassOptions();
        int w = (int)_sizeW.Value, h = (int)_sizeH.Value;
        double scale = Math.Min(132.0 / w, 132.0 / h);
        var swatchSize = new Size(
            Math.Max(30, (int)Math.Round(w * scale)), Math.Max(30, (int)Math.Round(h * scale)));
        if (_swatchIdle.Size != swatchSize) { _swatchIdle.Size = swatchSize; _swatchReady.Size = swatchSize; }

        var styleId = _hoverStyle ?? _selStyle;
        var palette = Theme.For(_hoverTileTheme ?? _selTileTheme);
        var accent = Theme.AccentFor(palette);
        bool labelOk = DropBoxStyle.ShowsLabel(styleId, _showLabel.Checked)
            && !(styleId == DropBoxStyle.Edge && DropBoxStyle.EdgeIsVertical(_target.EdgeId));
        PaintSwatch(_swatchIdle, styleId, palette, accent, TileState.Idle,
            labelOk ? Loc.T("target.dropHere", "Drop") : null);
        PaintSwatch(_swatchReady, styleId, palette, accent, TileState.Ready,
            labelOk ? Loc.T("target.release", "Release") : null);
    }

    void PaintSwatch(TileSwatch swatch, string styleId, Theme.Palette palette, Color accent, TileState state, string? label)
    {
        swatch.StyleId = styleId;
        swatch.Edge = _target.EdgeId;
        swatch.State = state;
        swatch.LabelText = label;
        swatch.AccentColor = accent;
        swatch.Colors = DropTargetForm.FaceColorsFor(styleId, palette, accent, state, elevated: false);
        swatch.Invalidate();
    }

    /// <summary>Applies an accent pick ("#RRGGBB", or "" for no custom accent) at once, through the box's setter.</summary>
    void ApplyAccent(string hex)
    {
        _target.SetAccent(hex);
        RefreshSwatch();
        RefreshPreview();
    }

    void RefreshSwatch() =>
        _accentSwatch.BackColor = _customHex.Length > 0 ? ColorTranslator.FromHtml(_customHex) : Theme.Accent;

    /// <summary>
    /// Opens the color picker for the custom accent, seeded with the custom
    /// color — or the accent now in effect when there is none yet. A pick
    /// checks Custom and applies at once; a cancel with no custom color to
    /// fall back on returns the row to Match Windows.
    /// </summary>
    void PickAccentColor()
    {
        using var dlg = new ColorDialog
        {
            Color = _customHex.Length > 0 ? ColorTranslator.FromHtml(_customHex) : Theme.Accent,
            FullOpen = true,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK)
        {
            if (_customHex.Length == 0 && _accentCustom.Checked) _accentMatch.Checked = true;
            RefreshSwatch();
            return;
        }
        _customHex = $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}";
        if (_accentCustom.Checked) ApplyAccent(_customHex);
        else _accentCustom.Checked = true; // its handler applies the color just stored
        RefreshSwatch();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _glass?.Dispose();
            _target.RestoreAppearance();
            _swatchGlyphFont.Dispose();
            _swatchLabelFont.Dispose();
            _swatchLockFont.Dispose();
            _sectionFont.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>One square of the preview: a tile face painted by TileFace, like the live tile.</summary>
    sealed class TileSwatch : Control
    {
        public string StyleId = DropBoxStyle.Tile;
        public string Edge = "right";
        public TileFaceColors Colors;
        public Color AccentColor;
        public TileState State;
        public string? LabelText;
        public Font? GlyphFont, LabelFont, LockFont;

        public TileSwatch()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            // A picture of the tile, not a control: screen readers hear "Preview, graphic" and the Tab key skips it.
            TabStop = false;
            AccessibleRole = AccessibleRole.Graphic;
            AccessibleName = Loc.T("a11y.preview", "Preview");
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            TileFace.Paint(e.Graphics, ClientRectangle, StyleId, Edge, Colors, AccentColor, State,
                LabelText, Theme.GlyphDownload, sideBySide: false, locked: false,
                DeviceDpi / 96.0, GlyphFont!, LabelFont!, LockFont!);
        }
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

    /// <summary>
    /// A section: a bold title over its content, slightly indented. Spacing
    /// separates the sections — the group box outline is gone, and with it the
    /// caption the visual styles renderer painted in its own color.
    /// </summary>
    Control Section(string title, Control body)
    {
        var stack = new TableLayoutPanel
        {
            AutoSize = true, ColumnCount = 1, RowCount = 2,
            Margin = new Padding(0, 0, 0, 16),
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var head = new Label
        {
            Text = title, Font = _sectionFont, AutoSize = true,
            UseMnemonic = false, Margin = new Padding(0, 0, 0, 6),
        };
        body.Margin = new Padding(10, 0, 0, 0);
        stack.Controls.Add(head, 0, 0);
        stack.Controls.Add(body, 0, 1);
        return stack;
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
            MessageBox.Show(this, Loc.F("target.shortcutFailed", "CtxDrop cannot create the shortcut: {0}", ex.Message), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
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

    /// <summary>
    /// Asks GitHub for the latest release and says what it found. A newer version is offered with a button
    /// for its download page; nothing is downloaded, and nothing is asked again unless the person clicks again.
    /// </summary>
    async Task CheckForUpdatesAsync(Button button)
    {
        var label = button.Text;
        button.Enabled = false;
        button.Text = Loc.T("update.checking", "Check in progress…");
        UpdateResult result;
        try
        {
            result = await UpdateCheck.CheckAsync(UpdateCheck.CurrentVersion, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            Log.Error("Checking for updates", ex);
            result = new UpdateResult(UpdateStatus.Offline, UpdateCheck.CurrentVersion);
        }
        finally
        {
            if (!button.IsDisposed) { button.Text = label; button.Enabled = true; }
        }
        Log.Info($"Checked for updates: {result.Status} (running {result.Current.ToString(3)}, latest {result.Latest?.ToString(3) ?? "?"})");
        if (IsDisposed) return;

        var have = result.Current.ToString(3);
        var page = new TaskDialogPage { Caption = "CtxDrop", Buttons = { TaskDialogButton.Close } };
        var open = new TaskDialogButton(Loc.T("update.open", "Open the download page"));
        switch (result.Status)
        {
            case UpdateStatus.Available:
                page.Icon = TaskDialogIcon.Information;
                page.Heading = Loc.F("update.available", "CtxDrop {0} is available", result.Latest!.ToString(3));
                page.Text = Loc.F("update.youHave", "Your version is {0}.", have)
                    + (result.Notes is { } notes ? "\n\n" + Loc.T("update.whatsNew", "Changes:") + "\n" + notes : "");
                page.Buttons.Insert(0, open);
                page.DefaultButton = open;
                break;
            case UpdateStatus.UpToDate:
                page.Icon = TaskDialogIcon.ShieldSuccessGreenBar;
                page.Heading = Loc.T("update.upToDate", "You have the latest version of CtxDrop");
                page.Text = Loc.F("update.upToDateText", "Your version is {0}.", have);
                break;
            default:
                page.Icon = TaskDialogIcon.Warning;
                page.Heading = Loc.T("update.failed", "The check for updates did not complete");
                page.Text = result.Status switch
                {
                    UpdateStatus.HttpError => Loc.F("update.httpError", "GitHub sent an error (HTTP {0}). Do the check again later.", result.HttpCode),
                    UpdateStatus.BadResponse => Loc.T("update.badResponse", "CtxDrop cannot read the data from GitHub. Do the check again later."),
                    _ => Loc.T("update.offline", "CtxDrop cannot connect to GitHub. Make sure that the computer has an internet connection. Then do the check again."),
                };
                break;
        }
        if (TaskDialog.ShowDialog(this, page) == open && result.Url is { } url)
        {
            try { ShellOps.OpenUrl(url); }
            catch (System.ComponentModel.Win32Exception ex) { Log.Error("Opening the download page", ex); }
        }
    }

    void SetUpFfmpeg()
    {
        var (settings, _) = SettingsStore.Load();
        if (FfmpegLocator.Find(settings) is not { } ff || FfmpegLocator.FindProbe(settings, ff) is null) FfmpegSetup.Prompt(this, Loc.T("ffmpeg.setUp", "Install FFmpeg"));
        else FfmpegSetup.Locate(this);
    }

    /// <summary>
    /// Fills the FFmpeg button from the probe result, probing first when
    /// there is no kept result — or when a setup or locate run just finished
    /// (reprobe), because it may have changed where FFmpeg lives. The probe
    /// is a settings load plus FfmpegLocator.Find: nine path checks and a
    /// walk of every PATH folder, each a disk hit that can sit behind a slow
    /// drive. It never runs while a window opens — the constructor defers
    /// the first probe until the window is up, and later windows read the
    /// kept result — so the window paints at once either way.
    /// </summary>
    void RefreshFfmpeg(bool reprobe = false)
    {
        if (IsDisposed) return;
        if (reprobe || !_ffmpegProbed)
        {
            var (settings, _) = SettingsStore.Load();
            _ffmpegKnown = FfmpegLocator.Find(settings);
            _ffprobeMissing = _ffmpegKnown is not null && FfmpegLocator.FindProbe(settings, _ffmpegKnown) is null;
            _ffmpegProbed = true;
        }
        ShowFfmpegState();
    }

    void ShowFfmpegState()
    {
        _ffmpeg.Text = _ffmpegKnown is null
            ? Loc.T("target.ffmpegMissing", "&FFmpeg not found — install…")
            : _ffprobeMissing
                ? Loc.T("target.ffprobeMissing", "&FFmpeg found, but ffprobe is missing — repair…")
                : Loc.T("target.ffmpegFound", "&FFmpeg found ✓  (locate another…)");
    }
}
