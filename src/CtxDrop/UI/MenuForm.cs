namespace CtxDrop.UI;

/// <summary>
/// The contextual action menu. Every entry point (drop on the exe, Send To, a drop on the
/// floating target, a drop on this window) arrives here with raw paths.
/// </summary>
internal sealed partial class MenuForm : Form
{
    enum Phase { Loading, Menu, Running, Sample, Done }

    sealed class Row
    {
        public string? Header { get; init; }
        public string? Info { get; init; }
        public DropAction? Action;
        public int Count { get; init; }
        public int Shortcut { get; init; }
        public IReadOnlyList<InputItem>? ExactTargets;
        public bool FfmpegMissing { get; init; }
        public bool OfficeMissing { get; init; }
        public bool Warn { get; init; }
        public bool Hidden { get; init; }

        public string Title = "";
        public string? SkipDetails { get; init; }
        public bool Selectable => Action != null;

        /// <summary>What screen readers say for the row (the list is owner-drawn, so they read this text).</summary>
        public override string ToString()
        {
            if (Header != null) return Count > 0 ? $"{Header}, {Count}" : Header;
            if (Info != null) return Info;
            var parts = new List<string> { Shortcut > 0 ? $"{Shortcut}  {Title}" : Title };
            if (Action != null && Loc.ActionDetail(Action) is { Length: > 0 } detail) parts.Add(detail);
            if (RowTag(this) is { Length: > 1 } tag) parts.Add(tag); // "…" alone isn't worth reading out
            if (SkipDetails is { Length: > 0 } skipped) parts.Add(skipped);
            return string.Join(", ", parts);
        }
    }

    /// <summary>The note at the right of an action row: a missing tool, or "…" when it asks for options.</summary>
    static string RowTag(Row row) => row.OfficeMissing ? Loc.T("menu.needsOffice", "needs LibreOffice")
        : row.FfmpegMissing ? Loc.T("menu.needsFfmpeg", "needs FFmpeg") : row.Action?.Params.Count > 0 ? "…" : "";

    sealed class JobRow
    {
        public required string Name;
        public int Index;
        public string? InputPath;
        public string? RunId;
        public int InputCount = 1, BatchCompleted, BatchTotal;
        public string? CurrentItem;
        public JobStatus Status { get; private set; } = JobStatus.Queued;
        public double Value;
        public JobResult? Result;
        public bool Finished => JobStatusRules.IsTerminal(Status);

        public bool TryTransition(JobStatus next)
        {
            try
            {
                Status = JobStatusRules.Advance(Status, next);
                return true;
            }
            catch (InvalidOperationException ex)
            {
                Log.Error($"Menu job {Name}: refused status change {Status} → {next}", ex);
                return false;
            }
        }

        public override string ToString() =>
            ResultText(this) is { Length: > 0 } result ? $"{Name}, {StatusText(this)}, {result}"
                : CurrentItem is { Length: > 0 } current ? $"{Name}, {StatusText(this)}, {current}" : $"{Name}, {StatusText(this)}";
    }

    static string StatusText(JobRow job) => job.Status switch
    {
        JobStatus.Queued => Loc.T("status.waiting", "In queue"),
        JobStatus.Running when job.BatchTotal > 1 => $"{job.BatchCompleted}/{job.BatchTotal} files",
        JobStatus.Running => $"{job.Value * 100:0}%",
        JobStatus.Done => Loc.T("status.done", "Done"),
        JobStatus.Skipped => Loc.T("status.skipped", "Skipped"),
        JobStatus.Failed => Loc.T("status.failed", "Failed"),
        _ => Loc.T("status.canceled", "Canceled"),
    };

    /// <summary>The line under a finished job: its output names and message, or why it failed.</summary>
    static string? ResultText(JobRow job) => job.Status == JobStatus.Running || job.Result is not { } res ? null
        : res.Status == JobStatus.Failed ? res.Message ?? Loc.T("status.failed", "Failed")
        : string.Join(", ", res.Outputs.Select(Path.GetFileName)) is { Length: > 0 } names
            ? "→ " + names + (res.Message is { } m ? $"  ·  {m}" : "")
            : res.Message ?? "";

    readonly AppHost _host;
    readonly IReadOnlyList<string> _raw;
    readonly Rectangle? _anchor;
    readonly string? _preferredActionId;
    PendingRun? _resumeRun;
    bool _autoResume;
    string? _pendingRunId;
    // The files a resume held back, handed from the prompt to the run it starts:
    // the run keeps them in the saved run while it works and leaves them there
    // when it ends. Null for every run that is not a partial resume.
    IReadOnlyList<string>? _pendingRemainder;
    string? _dropActionId;
    readonly Point _launchCursor;
    internal bool FileClickBusy => _phase is Phase.Running or Phase.Sample || _modal;

    Settings _settings = new();
    string? _settingsWarning;
    Tools _tools = new(null);
    List<InputItem> _items = [];
    IngestResult? _ingest;
    List<DropAction> _actions = [];
    readonly List<JobRow> _jobs = [];
    Phase _phase = Phase.Loading;

    /// <summary>The only way the phase changes: Loading → Menu | Done, Menu → Running,
    /// Running → Sample | Done, Sample → Running | Done.
    /// Anything else (a late callback, a double click) is refused and logged, never applied.</summary>
    bool TryEnter(Phase next)
    {
        bool ok = (_phase, next) switch
        {
            (Phase.Loading, Phase.Menu or Phase.Done) => true,
            (Phase.Menu, Phase.Running) => true,
            (Phase.Running, Phase.Sample or Phase.Done) => true,
            (Phase.Sample, Phase.Running or Phase.Done) => true,
            _ => false,
        };
        if (ok) _phase = next;
        else Log.Error($"Menu: refused phase change {_phase} → {next}");
        return ok;
    }
    bool _activatedOnce, _modal, _closeWhenStopped, _showHidden;
    CancellationTokenSource? _cts;
    int _lastSel = -1, _fontDpi;

    readonly Panel _header = new();
    readonly Label _title = new() { AutoEllipsis = true, UseMnemonic = false };
    readonly Label _sub = new() { AutoEllipsis = true, UseMnemonic = false };
    readonly Panel _filterWrap = new();
    readonly TextBox _filter = new() { BorderStyle = BorderStyle.None };
    readonly ThinBar _bar = new() { Dock = DockStyle.Top, Visible = false };
    readonly ListBox _list = new()
    {
        Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawVariable,
        IntegralHeight = false, TabStop = false,
    };
    /// <summary>The sample step's panel: it takes the list's place (the list hides)
    /// while the user looks at the one file that already ran. The picture shows the
    /// sample image itself when it can be decoded — a GIF result in motion — and a
    /// video result plays in the video panel, with Play/Pause and Open in the bar
    /// under it; the facts line under it all (or filling the panel, when nothing
    /// can be shown) carries the before/after facts.</summary>
    readonly Panel _samplePanel = new() { Dock = DockStyle.Fill, Visible = false };
    readonly PictureBox _samplePic = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom };
    readonly Panel _sampleVideo = new() { Dock = DockStyle.Fill, Visible = false };
    readonly FlowLayoutPanel _sampleBar = new()
    {
        Dock = DockStyle.Bottom, Visible = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.LeftToRight, WrapContents = false,
    };
    readonly Label _sampleFacts = new() { Dock = DockStyle.Bottom, UseMnemonic = false };
    Button _playBtn = null!, _openBtn = null!;
    readonly System.Windows.Forms.Timer _playTimer = new() { Interval = 400 };
    SamplePlayer? _player;
    string? _sampleOutput;
    // The sample step's pending decision: what "Run the rest" would run.
    DropAction? _sampleAction;
    IReadOnlyDictionary<string, string>? _sampleValues;
    List<InputItem>? _sampleRest;
    /// <summary>An extra line for the done notice, set by the sample step's stop.</summary>
    string? _doneNote;
    readonly Panel _footer = new() { Dock = DockStyle.Bottom };
    readonly Label _hint = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, AutoEllipsis = true };
    readonly FlowLayoutPanel _buttons = new()
    {
        Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
    };
    readonly ToolTip _tip = new();
    readonly WindowsGlassSurface _glass;
    Font _fTitle = null!, _fBody = null!, _fSmall = null!, _fSmallBold = null!, _fFilter = null!;

    public MenuForm(AppHost host, IReadOnlyList<string> rawPaths, Rectangle? anchor, string? preferredActionId = null, PendingRun? resumeRun = null, bool autoResume = false, Point? capturedPoint = null)
    {
        _host = host;
        _launchCursor = capturedPoint ?? Cursor.Position;
        _raw = rawPaths;
        _anchor = anchor;
        _preferredActionId = preferredActionId;
        _resumeRun = resumeRun;
        _autoResume = autoResume;

        Text = "CtxDrop";
        Icon = Theme.AppIcon;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = true;
        KeyPreview = true;
        AllowDrop = true;
        // Explorer keeps the physical click and may retain foreground focus. Keep this
        // short-lived popup visible without taking ownership of the Explorer window.
        TopMost = anchor.HasValue || capturedPoint.HasValue;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Padding = new Padding(Theme.Current == "glass" ? S(8) : Native.IsWindows11 ? 0 : 1);

        _header.Dock = DockStyle.Top;
        _header.BackColor = Theme.Bg;
        _title.ForeColor = Theme.Text;
        _sub.ForeColor = Theme.SubText;
        _filterWrap.BackColor = Theme.Surface;
        _filter.BackColor = Theme.Surface;
        _filter.ForeColor = Theme.Text;
        _filterWrap.Controls.Add(_filter);
        _header.Controls.AddRange([_title, _sub, _filterWrap]);

        _list.BackColor = Theme.Bg;
        _list.ForeColor = Theme.Text;
        _list.AllowDrop = true;
        _footer.BackColor = Theme.Bg;
        _hint.ForeColor = Theme.SubText;
        _footer.Controls.Add(_hint);
        _footer.Controls.Add(_buttons);

        // Spoken names for controls that have no visible label of their own.
        _filter.AccessibleName = Loc.T("menu.search", "Search actions…").TrimEnd('…', '.');
        _list.AccessibleName = Loc.T("a11y.actions", "Actions");
        _samplePic.AccessibleRole = AccessibleRole.Graphic;
        _samplePic.AccessibleName = Loc.T("a11y.sample", "Sample result");
        _sampleVideo.AccessibleRole = AccessibleRole.Animation;
        _sampleVideo.AccessibleName = Loc.T("a11y.sample", "Sample result");

        _samplePanel.BackColor = Theme.Bg;
        _samplePic.BackColor = Theme.Bg;
        _sampleFacts.ForeColor = Theme.Text;
        _sampleVideo.BackColor = Color.Black;
        _sampleBar.BackColor = Theme.Bg;
        _playBtn = Theme.MakeButton(Loc.T("sample.play", "&Play"), Font, (_, _) => TogglePlay());
        _openBtn = Theme.MakeButton(Loc.T("sample.open", "&Open"), Font, (_, _) => OpenSample());
        _sampleBar.Controls.Add(_playBtn);
        _sampleBar.Controls.Add(_openBtn);
        _sampleVideo.Resize += (_, _) => _player?.FitWindow();
        _playTimer.Tick += (_, _) => OnPlayTick();
        // Dock order inside the panel: the facts dock first (the bottom), the bar
        // above them, then the picture and the video panel fill what is left.
        _samplePanel.Controls.Add(_samplePic);
        _samplePanel.Controls.Add(_sampleVideo);
        _samplePanel.Controls.Add(_sampleBar);
        _samplePanel.Controls.Add(_sampleFacts);

        // Dock order: the last added docks first. The sample panel is added before
        // the list so it docks after the header, the bar and the footer, into the
        // same fill the list uses; only one of the two is ever visible.
        Controls.Add(_samplePanel);
        Controls.Add(_list);
        Controls.Add(_bar);
        Controls.Add(_footer);
        Controls.Add(_header);
        InitializeTreeMenu();
        InitializeFileToolbar();
        InitializeOutputPreview();

        _filter.TextChanged += (_, _) =>
        {
            if (_phase != Phase.Menu) return;
            RebuildRows();
        };
        // The search box opens focused, and a focused box hides the standard cue
        // banner — keep the "Search actions…" label on show (see Native.SetCueBanner).
        _filter.HandleCreated += (_, _) => Native.SetCueBanner(_filter.Handle, Loc.T("menu.search", "Search actions…"));
        _list.MeasureItem += (_, e) => e.ItemHeight = e.Index >= 0 && e.Index < _list.Items.Count ? RowHeight(_list.Items[e.Index]) : S(30);
        _list.DrawItem += DrawItem;
        _list.MouseMove += ListMouseMove;
        _list.MouseClick += ListMouseClick;
        _list.MouseUp += ListMouseUp;
        _list.SelectedIndexChanged += (_, _) => { KeepSelectionOnActions(); UpdateEffectLine(); };
        _list.DragEnter += (_, e) =>
        {
            _dropActionId = null;
            e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        };
        _list.DragOver += (_, e) =>
        {
            if (e.Data?.GetDataPresent(DataFormats.FileDrop) != true) { e.Effect = DragDropEffects.None; return; }
            e.Effect = DragDropEffects.Copy;
            int index = _list.IndexFromPoint(_list.PointToClient(new Point(e.X, e.Y)));
            if (index >= 0 && _list.Items[index] is Row { Action: { } action } row)
            {
                _dropActionId = action.Id;
                if (_list.SelectedIndex != index) Select(index);
            }
            else _dropActionId = null;
        };
        _list.DragLeave += (_, _) => _dropActionId = null;
        _list.DragDrop += (_, e) =>
        {
            var actionId = _dropActionId;
            _dropActionId = null;
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
                _host.OpenMenu(paths, null, actionId);
        };

        DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
                _host.OpenMenu(paths, null);
        };

        SetListItems([new Row { Info = Loc.N("menu.inspecting", _raw.Count, "CtxDrop examines {0} item…", "CtxDrop examines {0} items…") }]);
        _glass = new WindowsGlassSurface(this, () => Theme.Current, () => _settings.GlassBackgroundOpacity,
            () => Theme.Bg, refreshed: () => { Theme.PaintTree(this, Theme.CurrentPalette); _header.Invalidate(); Invalidate(); }, headerBottom: () => _header.Bottom);
        _header.Paint += (_, e) => _glass.PaintHeader(e.Graphics, _header.ClientRectangle,
            new[] { _title, _sub, (Control)_filterWrap }.Where(control => control.Visible).Select(control => control.Bounds));
        _glass.SealOpaqueControls(_title, _sub, _filterWrap, _filter);
    }

    int S(double v) => (int)Math.Round(v * DeviceDpi / 96.0);

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            if (!Native.IsWindows11) cp.ClassStyle |= 0x20000; // CS_DROPSHADOW (Windows 11 gets a DWM border instead)
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.ApplyChrome(Handle, Theme.Dark, rounded: true, border: Theme.Border);
        Native.SetWindowTheme(_list.Handle, Theme.Dark ? "DarkMode_Explorer" : "Explorer", null);
    }

    public void ShowNear()
    {
        Location = _anchor?.Location ?? _launchCursor; // create the window on the right monitor (for DPI)
        _ = Handle;
        Relayout();
        Show();
        Activate();
        Native.SetForegroundWindow(Handle);
        _filter.Focus();
    }

    void PlaceWindow()
    {
        var area = Screen.FromPoint(_anchor?.Location ?? _launchCursor).WorkingArea;
        Location = _anchor is { } a
            ? Placement.BesideAnchor(a, Size, area, S(8))
            : Placement.Clamp(new Point(_launchCursor.X - S(24), _launchCursor.Y - S(16)), Size, area, S(8));
    }
}
