using System.Drawing.Drawing2D;
using System.Security.Principal;

namespace CtxDrop.UI;

/// <summary>
/// The compact always-on-top drop target shown when the exe is started without files.
/// Dropping files here feeds the exact same pipeline as dropping them on the exe.
/// Left-drag moves it (unless locked); right-click opens the work menu: lock,
/// choose files, paste, and the doors to the Manage and Settings windows.
/// The box has three designs (see DropBoxStyle): a floating Tile, an Edge Tab docked
/// to a screen edge, and a Minimal square that opens up while files drag over it.
/// The Tile design, while unlocked, resizes by its edges.
/// Appearance lives in the Settings window; this form owns the setters it calls.
/// </summary>
internal sealed partial class DropTargetForm : Form
{
    readonly AppHost _host;
    readonly ContextMenuStrip _menu = new();
    readonly ToolStripMenuItem _topMostItem, _lockItem;
    readonly ToolStripMenuItem _chooseItem, _pasteItem, _manageItem, _settingsItem, _keyboardHelpItem, _exitItem;
    bool _snap = true;
    readonly ToolTip _tip = new() { InitialDelay = 600 };
    readonly bool _elevated = IsElevated();

    bool _locked, _dragOver, _hover;
    bool _pressed, _moving;
    int _wheelRemainder;
    bool _displayReflowQueued;
    Point _pressScreen, _pressOffset;
    Font? _glyphFont, _labelFont, _smallGlyphFont;
    int _fontDpi, _fontBasis;
    string _style = DropBoxStyle.Tile;
    // The last picked theme and style. A hover preview (in the Settings window)
    // applies a value without picking it; RestoreAppearance goes back to these.
    string _savedTheme = "system";
    string _savedStyle = DropBoxStyle.Tile;
    // The tile's own theme, apart from the popup theme in _savedTheme: the face
    // paints from this palette, never from the applied (popup) one.
    string _tileTheme = "system";
    string _savedTileTheme = "system";
    // The Edge Tab's dock: the edge it hugs, and its saved spot along that edge
    // (physical pixels from the area's top or left; null = centered).
    string _edge = "right";
    int? _edgeOffset;
    bool _showLabel;
    int _logicalW = DropBoxStyle.DefaultSize, _logicalH = DropBoxStyle.DefaultSize;
    double _baseOpacity = 1.0;
    readonly WindowsGlassSurface _glass;
    int _glassBackgroundOpacity = 80;
    internal int GlassBackgroundOpacity => _glassBackgroundOpacity;
    internal string GlassDescription => _glass.Description;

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

        _topMostItem = new ToolStripMenuItem("");
        _topMostItem.Click += (_, _) => _host.SetAlwaysOnTop(!_topMostItem.Checked);
        _lockItem = new ToolStripMenuItem("", null, (_, _) => SetLocked(!_locked));
        _chooseItem = new ToolStripMenuItem("", null, (_, _) => ChooseFiles());
        _pasteItem = new ToolStripMenuItem("", null, (_, _) => PasteFromClipboard()) { ShortcutKeyDisplayString = "Ctrl+V" };
        _manageItem = new ToolStripMenuItem("", null, (_, _) => _host.OpenManage(this, ManagePage.Chains));
        _settingsItem = new ToolStripMenuItem("", null, (_, _) => _host.OpenSettingsWindow(this));
        _keyboardHelpItem = new ToolStripMenuItem("", null, (_, _) => TaskDialog.ShowDialog(this, KeyboardHelp.Create())) { ShortcutKeyDisplayString = "F1" };
        _exitItem = new ToolStripMenuItem("", null, (_, _) => _host.ExitApp());
        _menu.Items.AddRange([
            _topMostItem,
            _lockItem,
            _chooseItem,
            _pasteItem,
            new ToolStripSeparator(),
            _manageItem,
            _settingsItem,
            _keyboardHelpItem,
            new ToolStripSeparator(),
            _exitItem,
        ]);
        _menu.Renderer = new ThemedMenuRenderer();
        _menu.Opening += (_, _) => { UpdateOpacity(); RefreshMenu(); };
        _menu.Closed += (_, _) => { UpdateOpacity(); _hover = ClientRectangle.Contains(PointToClient(Cursor.Position)); Invalidate(); };

        var (settings, _) = SettingsStore.Load();
        _locked = settings.DropTarget.Locked;
        _snap = settings.DropTarget.SnapToEdges;
        TopMost = settings.DropTarget.AlwaysOnTop;
        _style = settings.DropTarget.Style;
        _savedStyle = _style;
        _savedTheme = settings.Theme;
        _tileTheme = settings.TileTheme;
        _savedTileTheme = _tileTheme;
        _edge = settings.DropTarget.Edge;
        _edgeOffset = settings.DropTarget.EdgeOffset;
        _showLabel = settings.DropTarget.ShowLabel;
        _logicalW = settings.DropTarget.Width;
        _logicalH = settings.DropTarget.Height;
        _baseOpacity = settings.DropTarget.Opacity / 100.0;
        _glassBackgroundOpacity = settings.GlassBackgroundOpacity;
        UpdateOpacity();
        KeyPreview = true;
        RestorePosition(settings.DropTarget);
        UpdateTooltip();
        _glass = new WindowsGlassSurface(this, () => _tileTheme, () => _glassBackgroundOpacity,
            () => Theme.RgbOf(Theme.For(_tileTheme).Bg), logicalRim: 5,
            refreshed: () => { UpdateOpacity(); Invalidate(); });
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
        if (!_snap || _style == DropBoxStyle.Edge) return; // an Edge Tab is docked by design; snapping would fight the dock
        var screen = Screen.FromRectangle(Bounds);
        var to = Placement.Snap(Location, Size, screen.WorkingArea, 0, Placement.GapsFor(screen.Bounds, screen.WorkingArea, S(8), S(48)));
        if (to != Location) { Location = to; SavePosition(); }
    }

    /// <summary>
    /// Applies the design's size (DPI-scaled, never larger than the working area), then
    /// the design's shape. An Edge Tab docks to its edge instead of taking the saved
    /// floating size; a Minimal tile rests at its small size and only wears the saved
    /// size while files drag over it (see ApplyMinimalDragSize).
    /// </summary>
    void ApplySize()
    {
        if (_style == DropBoxStyle.Edge) { DockToEdge(); return; }
        var area = Screen.FromPoint(Location).WorkingArea;
        // Minimal's resting edge is below the box's minimum size, so the floor follows the design.
        int floor = Math.Min(S(_style == DropBoxStyle.Minimal ? DropBoxStyle.MinimalSize : DropBoxStyle.MinSize),
            Math.Min(area.Width, area.Height));
        MinimumSize = new Size(floor, floor);
        Size size;
        if (_style == DropBoxStyle.Minimal && !_dragOver)
        {
            int rest = Math.Min(S(DropBoxStyle.MinimalSize), Math.Min(area.Width, area.Height));
            size = new Size(rest, rest);
        }
        else
        {
            int min = Math.Min(S(DropBoxStyle.MinSize), Math.Min(area.Width, area.Height));
            size = new Size(
                Math.Clamp(S(_logicalW), min, Math.Max(min, area.Width)),
                Math.Clamp(S(_logicalH), min, Math.Max(min, area.Height)));
        }
        if (Size != size) Size = size;
        ApplyShape();
    }

    /// <summary>
    /// Docks an Edge Tab to its saved edge of the given working area (or of the screen
    /// it sits on): the saved size along the edge becomes its length, the cross size
    /// becomes its thickness, held to the design's tab range.
    /// </summary>
    void DockToEdge(Rectangle? area = null)
    {
        if (!IsHandleCreated) return;
        MinimumSize = Size.Empty; // the tab's thickness is below the floating box's minimum edge
        var work = area ?? Screen.FromRectangle(Bounds).WorkingArea;
        bool vertical = DropBoxStyle.EdgeIsVertical(_edge);
        int length = S(vertical ? _logicalH : _logicalW);
        int thickness = S(DropBoxStyle.EdgeThickness(vertical ? _logicalW : _logicalH));
        Bounds = DropBoxStyle.EdgeBounds(work, _edge, length, thickness, _edgeOffset ?? -1);
        ApplyShape();
    }

    /// <summary>
    /// Minimal opens to the saved size while files drag over it and folds back to its
    /// small square after, around the same center point.
    /// </summary>
    void ApplyMinimalDragSize()
    {
        if (!IsHandleCreated) return;
        var area = Screen.FromRectangle(Bounds).WorkingArea;
        Size size;
        if (_dragOver)
        {
            int min = Math.Min(S(DropBoxStyle.MinSize), Math.Min(area.Width, area.Height));
            size = new Size(
                Math.Clamp(S(_logicalW), min, Math.Max(min, area.Width)),
                Math.Clamp(S(_logicalH), min, Math.Max(min, area.Height)));
        }
        else
        {
            int rest = Math.Min(S(DropBoxStyle.MinimalSize), Math.Min(area.Width, area.Height));
            size = new Size(rest, rest);
        }
        var center = new Point(Bounds.Left + Bounds.Width / 2, Bounds.Top + Bounds.Height / 2);
        var loc = new Point(center.X - size.Width / 2, center.Y - size.Height / 2);
        Bounds = new Rectangle(Placement.Clamp(loc, size, area, 0), size);
        ApplyShape();
    }

    /// <summary>
    /// Shapes the window to the current design. Tile on Windows 11 keeps the DWM corner
    /// preference, as before; an Edge Tab rounds only its two free corners; every other
    /// case clips by a region built from the design's radius.
    /// </summary>
    void ApplyShape()
    {
        if (!IsHandleCreated) return;
        var old = Region;
        if (_style == DropBoxStyle.Tile && Native.IsWindows11)
        {
            Region = null;
        }
        else if (_style == DropBoxStyle.Edge)
        {
            var (tl, tr, br, bl) = DropBoxStyle.EdgeFreeCorners(_edge);
            using var path = TileFace.CornerPath(new Rectangle(Point.Empty, Size),
                DropBoxStyle.CornerRadius(_style, Height, DeviceDpi / 96.0), tl, tr, br, bl);
            Region = new Region(path);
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
        ApplyShape(); // the region follows the size
    }

    // ── Resize by the edges (Tile only, unlocked only; the lock also locks the size) ──
    // An Edge Tab's thickness is fixed by the design, and a Minimal tile's saved size
    // belongs to its opened state, so neither takes the resize hit test.

    const int WmNcHitTest = 0x0084;
    const int HtClient = 1, HtLeft = 10, HtRight = 11, HtTop = 12, HtTopLeft = 13, HtTopRight = 14,
        HtBottom = 15, HtBottomLeft = 16, HtBottomRight = 17;

    protected override void WndProc(ref Message m)
    {
        const int wmMouseWheel = 0x020A, mkControl = 0x0008;
        if (m.Msg == wmMouseWheel && (m.WParam.ToInt64() & mkControl) == 0) _wheelRemainder = 0;
        if (m.Msg == wmMouseWheel && (m.WParam.ToInt64() & mkControl) != 0)
        {
            long coordinates = m.LParam.ToInt64();
            var point = new Point(unchecked((short)coordinates), unchecked((short)(coordinates >> 16)));
            if (Bounds.Contains(point))
            {
                ResizeByWheel(unchecked((short)(m.WParam.ToInt64() >> 16)));
                m.Result = IntPtr.Zero;
                return;
            }
        }
        base.WndProc(ref m);
        if (m.Msg == 0x007E && IsHandleCreated && !IsDisposed && !_displayReflowQueued) // WM_DISPLAYCHANGE, this window only
        {
            _displayReflowQueued = true;
            BeginInvoke(() =>
            {
                _displayReflowQueued = false;
                if (!IsDisposed && IsHandleCreated) ReflowTargetToCurrentScreen();
            });
        }
        if (m.Msg != WmNcHitTest || _locked || _style != DropBoxStyle.Tile || m.Result != (IntPtr)HtClient) return;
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
        if (_style != DropBoxStyle.Tile) return; // only the Tile design resizes (see WndProc)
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

    internal void ResetPosition(Screen screen)
    {
        _ = Handle;
        if (_style == DropBoxStyle.Edge)
        {
            _edgeOffset = null;
            DockToEdge(screen.WorkingArea);
            SaveEdge();
        }
        else
        {
            Location = Placement.DefaultTarget(Size, screen.WorkingArea, S(16));
            SavePosition();
        }
    }

    void SavePosition()
    {
        var p = Location;
        SettingsNotice.Remember(this, s => { s.DropTarget.X = p.X; s.DropTarget.Y = p.Y; });
    }

    /// <summary>
    /// Saves an Edge Tab's dock: its edge, its spot along the edge, and its location
    /// as the anchor that picks the screen it comes back on.
    /// </summary>
    void SaveEdge()
    {
        var p = Location;
        var edge = _edge;
        var offset = _edgeOffset;
        SettingsNotice.Remember(this, s =>
        {
            s.DropTarget.Edge = edge;
            s.DropTarget.EdgeOffset = offset;
            s.DropTarget.X = p.X;
            s.DropTarget.Y = p.Y;
        });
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
            ? Loc.T("target.tipAdmin", "CtxDrop runs as administrator, so Windows stops drops from Explorer.\nStart CtxDrop again without administrator rights, or right-click → Choose files…")
            : Loc.T("target.tip", "Drop files, folders, or text here\nRight-click for options") + (_locked ? Loc.T("target.tipLocked", " · position locked") : Loc.T("target.tipMove", " · drag to move"));
        if (!_locked && _style == DropBoxStyle.Tile) text += Loc.T("target.tipResize", " · Ctrl + mouse wheel resizes");
        _tip.SetToolTip(this, text);
        AccessibleDescription = text.Replace("\n", " ");
    }

    void RefreshMenu()
    {
        _topMostItem.Text = Loc.T("target.onTop", "Always on top");
        _topMostItem.Checked = TopMost;
        _lockItem.Checked = _locked;
        _lockItem.Text = _locked ? Loc.T("target.unlock", "&Unlock position") : Loc.T("target.lock", "&Lock position");
        _chooseItem.Text = Loc.T("target.choose", "&Choose files…");
        _pasteItem.Text = Loc.T("target.paste", "&Paste from clipboard");
        _manageItem.Text = Loc.T("button.manage", "&Manage…");
        _settingsItem.Text = Loc.T("target.settingsOpen", "&Settings…");
        _keyboardHelpItem.Text = Loc.T("keyboard.help", "Keyboard shortcuts");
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

    /// <summary>The tile theme id the face wears now (a preview may have changed it last).</summary>
    internal string TileThemeId => _tileTheme;

    /// <summary>The picked tile theme id — what a preview falls back to.</summary>
    internal string SavedTileThemeId => _savedTileTheme;

    /// <summary>The edge an Edge Tab docks to (the Settings window's preview reads it).</summary>
    internal string EdgeId => _edge;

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
        if (_style == DropBoxStyle.Edge)
        {
            // An Edge Tab slides along the edge of the screen the pointer is on; it
            // never floats free. The drop decides whether it re-docks to another edge.
            var area = Screen.FromPoint(now).WorkingArea;
            bool vertical = DropBoxStyle.EdgeIsVertical(_edge);
            int along = vertical ? now.Y - Bounds.Height / 2 - area.Top : now.X - Bounds.Width / 2 - area.Left;
            Bounds = DropBoxStyle.EdgeBounds(area, _edge,
                vertical ? Bounds.Height : Bounds.Width, vertical ? Bounds.Width : Bounds.Height, along);
            return;
        }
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
            if (_style == DropBoxStyle.Edge)
            {
                // The drop re-docks the tab to the pointer's nearest edge of the
                // screen it was dropped on, centered on the pointer along that edge.
                var area = Screen.FromPoint(Cursor.Position).WorkingArea;
                _edge = DropBoxStyle.NearestEdge(Cursor.Position, area);
                bool vertical = DropBoxStyle.EdgeIsVertical(_edge);
                int length = S(vertical ? _logicalH : _logicalW);
                int thickness = S(DropBoxStyle.EdgeThickness(vertical ? _logicalW : _logicalH));
                int along = vertical ? Cursor.Position.Y - length / 2 - area.Top
                    : Cursor.Position.X - length / 2 - area.Left;
                Bounds = DropBoxStyle.EdgeBounds(area, _edge, length, thickness, along);
                _edgeOffset = DropBoxStyle.EdgeOffsetFor(_edge, Location, area);
                SaveEdge();
            }
            else
            {
                var area = Screen.FromPoint(Cursor.Position).WorkingArea;
                Location = Placement.Clamp(Location, Size, area, 0);
                SavePosition();
            }
        }
        else if (!Placement.ExceedsThreshold(_pressScreen, Cursor.Position, SystemInformation.DragSize))
        {
            ChooseFiles();
        }
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (Capture || !_moving) return;
        _moving = false;
        _pressed = false;
        if (_style == DropBoxStyle.Edge)
        {
            // The drag ended without a drop (capture lost): the tab keeps its edge;
            // only its spot along the edge is new.
            var area = Screen.FromRectangle(Bounds).WorkingArea;
            _edgeOffset = DropBoxStyle.EdgeOffsetFor(_edge, Location, area);
            SaveEdge();
        }
        else SavePosition();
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
        if (e.KeyData == Keys.F1) { e.Handled = true; TaskDialog.ShowDialog(this, KeyboardHelp.Create()); }
        else if (e.KeyData == (Keys.Control | Keys.V)) { e.Handled = true; PasteFromClipboard(); }
        // Keyboard path to the right-click menu: Enter, the Menu key, or Shift+F10.
        // (Esc needs no code here: the open menu closes itself on Esc, as before.)
        else if (e.KeyCode is Keys.Enter or Keys.Apps || e.KeyData == (Keys.Shift | Keys.F10))
        {
            e.Handled = true;
            _menu.Show(this, new Point(0, Height));
        }
    }

    // ── Drops (OLE drag-and-drop; moving the window never triggers these) ──────────

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        bool accepts = false;
        try { accepts = e.Data?.GetDataPresent(DataFormats.FileDrop) == true || TextTransfer.HasText(e.Data); }
        catch (System.Runtime.InteropServices.ExternalException) { } // The source may have exited.
        accepts &= (e.AllowedEffect & DragDropEffects.Copy) != 0;
        e.Effect = accepts ? DragDropEffects.Copy : DragDropEffects.None;
        SetDragOver(accepts);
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
        if (e.Data is not { } data || (e.AllowedEffect & DragDropEffects.Copy) == 0) return;
        try
        {
            if (data.GetDataPresent(DataFormats.FileDrop))
            {
                if (data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
                    BeginInvoke(() => _host.OpenMenu(paths, Bounds)); // Return to the source first.
                return; // A real file drop always wins over the source's text representation.
            }
            var state = TextTransfer.Read(data, out var text);
            var point = new Point(e.X, e.Y);
            if (state != TextTransfer.State.Unsupported)
                BeginInvoke(() => PresentTextTransfer(state, text, point));
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException or NotSupportedException)
        {
            BeginInvoke(() => TextNotice(Loc.T("target.textReadFailed", "Cannot read this item. Try again.")));
        }
    }

    void SetDragOver(bool value)
    {
        if (_dragOver == value) return;
        _dragOver = value;
        if (_style == DropBoxStyle.Minimal) ApplyMinimalDragSize(); // Minimal opens up while files drag over it
        UpdateOpacity();
        Invalidate();
    }

    // ── Actions from the context menu ────────────────────────────────────────────

    void ChooseFiles() => _host.ChooseFiles(this, Bounds); // the one picker flow, shared with the tray

    // The import already saved one reviewed profile transaction. Apply the new appearance
    // to this process without re-saving or applying unrelated drop-box settings.
    internal void ApplyImportedAppearance(AppearancePreferences preferences)
    {
        Loc.Apply(preferences.Language);
        Theme.SetAccentOverride(preferences.Accent);
        _savedTheme = preferences.Theme;
        _savedTileTheme = _tileTheme = preferences.TileTheme;
        _glassBackgroundOpacity = preferences.GlassOpacity;
        PaintTheme(_savedTheme);
        UpdateTooltip();
        UpdateOpacity();
        _glass.Refresh();
        Invalidate();
    }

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

    internal void SetTileTheme(string id)
    {
        _tileTheme = NormalizeTileThemeId(id);
        SettingsNotice.Remember(this, s => s.TileTheme = _tileTheme);
        _savedTileTheme = _tileTheme;
        UpdateOpacity(); _glass.Refresh();
        Invalidate();
    }

    /// <summary>Shows a tile theme on the face without picking it, while its row is hovered.</summary>
    internal void PreviewTileTheme(string id)
    {
        _tileTheme = NormalizeTileThemeId(id);
        UpdateOpacity(); _glass.Refresh();
        Invalidate();
    }

    /// <summary>The tile theme ids: graphite, plus the app themes. Anything else follows Windows.</summary>
    static string NormalizeTileThemeId(string? id) =>
        Settings.NormalizeTileTheme(id);

    /// <summary>
    /// Sets the custom accent ("" = none, each theme keeps its own). The override
    /// lives on Theme, so the windows and menus take it too; the face repaints.
    /// </summary>
    internal void SetAccent(string hex)
    {
        SettingsNotice.Remember(this, s => s.Accent = hex);
        Theme.SetAccentOverride(hex);
        Invalidate();
    }

    internal void SetGlassBackgroundOpacity(int value)
    {
        _glassBackgroundOpacity = GlassAppearancePolicy.BackgroundOpacity(value);
        SettingsNotice.Remember(this, s => s.GlassBackgroundOpacity = _glassBackgroundOpacity);
        _glass.Refresh();
    }

    void PaintTheme(string id)
    {
        Theme.Apply(id);
        BackColor = Theme.Bg;
        if (IsHandleCreated) Native.ApplyChrome(Handle, Theme.Dark, rounded: true, border: Theme.Border);
        Invalidate();
    }

    /// <summary>
    /// Ends a hover preview: the box goes back to the picked theme, tile theme, and
    /// style. A pick lands before the Settings window closes, so this keeps a pick
    /// and undoes a preview that was only hovered. A previewed Edge Tab also moved
    /// the box, so a floating design goes back to its saved spot as well.
    /// </summary>
    internal void RestoreAppearance()
    {
        if (IsDisposed || Disposing) return;
        if (Theme.Current != _savedTheme) PaintTheme(_savedTheme);
        if (_tileTheme != _savedTileTheme) { _tileTheme = _savedTileTheme; UpdateOpacity(); _glass.Refresh(); Invalidate(); }
        if (_style != _savedStyle)
        {
            _style = _savedStyle;
            PaintStyle();
            if (_savedStyle != DropBoxStyle.Edge)
            {
                var (settings, _) = SettingsStore.Load();
                RestorePosition(settings.DropTarget);
                ApplySize();
            }
        }
    }

    internal void ApplyBoxStyle(string id)
    {
        _style = DropBoxStyle.Normalize(id);
        SettingsNotice.Remember(this, s => s.DropTarget.Style = _style);
        _savedStyle = _style;
        PaintStyle();
        if (_style == DropBoxStyle.Edge) SaveEdge(); // the dock becomes the tab's saved home
    }

    /// <summary>Shows a box style without picking it, while its row is hovered.</summary>
    internal void PreviewStyle(string id)
    {
        _style = DropBoxStyle.Normalize(id);
        PaintStyle();
    }

    void PaintStyle()
    {
        ApplySize(); // a design change can re-dock (Edge), shrink (Minimal), or restore the saved size (Tile)
        UpdateOpacity();
        Invalidate();
    }

    /// <summary>Whether the box paints its label (the Settings window's switch).</summary>
    internal bool ShowLabelOn => _showLabel;

    internal void SetShowLabel(bool on)
    {
        _showLabel = on;
        SettingsNotice.Remember(this, s => s.DropTarget.ShowLabel = on);
        Invalidate();
    }

    /// <summary>
    /// The opacity the window actually shows: the user's setting. No design rests at
    /// a faded factor any more (the old Ghost fade did not carry over to Minimal).
    /// </summary>
    void UpdateOpacity()
    {
        double target = GlassAppearancePolicy.WindowOpacity(_tileTheme, (int)Math.Round(_baseOpacity * 100));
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

    /// <summary>The box's saved size in logical (96-DPI) pixels, as the drag resize keeps it.</summary>
    internal Size LogicalSize => new(_logicalW, _logicalH);

    /// <summary>
    /// Sets the box's size from the Settings window: the same clamp, save, and
    /// re-layout the end of a drag resize performs (see OnResizeEnd), so the
    /// number in the window and the box on screen cannot drift apart.
    /// </summary>
    internal void SetTileSize(int w, int h)
        => ApplyTileSize(w, h, centered: false);

    void ApplyTileSize(int w, int h, bool centered)
    {
        w = DropBoxStyle.ClampSize(w);
        h = DropBoxStyle.ClampSize(h);
        if (w == _logicalW && h == _logicalH) return;
        _logicalW = w;
        _logicalH = h;
        var old = Bounds;
        var area = Screen.FromRectangle(old).WorkingArea;
        ApplySize();
        var origin = centered ? new Point(old.Left + (old.Width - Width) / 2, old.Top + (old.Height - Height) / 2) : old.Location;
        Location = Placement.Clamp(origin, Size, area, 0);
        var p = Location;
        SettingsNotice.Remember(this, s => { s.DropTarget.Width = w; s.DropTarget.Height = h; s.DropTarget.X = p.X; s.DropTarget.Y = p.Y; });
    }

    void ResizeByWheel(int delta)
    {
        var result = FloatingTargetResize.Apply(_logicalW, _logicalH, delta, _wheelRemainder,
            !_locked && _style == DropBoxStyle.Tile, DropBoxStyle.MinSize, DropBoxStyle.MaxSize);
        _wheelRemainder = result.Remainder;
        if (result.Changed) ApplyTileSize(result.Width, result.Height, centered: true);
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
        ReflowTargetToCurrentScreen();
        Invalidate();
    }

    void ReflowTargetToCurrentScreen()
    {
        var area = Screen.FromRectangle(Bounds).WorkingArea;
        if (_style == DropBoxStyle.Edge) { DockToEdge(area); SaveEdge(); return; }
        ApplySize();
        var location = Placement.Clamp(Location, Size, area, 0);
        if (location != Location) { Location = location; SavePosition(); }
    }

    void EnsureFonts()
    {
        // Font sizes scale with the smaller side, so a resized box keeps its proportions;
        // at the classic 92-unit size they come out as the long-standing 28/14/11 px.
        int basis = Math.Min(Width, Height);
        if (_fontDpi == DeviceDpi && _fontBasis == basis && _glyphFont != null) return;
        _fontDpi = DeviceDpi;
        _fontBasis = basis;
        _glyphFont?.Dispose(); _labelFont?.Dispose(); _smallGlyphFont?.Dispose();
        _glyphFont = new Font(Theme.IconFont, Math.Max(8, (int)Math.Round(basis * 0.30)), GraphicsUnit.Pixel);
        _smallGlyphFont = new Font(Theme.IconFont, Math.Max(6, (int)Math.Round(basis * 0.12)), GraphicsUnit.Pixel);
        _labelFont = new Font("Segoe UI Semibold", Math.Max(9, (int)Math.Round(basis * 0.15)), GraphicsUnit.Pixel);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        EnsureFonts();
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = ClientRectangle;

        var state = _dragOver ? TileState.Ready : _hover ? TileState.Hover : TileState.Idle;
        // A side (left/right) Edge Tab is too narrow for text: it shows the glyph only.
        // The other designs follow the label setting; Minimal never shows the label.
        bool labelOk = DropBoxStyle.ShowsLabel(_style, _showLabel)
            && !(_style == DropBoxStyle.Edge && DropBoxStyle.EdgeIsVertical(_edge));
        var label = labelOk
            ? (_dragOver ? Loc.T("target.release", "Release") : Loc.T("target.dropHere", "Drop"))
            : null;
        bool sideBySide = _style == DropBoxStyle.Edge && !DropBoxStyle.EdgeIsVertical(_edge) && label != null;
        var palette = Theme.For(_tileTheme);
        var accent = Theme.AccentFor(palette);
        TileFace.Paint(g, bounds, _style, _edge, FaceColorsFor(_style, palette, accent, state, _elevated), accent, state,
            label, _elevated ? Theme.GlyphWarning : Theme.GlyphDownload, sideBySide, _locked,
            DeviceDpi / 96.0, _glyphFont!, _labelFont!, _smallGlyphFont!);
    }

    /// <summary>
    /// The face colors for a design in a state, painted from one palette. The Tile
    /// design rests on its palette as it stands — under the default that palette is
    /// graphite, a solid graphite face with a near-white glyph — and takes the
    /// accent blend only while a drop is ready, so color means "ready". A hover
    /// lifts the resting fill a step toward the accent. The other designs follow
    /// the same rules in every state. Static so the Settings window's preview
    /// strip paints with the very same math.
    /// </summary>
    internal static TileFaceColors FaceColorsFor(string style, Theme.Palette palette, Color accent, TileState state, bool elevated)
    {
        var bg = Theme.RgbOf(palette.Bg);
        // On light themes a heavy ready tint muddies the background. The outline and "Release"
        // still communicate readiness. Keep the dark themes' more visible tint.
        var readyTint = palette.IsDark ? 0.35 : palette.Design == SurfaceDesign.Neubrutalist ? 0.12 : 0.22;
        var fill = state == TileState.Ready ? Theme.Blend(bg, accent, readyTint)
            : state == TileState.Hover ? Theme.Blend(bg, accent, 0.10)
            : bg;
        var text = Theme.RgbOf(palette.Text);
        var preferredGlyph = elevated ? Theme.RgbOf(palette.Warning)
            : (style == DropBoxStyle.Tile && state != TileState.Ready) || state == TileState.Idle ? text : accent;
        var glyph = Theme.ReadableForeground(preferredGlyph, fill, 3);
        return new TileFaceColors(fill, Theme.RgbOf(palette.Border), glyph,
            Theme.ReadableForeground(text, fill), palette.Design);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _glass.Dispose();
            _textMenu?.Dispose();
            _menu.Dispose();
            _tip.Dispose();
            _glyphFont?.Dispose(); _labelFont?.Dispose(); _smallGlyphFont?.Dispose();
        }
        base.Dispose(disposing);
    }
}
