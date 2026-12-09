using System.Drawing.Drawing2D;
using System.Security.Principal;

namespace CtxDrop.UI;

/// <summary>
/// The compact always-on-top drop target shown when the exe is started without files.
/// Dropping files here feeds the exact same pipeline as dropping them on the exe.
/// Left-drag moves it (unless locked); right-click opens the work menu: lock,
/// choose files, paste, and the doors to the Manage and Settings windows.
/// The box has four visual styles (see DropBoxStyle) and, while unlocked, resizes by its edges.
/// Appearance lives in the Settings window; this form owns the setters it calls.
/// </summary>
internal sealed class DropTargetForm : Form
{
    readonly AppHost _host;
    readonly ContextMenuStrip _menu = new();
    readonly ToolStripMenuItem _lockItem;
    readonly ToolStripMenuItem _chooseItem, _pasteItem, _manageItem, _settingsItem, _exitItem;
    bool _snap = true;
    readonly ToolTip _tip = new() { InitialDelay = 600 };
    readonly bool _elevated = IsElevated();

    bool _locked, _dragOver, _hover;
    bool _pressed, _moving;
    Point _pressScreen, _pressOffset;
    Font? _glyphFont, _labelFont, _smallGlyphFont;
    int _fontDpi, _fontBasis;
    string _style = DropBoxStyle.Classic;
    // The last picked theme and style. A hover preview (in the Settings window)
    // applies a value without picking it; RestoreAppearance goes back to these.
    string _savedTheme = "system";
    string _savedStyle = DropBoxStyle.Classic;
    int _logicalW = DropBoxStyle.DefaultSize, _logicalH = DropBoxStyle.DefaultSize;
    double _baseOpacity = 1.0;
    bool _menuOpen;

    public DropTargetForm(AppHost host)
    {
        _host = host;
        Text = "CtxDrop";
        Icon = Theme.AppIcon;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        AllowDrop = true;
        BackColor = Theme.Bg;
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);

        _lockItem = new ToolStripMenuItem("", null, (_, _) => SetLocked(!_locked));
        _chooseItem = new ToolStripMenuItem("", null, (_, _) => ChooseFiles());
        _pasteItem = new ToolStripMenuItem("", null, (_, _) => PasteFromClipboard()) { ShortcutKeyDisplayString = "Ctrl+V" };
        _manageItem = new ToolStripMenuItem("", null, (_, _) => _host.OpenManage(this, ManagePage.Chains));
        _settingsItem = new ToolStripMenuItem("", null, (_, _) => _host.OpenSettingsWindow(this));
        _exitItem = new ToolStripMenuItem("", null, (_, _) => _host.ExitApp());
        _menu.Items.AddRange([
            _lockItem,
            _chooseItem,
            _pasteItem,
            new ToolStripSeparator(),
            _manageItem,
            _settingsItem,
            new ToolStripSeparator(),
            _exitItem,
        ]);
        _menu.Renderer = new ThemedMenuRenderer();
        _menu.Opening += (_, _) => { _menuOpen = true; UpdateOpacity(); RefreshMenu(); };
        _menu.Closed += (_, _) => { _menuOpen = false; UpdateOpacity(); _hover = ClientRectangle.Contains(PointToClient(Cursor.Position)); Invalidate(); };

        var (settings, _) = SettingsStore.Load();
        _locked = settings.DropTarget.Locked;
        _snap = settings.DropTarget.SnapToEdges;
        TopMost = settings.DropTarget.AlwaysOnTop;
        _style = settings.DropTarget.Style;
        _savedStyle = _style;
        _savedTheme = settings.Theme;
        _logicalW = settings.DropTarget.Width;
        _logicalH = settings.DropTarget.Height;
        _baseOpacity = settings.DropTarget.Opacity / 100.0;
        UpdateOpacity();
        KeyPreview = true;
        RestorePosition(settings.DropTarget);
        UpdateTooltip();
    }

    int S(double v) => (int)Math.Round(v * DeviceDpi / 96.0);

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80; // WS_EX_TOOLWINDOW: no Alt+Tab entry for a floating widget
            if (!Native.IsWindows11) cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.ApplyChrome(Handle, Theme.Dark, rounded: true, border: Theme.Border);
        ApplySize();
        KeepClearOfTaskbar();
    }

    /// <summary>With snapping on, moves a saved spot that sits in the taskbar gap (or past an edge) back to the resting spot.</summary>
    void KeepClearOfTaskbar()
    {
        if (!_snap) return;
        var screen = Screen.FromRectangle(Bounds);
        var to = Placement.Snap(Location, Size, screen.WorkingArea, 0, Placement.GapsFor(screen.Bounds, screen.WorkingArea, S(8), S(48)));
        if (to != Location) { Location = to; SavePosition(); }
    }

    /// <summary>Applies the saved logical size (DPI-scaled, never larger than the working area), then the style shape.</summary>
    void ApplySize()
    {
        var area = Screen.FromPoint(Location).WorkingArea;
        int min = Math.Min(S(DropBoxStyle.MinSize), Math.Min(area.Width, area.Height));
        var size = new Size(
            Math.Clamp(S(_logicalW), min, Math.Max(min, area.Width)),
            Math.Clamp(S(_logicalH), min, Math.Max(min, area.Height)));
        MinimumSize = new Size(min, min);
        if (Size != size) Size = size;
        ApplyShape();
    }

    /// <summary>
    /// Shapes the window to the current style. Classic on Windows 11 keeps the DWM corner
    /// preference, as before; every other case clips by a region built from the style radius.
    /// </summary>
    void ApplyShape()
    {
        if (!IsHandleCreated) return;
        var old = Region;
        if (_style == DropBoxStyle.Classic && Native.IsWindows11)
        {
            Region = null;
        }
        else
        {
            using var path = Theme.Rounded(new Rectangle(Point.Empty, Size), DropBoxStyle.CornerRadius(_style, Height, DeviceDpi / 96.0));
            Region = new Region(path);
        }
        old?.Dispose();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        ApplyShape(); // the region follows the size (Pill's radius is half the height)
    }

    // ── Resize by the edges (unlocked only; the lock also locks the size) ────────

    const int WmNcHitTest = 0x0084;
    const int HtClient = 1, HtLeft = 10, HtRight = 11, HtTop = 12, HtTopLeft = 13, HtTopRight = 14,
        HtBottom = 15, HtBottomLeft = 16, HtBottomRight = 17;

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != WmNcHitTest || _locked || m.Result != (IntPtr)HtClient) return;
        int raw = m.LParam.ToInt32();
        var p = PointToClient(new Point((short)(raw & 0xFFFF), (short)((raw >> 16) & 0xFFFF)));
        int edge = S(7);
        bool left = p.X < edge, right = p.X >= Width - edge, top = p.Y < edge, bottom = p.Y >= Height - edge;
        if (!left && !right && !top && !bottom) return;
        m.Result = (IntPtr)(
            top && left ? HtTopLeft : top && right ? HtTopRight :
            bottom && left ? HtBottomLeft : bottom && right ? HtBottomRight :
            left ? HtLeft : right ? HtRight : top ? HtTop : HtBottom);
    }

    protected override void OnResizeBegin(EventArgs e)
    {
        base.OnResizeBegin(e);
        MaximumSize = Screen.FromRectangle(Bounds).WorkingArea.Size; // no larger than the working area
    }

    protected override void OnResizeEnd(EventArgs e)
    {
        base.OnResizeEnd(e);
        int w = DropBoxStyle.ClampSize((int)Math.Round(Width * 96.0 / DeviceDpi));
        int h = DropBoxStyle.ClampSize((int)Math.Round(Height * 96.0 / DeviceDpi));
        if (w == _logicalW && h == _logicalH) return;
        _logicalW = w;
        _logicalH = h;
        var p = Location; // a left/top-edge resize also moved the box
        SettingsNotice.Remember(this, s => { s.DropTarget.Width = w; s.DropTarget.Height = h; s.DropTarget.X = p.X; s.DropTarget.Y = p.Y; });
    }

    // ── Position & lock (persisted) ──────────────────────────────────────────────

    void RestorePosition(DropTargetSettings saved)
    {
        // Physical pixels: a size estimate is enough to validate; the real size is set once the handle exists.
        var size = new Size(_logicalW, _logicalH);
        var areas = Screen.AllScreens.Select(s => s.WorkingArea).ToList();
        Location = Placement.RestoreSaved(saved.X, saved.Y, size, areas)
            ?? Placement.DefaultTarget(size, Screen.PrimaryScreen?.WorkingArea ?? areas[0], 48);
    }

    void SavePosition()
    {
        var p = Location;
        SettingsNotice.Remember(this, s => { s.DropTarget.X = p.X; s.DropTarget.Y = p.Y; });
    }

    void SetLocked(bool locked)
    {
        _locked = locked;
        SettingsNotice.Remember(this, s => s.DropTarget.Locked = locked);
        UpdateTooltip();
        Invalidate();
    }

    void UpdateTooltip()
    {
        var text = _elevated
            ? Loc.T("target.tipAdmin", "Running as administrator: Windows blocks drops from Explorer.\nRestart CtxDrop normally, or right-click → Choose files…")
            : Loc.T("target.tip", "Drop files or folders here\nRight-click for options") + (_locked ? Loc.T("target.tipLocked", " · position locked") : Loc.T("target.tipMove", " · drag to move"));
        _tip.SetToolTip(this, text);
    }

    void RefreshMenu()
    {
        _lockItem.Checked = _locked;
        _lockItem.Text = _locked ? Loc.T("target.unlock", "&Unlock position") : Loc.T("target.lock", "&Lock position");
        _chooseItem.Text = Loc.T("target.choose", "&Choose files…");
        _pasteItem.Text = Loc.T("target.paste", "&Paste from clipboard");
        _pasteItem.Enabled = ClipboardHasContent();
        _manageItem.Text = Loc.T("button.manage", "&Manage…");
        _settingsItem.Text = Loc.T("target.settingsOpen", "&Settings…");
        _exitItem.Text = Loc.T("target.exit", "&Exit");
    }

    // ── The Settings window's view of this box ─────────────────────────────────

    /// <summary>The host that owns this box; the Settings window reaches it through here.</summary>
    internal AppHost Host => _host;

    /// <summary>The style id the box wears now (a preview may have changed it last).</summary>
    internal string StyleId => _style;

    /// <summary>The picked style id — what a preview falls back to.</summary>
    internal string SavedStyleId => _savedStyle;

    /// <summary>The saved opacity, as a percent (100, 85, 70, 50 or 35).</summary>
    internal int OpacityPct => (int)Math.Round(_baseOpacity * 100);

    /// <summary>Whether the box snaps to screen edges and taskbar gaps.</summary>
    internal bool SnapOn => _snap;

    // ── Mouse: move by left-drag (when unlocked), click to choose files, right-click menu ──

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _pressed = true;
        _moving = false;
        _pressScreen = Cursor.Position;
        _pressOffset = e.Location;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_hover) { _hover = true; Invalidate(); }
        if (!_pressed || _locked) return;
        var now = Cursor.Position;
        if (!_moving && Placement.ExceedsThreshold(_pressScreen, now, SystemInformation.DragSize)) _moving = true;
        if (!_moving) return;
        var to = new Point(now.X - _pressOffset.X, now.Y - _pressOffset.Y);
        if (_snap && !ModifierKeys.HasFlag(Keys.Shift)) // hold Shift to place freely
        {
            var screen = Screen.FromPoint(now);
            to = Placement.Snap(to, Size, screen.WorkingArea, S(16), Placement.GapsFor(screen.Bounds, screen.WorkingArea, S(8), S(48)));
        }
        Location = to;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right)
        {
            _menu.Show(this, e.Location);
            return;
        }
        if (e.Button != MouseButtons.Left || !_pressed) return;
        _pressed = false;
        Capture = false;
        if (_moving)
        {
            _moving = false;
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = Placement.Clamp(Location, Size, area, 0);
            SavePosition();
        }
        else if (!Placement.ExceedsThreshold(_pressScreen, Cursor.Position, SystemInformation.DragSize))
        {
            ChooseFiles();
        }
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && _moving) { _moving = false; _pressed = false; SavePosition(); }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyData == (Keys.Control | Keys.V)) { e.Handled = true; PasteFromClipboard(); }
        // Keyboard path to the right-click menu: Enter, the Menu key, or Shift+F10.
        // (Esc needs no code here: the open menu closes itself on Esc, as before.)
        else if (e.KeyCode is Keys.Enter or Keys.Apps || e.KeyData == (Keys.Shift | Keys.F10))
        {
            e.Handled = true;
            _menu.Show(this, new Point(0, Height));
        }
    }

    // ── File drops (OLE drag-and-drop; moving the window never triggers these) ──

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        bool files = e.Data?.GetDataPresent(DataFormats.FileDrop) == true;
        e.Effect = files ? DragDropEffects.Copy : DragDropEffects.None;
        SetDragOver(files);
    }

    protected override void OnDragLeave(EventArgs e)
    {
        base.OnDragLeave(e);
        SetDragOver(false);
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        SetDragOver(false);
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
            BeginInvoke(() => _host.OpenMenu(paths, Bounds)); // return to Explorer first so it isn't left waiting
    }

    void SetDragOver(bool value)
    {
        if (_dragOver == value) return;
        _dragOver = value;
        UpdateOpacity(); // Ghost turns solid while files hover over it
        Invalidate();
    }

    // ── Actions from the context menu ────────────────────────────────────────────

    void ChooseFiles() => _host.ChooseFiles(this, Bounds); // the one picker flow, shared with the tray

    internal void SetLanguage(string code)
    {
        SettingsNotice.Remember(this, s => s.Language = code);
        Loc.Apply(code);
        UpdateTooltip();
        Invalidate();
    }

    internal void SetTheme(string id)
    {
        SettingsNotice.Remember(this, s => s.Theme = id);
        _savedTheme = id;
        PaintTheme(id);
    }

    /// <summary>Shows a theme on the box without picking it, while its row is hovered.</summary>
    internal void PreviewTheme(string id) => PaintTheme(id);

    void PaintTheme(string id)
    {
        Theme.Apply(id);
        BackColor = Theme.Bg;
        if (IsHandleCreated) Native.ApplyChrome(Handle, Theme.Dark, rounded: true, border: Theme.Border);
        Invalidate();
    }

    /// <summary>
    /// Ends a hover preview: the box goes back to the picked theme and style. A pick
    /// lands before the Settings window closes, so this keeps a pick and undoes a
    /// preview that was only hovered.
    /// </summary>
    internal void RestoreAppearance()
    {
        if (Theme.Current != _savedTheme) PaintTheme(_savedTheme);
        if (_style != _savedStyle) { _style = _savedStyle; PaintStyle(); }
    }

    internal void ApplyBoxStyle(string id)
    {
        _style = DropBoxStyle.Normalize(id);
        SettingsNotice.Remember(this, s => s.DropTarget.Style = _style);
        _savedStyle = _style;
        PaintStyle();
    }

    /// <summary>Shows a box style without picking it, while its row is hovered.</summary>
    internal void PreviewStyle(string id)
    {
        _style = DropBoxStyle.Normalize(id);
        PaintStyle();
    }

    void PaintStyle()
    {
        ApplyShape();
        UpdateOpacity();
        Invalidate();
    }

    /// <summary>
    /// The opacity the window actually shows: the user's setting, rested at the style's
    /// idle factor (Ghost) unless files hover, the menu is open, or the box has focus.
    /// </summary>
    void UpdateOpacity()
    {
        double target = _baseOpacity;
        if (!_dragOver && !_menuOpen && !Focused) target *= DropBoxStyle.IdleOpacityFactor(_style);
        if (Math.Abs(Opacity - target) > 0.001) Opacity = target;
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        UpdateOpacity();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        UpdateOpacity();
    }

    internal void SetTopMost(bool on)
    {
        TopMost = on;
        SettingsNotice.Remember(this, s => s.DropTarget.AlwaysOnTop = on);
    }

    internal void SetSnap(bool on)
    {
        _snap = on;
        SettingsNotice.Remember(this, s => s.DropTarget.SnapToEdges = on);
    }

    internal void SetOpacity(int pct)
    {
        _baseOpacity = pct / 100.0;
        SettingsNotice.Remember(this, s => s.DropTarget.Opacity = pct);
        UpdateOpacity();
    }

    static bool ClipboardHasContent()
    {
        try { return Clipboard.ContainsFileDropList() || Clipboard.ContainsImage() || Clipboard.ContainsText(); }
        catch (System.Runtime.InteropServices.ExternalException) { return false; }
    }

    /// <summary>
    /// Opens the action menu for what's on the clipboard: copied files as they are; a copied image or
    /// text is saved first (as "Clipboard …" .png/.txt in Downloads) so results land somewhere findable.
    /// </summary>
    void PasteFromClipboard()
    {
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList().Cast<string>().Where(p => File.Exists(p) || Directory.Exists(p)).ToArray();
                if (files.Length > 0) _host.OpenMenu(files, Bounds);
                return;
            }
            string? saved = null;
            if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } img)
            {
                using (img) { saved = ClipboardFile(".png"); img.Save(saved, System.Drawing.Imaging.ImageFormat.Png); }
            }
            else if (Clipboard.ContainsText() && Clipboard.GetText() is { Length: > 0 } text)
            {
                saved = ClipboardFile(".txt");
                File.WriteAllText(saved, text, new System.Text.UTF8Encoding(false));
            }
            if (saved != null) _host.OpenMenu([saved], Bounds);
            else _tip.Show(Loc.T("target.pasteEmpty", "Nothing on the clipboard to use"), this, 0, -S(28), 1800);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or IOException or UnauthorizedAccessException)
        {
            Log.Error("Paste from clipboard", ex);
            _tip.Show(Loc.F("target.pasteFailed", "Couldn't paste: {0}", ex.Message), this, 0, -S(28), 2500);
        }
    }

    static string ClipboardFile(string ext)
    {
        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        var dir = Directory.Exists(downloads) ? downloads : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var stem = "Clipboard " + DateTime.Now.ToString("yyyy-MM-dd HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        var path = Path.Combine(dir, stem + ext);
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(dir, $"{stem} ({i}){ext}");
        return path;
    }

    static bool IsElevated()
    {
        try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
        catch (System.Security.SecurityException) { return false; }
    }

    // ── Painting ─────────────────────────────────────────────────────────────────

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplySize();
        Invalidate();
    }

    void EnsureFonts()
    {
        // Font sizes scale with the smaller side, so a resized box keeps its proportions;
        // at the classic 92-unit size they come out as the long-standing 28/12/11 px.
        int basis = Math.Min(Width, Height);
        if (_fontDpi == DeviceDpi && _fontBasis == basis && _glyphFont != null) return;
        _fontDpi = DeviceDpi;
        _fontBasis = basis;
        _glyphFont?.Dispose(); _labelFont?.Dispose(); _smallGlyphFont?.Dispose();
        _glyphFont = new Font(Theme.IconFont, Math.Max(8, (int)Math.Round(basis * 0.30)), GraphicsUnit.Pixel);
        _smallGlyphFont = new Font(Theme.IconFont, Math.Max(6, (int)Math.Round(basis * 0.12)), GraphicsUnit.Pixel);
        _labelFont = new Font("Segoe UI Semibold", Math.Max(7, (int)Math.Round(basis * 0.13)), GraphicsUnit.Pixel);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        EnsureFonts();
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = ClientRectangle;

        var fill = _dragOver ? Theme.Blend(Theme.Bg, Theme.Accent, 0.35)
            : _hover ? Theme.Blend(Theme.Bg, Theme.Accent, 0.10)
            : Theme.Bg;
        g.Clear(fill);

        // Inner dashed drop zone; turns solid accent while files are over it.
        // Ghost draws no border at all. Layout below uses fractions of the box, so any
        // size keeps the classic proportions (at 92 units they match the old fixed offsets).
        if (!DropBoxStyle.Borderless(_style))
        {
            float radius = _style == DropBoxStyle.Classic
                ? S(10)
                : Math.Max(0f, DropBoxStyle.CornerRadius(_style, bounds.Height, DeviceDpi / 96.0) - S(7));
            var zone = Rectangle.Inflate(bounds, -S(7), -S(7));
            using var path = Theme.Rounded(zone, radius);
            using var pen = new Pen(_dragOver ? Theme.Accent : Theme.Blend(Theme.Border, Theme.Accent, _hover ? 0.5 : 0.2), _dragOver ? S(3) : S(1.5));
            if (!_dragOver) pen.DashPattern = [3f, 2.5f];
            g.DrawPath(pen, path);
        }

        int minSide = Math.Min(bounds.Width, bounds.Height);
        var glyphColor = _dragOver || _hover ? Theme.Accent : Theme.Text;
        var glyphRect = new Rectangle(0, (int)Math.Round(bounds.Height * 0.15), bounds.Width, (int)Math.Round(bounds.Height * 0.43));
        TextRenderer.DrawText(g, _elevated ? Theme.GlyphWarning : Theme.GlyphDownload, _glyphFont, glyphRect,
            _elevated ? Theme.Warning : glyphColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

        var label = _dragOver ? Loc.T("target.release", "Release") : Loc.T("target.dropHere", "Drop here");
        var labelRect = new Rectangle(0, (int)Math.Round(bounds.Height * 0.61), bounds.Width, (int)Math.Round(bounds.Height * 0.22));
        TextRenderer.DrawText(g, label, _labelFont, labelRect, _dragOver ? Theme.Text : Theme.SubText,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

        if (_locked && !_dragOver)
        {
            int lockSize = (int)Math.Round(minSide * 0.15);
            var lockRect = new Rectangle(bounds.Right - (int)Math.Round(minSide * 0.26), (int)Math.Round(minSide * 0.11), lockSize, lockSize);
            TextRenderer.DrawText(g, Theme.GlyphLock, _smallGlyphFont, lockRect, Theme.SubText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _menu.Dispose();
            _tip.Dispose();
            _glyphFont?.Dispose(); _labelFont?.Dispose(); _smallGlyphFont?.Dispose();
        }
        base.Dispose(disposing);
    }
}
