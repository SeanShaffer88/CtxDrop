namespace CtxDrop.UI;

/// <summary>
/// The contextual action menu. Every entry point (drop on the exe, Send To, a drop on the
/// floating target, a drop on this window) arrives here with raw paths.
/// </summary>
internal sealed class MenuForm : Form
{
    enum Phase { Loading, Menu, Running, Sample, Done }

    sealed class Row
    {
        public string? Header, Info;
        public DropAction? Action;
        public int Count, Shortcut;
        public bool FfmpegMissing, OfficeMissing, Warn, Hidden;
        /// <summary>The start view's last row: choosing it swaps the short list for the full grouped list.</summary>
        public bool AllActions;
        public string Title = "";
        public bool Selectable => Action != null || AllActions;

        /// <summary>What screen readers say for the row (the list is owner-drawn, so they read this text).</summary>
        public override string ToString()
        {
            if (Header != null) return Count > 0 ? $"{Header}, {Count}" : Header;
            if (Info != null) return Info;
            var parts = new List<string> { Shortcut > 0 ? $"{Shortcut}  {Title}" : Title };
            if (Action != null && Loc.ActionDetail(Action) is { Length: > 0 } detail) parts.Add(detail);
            if (RowTag(this) is { Length: > 1 } tag) parts.Add(tag); // "…" alone isn't worth reading out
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
        JobStatus.Queued => Loc.T("status.waiting", "Waiting"),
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
    readonly Point _launchCursor = Cursor.Position;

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
    /// <summary>True while the picker shows its compact start view (pinned and suggested
    /// actions plus the All actions row). Typing, or choosing All actions, swaps to the
    /// full grouped list; clearing the search or pressing Esc swaps back.</summary>
    bool _startView = true;
    CancellationTokenSource? _cts;
    int _lastSel = -1, _fontDpi;

    readonly Panel _header = new();
    readonly Label _title = new() { AutoEllipsis = true, UseMnemonic = false };
    readonly Label _sub = new() { AutoEllipsis = true, UseMnemonic = false };
    readonly Panel _filterWrap = new();
    readonly TextBox _filter = new() { BorderStyle = BorderStyle.None, PlaceholderText = Loc.T("menu.search", "Search actions…") };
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
    readonly Label _hint = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
    readonly FlowLayoutPanel _buttons = new()
    {
        Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
    };
    readonly ToolTip _tip = new();
    Font _fTitle = null!, _fBody = null!, _fSmall = null!, _fSmallBold = null!;

    public MenuForm(AppHost host, IReadOnlyList<string> rawPaths, Rectangle? anchor, string? preferredActionId = null, PendingRun? resumeRun = null, bool autoResume = false)
    {
        _host = host;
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
        TopMost = anchor.HasValue; // stay above the always-on-top drop target it was opened from
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Padding = new Padding(Native.IsWindows11 ? 0 : 1);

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

        _filter.TextChanged += (_, _) =>
        {
            if (_phase != Phase.Menu) return;
            if (_filter.TextLength == 0) _startView = true; // an empty search is the start view again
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

        SetListItems([new Row { Info = Loc.N("menu.inspecting", _raw.Count, "Inspecting {0} item…", "Inspecting {0} items…") }]);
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

    // ── Loading ──────────────────────────────────────────────────────────────────

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            var raw = _raw;
            var (settings, warning, tools, ingest) = await Task.Run(() =>
            {
                var (s, w) = SettingsStore.Load();
                var t = new Tools(FfmpegLocator.Find(s), OfficeLocator.Find(s));
                var ing = PathIngest.Ingest(raw, s.MaxFolderFiles);
                Parallel.ForEach(ing.Items, new ParallelOptions { MaxDegreeOfParallelism = 4 }, Detector.Classify);
                return (s, w, t, ing);
            });
            if (IsDisposed) return;
            _settings = settings;
            _settingsWarning = warning;
            _tools = tools;
            _ingest = ingest;
            _items = ingest.Items;
            EnterMenu();
        }
        catch (Exception ex)
        {
            Log.Error("Inspecting dropped files failed", ex);
            if (IsDisposed || !TryEnter(Phase.Done)) return;
            _title.Text = Loc.T("menu.readFailed", "Couldn't read those files");
            _sub.Text = ex.Message;
            SetListItems([]);
            SetFooter(Loc.T("footer.escClose", "Esc to close"), (Loc.T("button.close", "Close"), Close));
            Relayout();
        }
    }

    void EnterMenu()
    {
        if (!TryEnter(Phase.Menu)) return;
        _actions = ActionRegistry.Create(_settings);
        // Favorites and recents name actions by id; one that left the registry drops out silently.
        var known = _actions.Select(a => a.Id).ToHashSet();
        _settings.PinnedActions = ActionLists.Prune(_settings.PinnedActions, known);
        _settings.RecentActions = ActionLists.Prune(_settings.RecentActions, known, ActionLists.MaxRecent);
        _title.Text = _items.Count == 1 ? ShortName(_items[0].Name) : _items.Count == 0 ? Loc.T("menu.nothing", "Nothing to work with") : Loc.N("count.items", _items.Count, "{0} item", "{0} items");
        _sub.Text = Summary();
        var details = _ingest!.Problems.Concat(_items.Where(i => i.Note != null).Select(i => $"{i.Name}: {i.Note}")).Take(25).ToList();
        _tip.SetToolTip(_sub, details.Count > 0 ? string.Join(Environment.NewLine, details) : null);
        SetFooter(Loc.T("footer.menu", "↑↓ Enter  ·  1–9  ·  type to filter  ·  Esc"), (Loc.T("button.settings", "Settings"), OpenSettings), (Loc.T("button.manage", "&Manage…"), OpenManage));
        RebuildRows();
        Relayout();
        _filter.Focus();
        if (_resumeRun != null) BeginInvoke(() => { if (_autoResume) AutoResume(); else OfferResume(); });
        if (_preferredActionId is { } preferred)
            BeginInvoke(() =>
            {
                if (IsDisposed || _phase != Phase.Menu) return;
                Row? FindRow() => _list.Items.OfType<Row>().FirstOrDefault(r => r.Action?.Id == preferred && r.Selectable);
                var row = FindRow();
                // The start view is short: an action it leaves out is in the full list,
                // not a mismatch — swap views and look again before saying so.
                if (row is null && _startView) { _startView = false; RebuildRows(); row = FindRow(); }
                if (row != null) Execute(row);
                else _sub.Text = Loc.T("menu.mismatch", "Those files don't match the dropped action. Choose an action below.");
            });
    }

    void OfferResume()
    {
        if (_resumeRun is not { } pending || IsDisposed || _phase != Phase.Menu) return;
        _resumeRun = null;
        var action = _actions.FirstOrDefault(a => a.Id == pending.ActionId);
        var targets = action?.Targets(_items) ?? [];
        if (action is null || targets.Count == 0)
        {
            var discard = new TaskDialogButton(Loc.T("resume.discardRun", "Discard saved run"));
            var page = new TaskDialogPage
            {
                Caption = "CtxDrop",
                Heading = Loc.T("resume.cantHeading", "A saved run can't be resumed"),
                Text = Loc.T("resume.cantText", "Its action is no longer available for these files. You can discard the saved run; otherwise it remains in the queue."),
                Icon = TaskDialogIcon.Warning,
                Buttons = { discard, TaskDialogButton.Cancel },
            };
            if (ShowTask(page, out var clicked) && clicked == discard) PendingRuns.Remove(pending.Id);
            return;
        }

        // The journal knows what the interrupted run already proved, when it has a
        // record for this run: files done there are not run again, files that
        // changed are named, and files with no recorded result are retried only
        // when the user says so. A run with no record (saved before the journal
        // existed) resumes the way it always has.
        var record = RunHistory.Load().FirstOrDefault(r => r.Id == pending.Id);
        var plan = record is null ? null : ResumePlanner.Plan(targets.Select(t => t.Path), record);

        var discardRun = new TaskDialogButton(Loc.T("resume.discard", "Discard"));
        var later = new TaskDialogButton(Loc.T("resume.later", "Later"));
        var prompt = new TaskDialogPage
        {
            Caption = "CtxDrop",
            Heading = Loc.T("resume.heading", "Resume an interrupted action?"),
            Icon = TaskDialogIcon.Information,
        };
        prompt.Buttons.Add(discardRun);
        prompt.Buttons.Add(later);

        if (plan is null)
        {
            var resume = new TaskDialogButton(Loc.T("resume.resume", "Resume"));
            prompt.Text = Loc.F("resume.text", "{0} · {1} files\n\nThe action may repeat work completed just before the app closed.", Loc.ActionTitle(action, targets.Count), targets.Count);
            prompt.Buttons.Insert(0, resume);
            if (!ShowTask(prompt, out var picked)) return;
            if (picked == discardRun) PendingRuns.Remove(pending.Id);
            else if (picked == resume)
            {
                // Files the action no longer takes stay in the saved run; only
                // the files that run leave it. The rewrite lands before the
                // run starts, so a crash during the run cannot lose them.
                var remainder = ResumePlanner.Remainder(pending.Paths, null, targets.Select(t => t.Path));
                PendingRuns.KeepOnly(pending.Id, remainder);
                RunSeeded(pending, action, targets, remainder);
            }
            return;
        }

        var lines = new List<string>
        {
            Loc.F("resume.textKnown", "{0} · {1} files\n\nThe run's saved results say what is left to do.", Loc.ActionTitle(action, targets.Count), targets.Count),
        };
        if (plan.Skipped.Count > 0)
            lines.Add(Loc.N("resume.skipped", plan.Skipped.Count, "{0} file is done and will be skipped", "{0} files are done and will be skipped"));
        if (plan.Changed.Count > 0)
            lines.Add(Loc.N("resume.changed", plan.Changed.Count, "{0} file changed since the run", "{0} files changed since the run"));
        if (plan.Uncertain.Count > 0)
            lines.Add(Loc.N("resume.uncertain", plan.Uncertain.Count, "{0} file has no recorded result", "{0} files have no recorded result"));
        prompt.Text = string.Join("\n", lines);

        TaskDialogButton? resumePlanned = null, resumeRetry = null;
        if (plan.ToRun.Count > 0)
        {
            resumePlanned = new TaskDialogButton(Loc.T("resume.resume", "Resume"));
            prompt.Buttons.Insert(0, resumePlanned);
        }
        if (plan.Uncertain.Count > 0)
        {
            resumeRetry = new TaskDialogButton(Loc.T("resume.resumeRetry", "Resume and retry uncertain files"));
            prompt.Buttons.Insert(resumePlanned is null ? 0 : 1, resumeRetry);
        }
        if (!ShowTask(prompt, out var selected)) return;
        if (selected == discardRun) { PendingRuns.Remove(pending.Id); return; }
        List<string>? chosen = null;
        if (resumePlanned is not null && selected == resumePlanned) chosen = [.. plan.ToRun];
        else if (resumeRetry is not null && selected == resumeRetry) chosen = [.. plan.ToRun, .. plan.Uncertain];
        if (chosen is null) return; // Later, or the dialog was closed
        var chosenSet = chosen.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var runTargets = targets.Where(t => chosenSet.Contains(t.Path)).ToList();
        if (runTargets.Count > 0)
        {
            // The files the user did not choose — the held uncertain files —
            // stay in the saved run. The rewrite lands before the run starts,
            // so a crash during the run cannot lose them; the run leaves
            // exactly this remainder behind when it ends.
            var remainder = ResumePlanner.Remainder(pending.Paths, plan, chosen);
            PendingRuns.KeepOnly(pending.Id, remainder);
            RunSeeded(pending, action, runTargets, remainder);
        }
    }

    /// <summary>A run the caller already decided on (a resume the user approved,
    /// a retry from the Recent runs page): it starts at once, with the saved
    /// action and parameters, and no prompt. A seed whose action no longer fits
    /// its files falls back to the resume prompt, which explains why.</summary>
    void AutoResume()
    {
        if (_resumeRun is not { } pending || IsDisposed || _phase != Phase.Menu) return;
        var action = _actions.FirstOrDefault(a => a.Id == pending.ActionId);
        var targets = action?.Targets(_items) ?? [];
        if (action is null || targets.Count == 0) { OfferResume(); return; }
        _resumeRun = null;
        RunSeeded(pending, action, targets);
    }

    /// <summary>Runs a saved run's targets with its saved parameters over the
    /// action's defaults, under the saved run's own id — so the journal record
    /// and the queue entry both stay the same run. A <paramref name="remainder"/>
    /// names the saved run's files this run does not touch: they stay in the
    /// queue entry while the run works, and the entry is left holding exactly
    /// them when the run ends.</summary>
    void RunSeeded(PendingRun pending, DropAction action, List<InputItem> targets, IReadOnlyList<string>? remainder = null)
    {
        var values = action.Params.ToDictionary(p => p.Key, p => p.Default);
        foreach (var (key, value) in pending.Parameters)
            if (values.ContainsKey(key)) values[key] = value;
        _pendingRemainder = remainder;
        _ = RunJobsAsync(action, targets, values, pending.Id);
    }

    string Summary()
    {
        var parts = _items.GroupBy(i => i.Kind).OrderByDescending(g => g.Count())
            .Select(g => KindCount(g.Key, g.Count())).ToList();
        if (_items.Count > 0) parts.Add(Fmt.Bytes(_items.Sum(i => i.Size)));
        int missing = _ingest!.Problems.Count, unreadable = _items.Count(i => !i.Readable);
        if (missing > 0) parts.Add(Loc.N("count.skipped", missing, "{0} skipped", "{0} skipped"));
        if (unreadable > 0) parts.Add(Loc.N("count.unreadable", unreadable, "{0} unreadable", "{0} unreadable"));
        if (_ingest.Truncated) parts.Add(Loc.F("menu.truncated", "first {0} files only", _settings.MaxFolderFiles));
        return string.Join("  ·  ", parts);
    }

    static string KindCount(FileKind k, int n) => k switch
    {
        FileKind.Video => Loc.N("count.video", n, "{0} video", "{0} videos"),
        FileKind.Image => Loc.N("count.image", n, "{0} image", "{0} images"),
        FileKind.Audio => Loc.N("count.audio", n, "{0} audio file", "{0} audio files"),
        FileKind.Archive => Loc.N("count.archive", n, "{0} archive", "{0} archives"),
        FileKind.Text => Loc.N("count.text", n, "{0} text file", "{0} text files"),
        FileKind.Document => Loc.N("count.document", n, "{0} document", "{0} documents"),
        _ => Loc.N("count.other", n, "{0} other file", "{0} other files"),
    };

    void RebuildRows()
    {
        var words = _filter.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var rows = new List<Row>();
        if (_settingsWarning != null) rows.Add(new Row { Info = _settingsWarning, Warn = true });
        if (_items.Count == 0)
            rows.AddRange(_ingest!.Problems.Take(12).Select(p => new Row { Info = p, Warn = true }));

        int shortcut = 1;
        var hidden = _settings.HiddenActions.ToHashSet();
        var usable = _actions
            .Select(a => (Action: a, Accepted: a.Targets(_items)))
            .Where(x => x.Accepted.Count > 0 && Matches(x.Action, words) && (_showHidden || !hidden.Contains(x.Action.Id)))
            .ToList();
        void AddGroup(string header, int count, IEnumerable<(DropAction Action, List<InputItem> Accepted)> acts)
        {
            var list = acts.ToList();
            if (list.Count == 0) return;
            rows.Add(new Row { Header = header, Count = count });
            foreach (var (a, accepted) in list)
            {
                rows.Add(new Row
                {
                    Action = a,
                    Count = accepted.Count,
                    Title = Loc.ActionTitle(a, accepted.Count),
                    Shortcut = shortcut <= 9 ? shortcut++ : 0,
                    FfmpegMissing = _tools.Ffmpeg is null && accepted.Any(a.NeedsFfmpeg),
                    OfficeMissing = _tools.Office is null && a.NeedsOffice,
                    Hidden = hidden.Contains(a.Id),
                });
            }
        }

        // The start view: a short list of pinned and suggested actions, then the row
        // that opens the full list. SuggestedActions does the picking; the favorites
        // keep their own header, the rest sit under Suggested.
        void AddStartRows()
        {
            var picked = SuggestedActions.Pick(usable.Select(x => x.Action).ToList(), _items, _settings.PinnedActions);
            var pinned = _settings.PinnedActions.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var favs = picked.Where(a => pinned.Contains(a.Id)).ToList();
            var rest = picked.Where(a => !pinned.Contains(a.Id)).ToList();
            if (favs.Count > 0)
            {
                rows.Add(new Row { Header = Loc.T("menu.favorites", "Favorites") });
                foreach (var a in favs) rows.Add(StartRow(a));
            }
            if (rest.Count > 0)
            {
                rows.Add(new Row { Header = Loc.T("menu.suggested", "Suggested") });
                foreach (var a in rest) rows.Add(StartRow(a));
            }
            if (picked.Count > 0)
                rows.Add(new Row { AllActions = true, Title = Loc.T("menu.allActions", "All actions"), Shortcut = shortcut <= 9 ? shortcut++ : 0 });

            Row StartRow(DropAction a)
            {
                var accepted = a.Targets(_items);
                return new Row
                {
                    Action = a,
                    Count = accepted.Count,
                    Title = Loc.ActionTitle(a, accepted.Count),
                    Shortcut = shortcut <= 9 ? shortcut++ : 0,
                    FfmpegMissing = _tools.Ffmpeg is null && accepted.Any(x => a.NeedsFfmpeg(x)),
                    OfficeMissing = _tools.Office is null && a.NeedsOffice,
                    Hidden = hidden.Contains(a.Id),
                };
            }
        }

        if (_startView && words.Length == 0 && _items.Count > 0)
        {
            AddStartRows();
        }
        else
        {
            // Favorites come first, then the recent actions; neither group is repeated below.
            // An action can sit in both groups — it ran lately and the user pinned it.
            var top = new HashSet<string>();
            var favorites = _settings.PinnedActions.Select(id => usable.FirstOrDefault(x => x.Action.Id == id)).Where(x => x.Action != null).ToList();
            AddGroup(Loc.T("menu.favorites", "Favorites"), 0, favorites);
            foreach (var f in favorites) top.Add(f.Action.Id);
            var recents = _settings.RecentActions.Select(id => usable.FirstOrDefault(x => x.Action.Id == id)).Where(x => x.Action != null).ToList();
            AddGroup(Loc.T("menu.recent", "Recent"), 0, recents);
            foreach (var r in recents) top.Add(r.Action.Id);

            // Saved chains follow, under their own header; a chain never repeats in its
            // section group below (its section is File, like any file action).
            var chainRows = usable.Where(x => x.Action.Chain != null && !top.Contains(x.Action.Id)).ToList();
            AddGroup(Loc.T("menu.chains", "Chains"), 0, chainRows);
            foreach (var c in chainRows) top.Add(c.Action.Id);

            foreach (var section in Sections.Ordered(_items))
            {
                var kind = Sections.KindOf(section);
                AddGroup(Loc.Section(section), kind is { } k ? _items.Count(i => i.Kind == k) : 0,
                    usable.Where(x => x.Action.Section == section && x.Action.Chain is null && !top.Contains(x.Action.Id)));
            }
        }
        if (_items.Count > 0 && !rows.Any(r => r.Selectable))
            rows.Add(new Row { Info = words.Length > 0 ? Loc.F("menu.noMatch", "No actions match “{0}”", _filter.Text.Trim()) : Loc.T("menu.noActions", "No actions for these files") });

        SetListItems(rows);
        var first = rows.FindIndex(r => r.Selectable);
        if (first >= 0) Select(first);
        UpdateEffectLine();
        if (IsHandleCreated && _phase == Phase.Menu) Relayout();
    }

    /// <summary>A long file name for the header: the middle goes, the start and the
    /// extension stay, so the name is still recognizable at a glance.</summary>
    static string ShortName(string name)
    {
        const int max = 36;
        if (name.Length <= max) return name;
        int tail = Math.Clamp(Path.GetExtension(name).Length + 8, 8, 14);
        return name[..(max - 1 - tail)] + "…" + name[^tail..];
    }

    /// <summary>The registry by id, for resolving chain steps in the effect line and
    /// the review step.</summary>
    Dictionary<string, DropAction> RegistryById() =>
        _actions.ToDictionary(a => a.Id, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The footer's strip in the menu phase: what the marked action will do, in one
    /// sentence, before it runs. It replaces the key hints while the menu is up (the
    /// hints live on in the rows' number badges); other phases set their own footer.
    /// </summary>
    void UpdateEffectLine()
    {
        if (_phase != Phase.Menu) return;
        var row = _list.SelectedItem as Row;
        _hint.Text = row?.Action is { } a
            ? EffectLine.For(a, row.Count, _settings.OutputLocation, RegistryById())
            : EffectLine.For(null, _items.Count, _settings.OutputLocation);
    }

    static bool Matches(DropAction a, string[] words)
    {
        if (words.Length == 0) return true;
        var hay = $"{a.Title} {a.DetailText} {a.Section} {Loc.ActionTitle(a)} {Loc.ActionDetail(a)} {Loc.Section(a.Section)}";
        return words.All(w => hay.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    // ── Running actions ──────────────────────────────────────────────────────────

    async void Execute(Row row)
    {
        if (_phase != Phase.Menu) return;
        if (row.AllActions) { _startView = false; RebuildRows(); return; }
        if (row.Action is not { } action) return;
        try { await RunActionAsync(action); }
        catch (Exception ex)
        {
            Log.Error($"Running {action.Id}", ex);
            ShowError(Loc.T("error.actionFailed", "That action failed"), ex.Message);
        }
    }

    async Task RunActionAsync(DropAction a)
    {
        var targets = a.Targets(_items);
        if (targets.Count == 0) return;
        if (_tools.Office is null && a.NeedsOffice) { ExplainOffice(); return; }
        if (_tools.Ffmpeg is null && targets.Any(a.NeedsFfmpeg) && !PromptForFfmpeg()) return;

        // Runs record themselves as recent in JobRunner (every surface passes through
        // it); instant actions run here instead, so they record at their own run point.
        var values = a.Params.ToDictionary(p => p.Key, p => p.Default);
        if (_settings.LastParams.TryGetValue(a.Id, out var last))
            foreach (var (k, v) in last) if (values.ContainsKey(k)) values[k] = v;

        if (a.Params.Count > 0)
        {
            using var dlg = new ParamDialog(a, values, targets.Count, _settings, Remember);
            DialogResult res;
            _modal = true;
            try { res = dlg.ShowDialog(this); } finally { _modal = false; }
            Activate();
            if (res != DialogResult.OK) { _filter.Focus(); return; }
            values = dlg.Values;
            var id = a.Id;
            var saved = new Dictionary<string, string>(values);
            _settings.LastParams[id] = saved;
            Remember(s => s.LastParams[id] = saved);
        }

        // An action that changes the original files themselves gets one review step
        // first: the effect line and the file names, then Run or Cancel. Everything
        // else stays one click.
        if (EffectLine.ChangesOriginals(a, RegistryById()) && !ConfirmOriginals(a, targets))
        {
            _filter.Focus();
            return;
        }

        if (a.Instant != null)
        {
            ActionLists.RecordRun(_settings, a.Id);
            a.Instant(targets);
            Close();
            return;
        }
        // A sample-capable action with a rest to decide on runs its first file
        // alone first; the sample step then offers the rest or ends the run.
        if (SampleFlow.ShouldOffer(a, targets.Count))
        {
            await RunSampleAsync(a, targets, values);
            return;
        }
        await RunJobsAsync(a, targets, values);
    }

    /// <summary>The sample step's first half: the first target runs alone through
    /// the normal pipeline (same output planning, same verification). Only a clean
    /// run with an output to show earns the sample step; anything else lands on
    /// the done notice exactly as a one-file run would, and the rest are not offered.</summary>
    async Task RunSampleAsync(DropAction a, List<InputItem> targets, IReadOnlyDictionary<string, string> values)
    {
        _sampleAction = a;
        _sampleValues = values;
        _sampleRest = targets.Skip(1).ToList();
        await RunJobsAsync(a, [targets[0]], values, finish: false);
        if (IsDisposed) return;
        var job = _jobs[0];
        if (job.Status != JobStatus.Done || job.Result?.Outputs is not { Count: > 0 } outputs)
        {
            ClearSample();
            EnterDone();
            return;
        }
        await EnterSampleAsync(a, targets[0], outputs[0], targets.Count);
    }

    /// <summary>The sample step itself: the produced image when it can be shown,
    /// a produced GIF in motion, a produced video playing, and the before/after
    /// facts either way. The facts come from the same probes the handlers use —
    /// the image header reader and the FFmpeg probe.</summary>
    async Task EnterSampleAsync(DropAction a, InputItem input, string output, int totalCount)
    {
        var kind = SampleFlow.KindFor(input.Kind, output);
        string facts;
        Image? pic = null;
        if (input.Kind == FileKind.Image)
        {
            facts = SampleFlow.ImageFacts(input.Name, Path.GetFileName(output),
                ImageOps.TryProbeSize(input.Path), input.Size,
                ImageOps.TryProbeSize(output), FileSize(output));
            try { pic = kind == SampleFlow.Kind.Gif ? ImageOps.LoadAnimated(output) : ImageOps.LoadGdi(output); }
            catch (Exception ex) { Log.Error("The sample image could not be shown", ex); }
        }
        else
        {
            if (kind == SampleFlow.Kind.Gif)
            {
                try { pic = ImageOps.LoadAnimated(output); }
                catch (Exception ex) { Log.Error("The sample GIF could not be shown", ex); }
            }
            var exe = _tools.Ffmpeg;
            var inDur = exe != null ? await Ffmpeg.ProbeDurationAsync(exe, input.Path, default) : null;
            var outDur = exe != null ? await Ffmpeg.ProbeDurationAsync(exe, output, default) : null;
            var inSize = exe != null ? await Ffmpeg.ProbeSizeAsync(exe, input.Path, default) : null;
            var outSize = exe != null ? await Ffmpeg.ProbeSizeAsync(exe, output, default) : null;
            // The probe reads a GIF's header too; the GIF on show is the backstop
            // for its dimensions when the probe could not read the output.
            outSize ??= pic != null ? (pic.Width, pic.Height) : null;
            facts = SampleFlow.VideoFacts(input.Name, Path.GetFileName(output),
                inDur, inSize, input.Size, outDur, outSize, FileSize(output));
        }
        if (IsDisposed || !TryEnter(Phase.Sample)) { pic?.Dispose(); return; }
        _bar.Visible = false;
        _title.Text = Loc.T("sample.heading", "Sample result");
        _sub.Text = Loc.ActionTitle(a, totalCount);
        _sampleOutput = output;
        _samplePic.Image = pic;
        _samplePic.Visible = pic != null;
        _sampleFacts.Dock = pic != null || kind == SampleFlow.Kind.Video ? DockStyle.Bottom : DockStyle.Fill;
        _sampleFacts.Text = facts;
        SetFooter("", (Loc.T("sample.runRest", "&Run the rest"), () => _ = RunRestAsync()),
                      (Loc.T("sample.stop", "Stop &here"), StopSample));
        Relayout();
        if (kind == SampleFlow.Kind.Video) await SetupVideoSampleAsync(output);
        if (!IsDisposed && _phase == Phase.Sample && _buttons.Controls.Count > 0)
        {
            _buttons.Controls[0].Focus();
            // The facts (sizes before and after) are a plain label the focus never reaches: say them once.
            if (_sampleFacts.Text.Length > 0 && _sampleFacts.IsHandleCreated)
                _sampleFacts.AccessibilityObject.RaiseAutomationNotification(System.Windows.Forms.Automation.AutomationNotificationKind.Other,
                    System.Windows.Forms.Automation.AutomationNotificationProcessing.ImportantMostRecent, _sampleFacts.Text);
        }
    }

    /// <summary>The video sample's playback: the real output file plays in the
    /// panel, with Play/Pause and Open in the bar under it. When this machine
    /// cannot play the file (a codec the MCI lacks, say), a frame taken from
    /// the output stands in, the bar keeps only Open, and Open plays the file
    /// in the default player instead.</summary>
    async Task SetupVideoSampleAsync(string output)
    {
        _sampleBar.Visible = true;
        _sampleVideo.Visible = true;
        _playBtn.Visible = true;
        _playBtn.Text = Loc.T("sample.play", "&Play");
        var player = new SamplePlayer(_sampleVideo);
        _player = player;
        if (player.TryOpen(output) && player.Play())
        {
            _playBtn.Text = Loc.T("sample.pause", "&Pause");
            _playTimer.Start();
            return;
        }
        // No playback on this machine: back to a still picture of the result.
        _player = null;
        player.Dispose();
        _playTimer.Stop();
        _playBtn.Visible = false;
        _sampleVideo.Visible = false;
        if (_tools.Ffmpeg is not { } exe) return;
        var tmp = ImageOps.TempFile(".png");
        try
        {
            await Ffmpeg.RunAsync(exe, FfArgs.Still(output, tmp, 0), null, default);
            if (IsDisposed || _phase != Phase.Sample) return;
            _samplePic.Image = ImageOps.LoadGdi(tmp);
            _samplePic.Visible = true;
        }
        catch (Exception ex) { Log.Error("The sample frame could not be shown", ex); }
        finally { ImageOps.TryDelete(tmp); }
    }

    void TogglePlay()
    {
        if (_player is not { } player) return;
        if (player.IsPlaying)
        {
            player.Pause();
            _playBtn.Text = Loc.T("sample.play", "&Play");
        }
        else if (player.Play())
            _playBtn.Text = Loc.T("sample.pause", "&Pause");
    }

    void OnPlayTick()
    {
        if (_player is { } player && player.SyncEnded())
            _playBtn.Text = Loc.T("sample.play", "&Play");
    }

    void OpenSample()
    {
        if (_sampleOutput is not { } output) return;
        try { ShellOps.OpenFile(output); }
        catch (Exception ex) { Log.Error("The sample output could not be opened", ex); }
    }

    /// <summary>"Run the rest": the remaining targets follow through the same
    /// pipeline, appended to the sample's job row, so the done notice covers
    /// the whole run.</summary>
    async Task RunRestAsync()
    {
        if (_phase != Phase.Sample || _sampleAction is not { } a
            || _sampleRest is not { } rest || _sampleValues is not { } values) return;
        ClearSample();
        await RunJobsAsync(a, rest, values, append: true);
    }

    /// <summary>"Stop here": the run ends with the sample as its only work. The
    /// done notice says so in plain words; the sample output stays.</summary>
    void StopSample()
    {
        if (_phase != Phase.Sample) return;
        _doneNote = Loc.N("sample.stopped", _sampleRest?.Count ?? 0,
            "The sample ran. The other file did not run.", "The sample ran. The other {0} files did not run.");
        ClearSample();
        EnterDone();
    }

    void ClearSample()
    {
        _playTimer.Stop();
        _player?.Dispose();
        _player = null;
        _sampleOutput = null;
        _sampleVideo.Visible = false;
        _sampleBar.Visible = false;
        _samplePic.Image?.Dispose();
        _samplePic.Image = null;
        _sampleAction = null;
        _sampleValues = null;
        _sampleRest = null;
    }

    static long FileSize(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>The review step for an action that changes its original files: what it
    /// does (the same line the footer strip shows) and the files it will touch.</summary>
    bool ConfirmOriginals(DropAction a, List<InputItem> targets)
    {
        var run = new TaskDialogButton(Loc.T("review.run", "Run"));
        var names = targets.Take(12).Select(t => t.Name).ToList();
        var text = EffectLine.For(a, targets.Count, _settings.OutputLocation, RegistryById())
            + "\n\n" + string.Join("\n", names);
        if (targets.Count > names.Count)
            text += "\n" + Loc.F("watch.previewMore", "… and {0} more files", targets.Count - names.Count);
        var page = new TaskDialogPage
        {
            Caption = "CtxDrop",
            Heading = Loc.T("review.heading", "Change the original files?"),
            Text = text,
            Icon = TaskDialogIcon.Warning,
            Buttons = { run, TaskDialogButton.Cancel },
        };
        return ShowTask(page, out var clicked) && clicked == run;
    }

    /// <summary>Runs targets through the job pipeline. With <paramref name="finish"/>
    /// false the caller takes over when the jobs end (the sample step does); with
    /// <paramref name="append"/> the new job rows join the ones already listed
    /// (the sample's row stays for "Run the rest").</summary>
    async Task RunJobsAsync(DropAction a, List<InputItem> targets, IReadOnlyDictionary<string, string> values, string? resumeId = null, bool finish = true, bool append = false)
    {
        // A partial resume hands over the files it held back; take them now,
        // before anything can start a second run with a stale handover.
        var remainder = _pendingRemainder;
        _pendingRemainder = null;
        if (!TryEnter(Phase.Running)) return;
        var queued = new PendingRun
        {
            Id = resumeId ?? Guid.NewGuid().ToString("N"),
            ActionId = a.Id,
            // The expanded target files, not the raw drop: a dropped folder must not be
            // expanded again at resume time, or the resumed run takes whatever the
            // folder holds then instead of the files this run started with. A resume's
            // held files ride along, so the saved run loses nothing if the app
            // closes mid-run; the cleanup below leaves it holding only them.
            Paths = remainder is null
                ? [.. targets.Select(t => t.Path)]
                : [.. targets.Select(t => t.Path).Union(remainder, StringComparer.OrdinalIgnoreCase)],
            Parameters = new Dictionary<string, string>(values),
        };
        _pendingRunId = queued.Id;
        if (!PendingRuns.Save(queued)) Log.Error("The running action could not be added to the persistent queue.");
        TopMost = false;
        var groups = a.Mode == ActionMode.Batch
            ? [targets]
            : targets.Select(t => new List<InputItem> { t }).ToList();

        if (!append) _jobs.Clear();
        int offset = _jobs.Count;
        for (int i = 0; i < groups.Count; i++)
            _jobs.Add(new JobRow
            {
                Name = groups[i].Count == 1 ? groups[i][0].Name : Loc.N("count.files", groups[i].Count, "{0} file", "{0} files"),
                Index = offset + i, InputCount = groups[i].Count, BatchTotal = groups[i].Count,
            });

        _title.Text = Loc.ActionTitle(a, targets.Count);
        _bar.Value = 0;
        _bar.Visible = true;
        SetFooter(Loc.T("footer.escCancel", "Esc to cancel"), (Loc.T("button.cancel", "Cancel"), () => RequestCancel()));
        SetListItems(_jobs);
        UpdateRunningSubtitle();
        Relayout();

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        await Task.WhenAll(groups.Select((g, i) => RunOneAsync(a, g, values, _jobs[offset + i], ct)));
        if (_pendingRunId is { } pendingId)
        {
            // A partial resume leaves the saved run holding exactly the files
            // it held back (KeepOnly removes the entry when none are left);
            // any other run's saved entry is spent.
            if (remainder is not null) PendingRuns.KeepOnly(pendingId, remainder);
            else PendingRuns.Remove(pendingId);
        }
        _pendingRunId = null;
        if (finish) EnterDone();
    }

    async Task RunOneAsync(DropAction a, IReadOnlyList<InputItem> group, IReadOnlyDictionary<string, string> values, JobRow job, CancellationToken ct)
    {
        var progress = new Progress<double>(v =>
        {
            if (job.Finished || IsDisposed) return;
            if (!job.TryTransition(JobStatus.Running)) return;
            job.Value = v;
            InvalidateJob(job);
            UpdateOverall();
        });
        var batchProgress = new Progress<(int Completed, int Total, string? Current)>(v =>
        {
            if (job.Finished || IsDisposed) return;
            if (!job.TryTransition(JobStatus.Running)) return;
            job.BatchCompleted = v.Completed;
            job.BatchTotal = v.Total;
            job.CurrentItem = v.Current;
            InvalidateJob(job);
            UpdateRunningSubtitle();
        });
        var result = await _host.Runner.RunAsync(a, group, values, _settings, _tools, progress, ct, batchProgress, runId: _pendingRunId);
        if (IsDisposed) return;
        job.Result = result;
        if (job.Status == JobStatus.Queued && result.Status != JobStatus.Canceled)
            job.TryTransition(JobStatus.Running);
        job.TryTransition(result.Status);
        job.Value = 1;
        InvalidateJob(job);
        UpdateOverall();
        UpdateRunningSubtitle();
    }

    void UpdateOverall()
    {
        int total = _jobs.Sum(j => Math.Max(1, j.InputCount));
        _bar.Value = total == 0 ? 0 : _jobs.Sum(j => Math.Max(1, j.InputCount) * (j.Finished ? 1 : j.Value)) / total;
    }

    void UpdateRunningSubtitle()
    {
        if (_phase != Phase.Running) return;
        int done = _jobs.Count(j => j.Finished);
        int totalFiles = _jobs.Sum(j => Math.Max(1, j.InputCount));
        int doneFiles = _jobs.Sum(j => j.Finished ? Math.Max(1, j.InputCount) : j.BatchTotal > 1 ? j.BatchCompleted : 0);
        _sub.Text = Loc.F("run.progress", "{0} of {1} files · {2} of {3} jobs finished",
            doneFiles, totalFiles, done, _jobs.Count);
    }

    void EnterDone()
    {
        if (!TryEnter(Phase.Done)) return;
        _bar.Visible = false;
        int ok = _jobs.Count(j => j.Status == JobStatus.Done);
        int skipped = _jobs.Count(j => j.Status == JobStatus.Skipped);
        int failed = _jobs.Count(j => j.Status == JobStatus.Failed);
        int canceled = _jobs.Count(j => j.Status == JobStatus.Canceled);
        var outputs = Outputs();
        var clip = string.Join(Environment.NewLine, _jobs.Select(j => j.Result?.ClipboardText).OfType<string>());

        var parts = new List<string>();
        if (outputs.Count > 0) parts.Add(Loc.N("done.created", outputs.Count, "{0} file created", "{0} files created"));
        else if (ok > 0) parts.Add(Loc.N("done.ok", ok, "{0} done", "{0} done"));
        if (skipped > 0) parts.Add(Loc.N("count.skipped", skipped, "{0} skipped", "{0} skipped"));
        if (failed > 0) parts.Add(Loc.N("done.failed", failed, "{0} failed", "{0} failed"));
        if (canceled > 0) parts.Add(Loc.N("done.canceled", canceled, "{0} canceled", "{0} canceled"));
        if (_doneNote is { } note) { parts.Add(note); _doneNote = null; }
        if (clip.Length > 0)
        {
            try { ShellOps.CopyText(clip); parts.Add(Loc.T("done.copied", "copied to clipboard")); }
            catch (System.Runtime.InteropServices.ExternalException) { parts.Add(Loc.T("done.clipboardBusy", "clipboard busy, not copied")); }
        }

        _title.Text = failed > 0 ? Loc.T("done.errors", "Finished with errors") : canceled > 0 ? Loc.T("status.canceled", "Canceled") : Loc.T("status.done", "Done");
        _sub.Text = string.Join("  ·  ", parts);
        // Undo covers this run only, and only the batches it recorded as completed.
        var undoBatches = UndoNotice.BatchesForRun(_settings, _jobs.Select(j => j.Result).OfType<JobResult>());
        // Open outputs covers this run only, and only outputs a Done job left on disk.
        var openOutputs = OpenOutputsNotice.OutputsForRun(_jobs.Select(j => j.Result).OfType<JobResult>());
        var buttons = new List<(string, Action)> { (Loc.T("button.close", "Close"), Close) };
        if (undoBatches.Count > 0)
            buttons.Add((Loc.T("button.undo", "&Undo"), () => UndoLastRun(undoBatches)));
        if (outputs.Count > 0)
            buttons.Add((outputs.Count == 1 ? Loc.T("button.copyPath", "Copy path") : Loc.T("button.copyPaths", "Copy paths"), CopyOutputs));
        SetFooter(outputs.Count > 0 ? Loc.T("footer.done", "O folder  ·  C copy  ·  Esc close") : failed > 0 ? Loc.T("footer.failed", "Click a failed row for details") : Loc.T("footer.escClose", "Esc to close"), [.. buttons]);
        if (openOutputs.Count > 0) AddOpenOutputsButton(openOutputs);
        _list.Invalidate();
        Relayout();

        if (_closeWhenStopped) { Close(); return; }
        // No auto-close while Undo or Open outputs is on offer: the window would be gone before the click.
        if (_settings.CloseWhenDone && failed == 0 && canceled == 0 && undoBatches.Count == 0 && openOutputs.Count == 0)
        {
            var timer = new System.Windows.Forms.Timer { Interval = 1500 };
            timer.Tick += (_, _) => { timer.Dispose(); if (!IsDisposed && _phase == Phase.Done) Close(); };
            timer.Start();
        }
    }

    /// <summary>Undoes the run this notice reports, after the same kind of confirm the
    /// Backups window asks for a delete. The restore is BackupStore's own — the path the
    /// Backups window and the CLI share — and its report lines replace the done text.
    /// The Undo button goes away with them: a batch restores once from here.</summary>
    void UndoLastRun(List<BackupBatch> batches)
    {
        var live = batches.Where(UndoNotice.CanUndo).ToList();
        if (live.Count == 0) return;
        var undo = new TaskDialogButton(Loc.T("button.undo", "&Undo"));
        var page = new TaskDialogPage
        {
            Caption = "CtxDrop",
            Heading = Loc.T("done.undoHeading", "Undo this run?"),
            Text = Loc.F("done.undoText", "{0} · {1} in, {2} out\n\nThe original files go back as they were. The files this run made are removed.",
                live[0].ActionTitle, live.Sum(b => b.Inputs.Count), live.Sum(b => b.Outputs.Count)),
            Icon = TaskDialogIcon.Warning,
            Buttons = { undo, TaskDialogButton.Cancel },
        };
        if (!ShowTask(page, out var clicked) || clicked != undo) return;

        var lines = new List<string>();
        try
        {
            foreach (var batch in live) lines.AddRange(BackupStore.Restore(batch));
        }
        catch (Exception ex)
        {
            Log.Error("Undo from the done notice failed", ex);
            _sub.Text = ex.Message; // the button stays, so the user can retry or use the Backups window
            return;
        }
        _title.Text = Loc.T("done.undone", "Undone");
        _sub.Text = string.Join("  ·  ", lines);
        SetFooter(Loc.T("footer.escClose", "Esc to close"), (Loc.T("button.close", "Close"), Close));
        _list.Invalidate();
        Relayout();
    }

    List<string> Outputs() => _jobs.SelectMany(j => j.Result?.Outputs ?? []).ToList();

    /// <summary>Adds the Open outputs button to the done footer, after SetFooter has
    /// placed the plain buttons. The button is a split button: a narrow arrow section
    /// at its right edge opens a menu with the pinned programs, an Open With item for
    /// a one-file run, and the items that pin or unpin a program.</summary>
    void AddOpenOutputsButton(List<string> openOutputs)
    {
        // The footer flows right to left, so the arrow goes in first and lands at
        // the main button's right edge. Its tab stop still follows the main button.
        Button arrow = null!;
        arrow = Theme.MakeButton("▾", _fSmall ?? Font, (_, _) => ShowOpenMenu(arrow, openOutputs));
        arrow.TabIndex = _buttons.Controls.Count + 1;
        arrow.AccessibleName = Loc.T("menu.openWith", "Open &with…").Replace("&", "");
        _buttons.Controls.Add(arrow);
        var main = Theme.MakeButton(Loc.T("button.openOutputs", "&Open outputs"), _fSmall ?? Font, (_, _) => OpenOutputs());
        main.TabIndex = _buttons.Controls.Count - 1;
        _buttons.Controls.Add(main);
        if (_fSmall != null) StyleFooterButtons();
        // Join the two sections: no gap on the sides that face each other, and the
        // arrow keeps only the room its glyph needs.
        main.Margin = new Padding(main.Margin.Left, main.Margin.Top, 0, main.Margin.Bottom);
        arrow.Margin = new Padding(0, arrow.Margin.Top, arrow.Margin.Right, arrow.Margin.Bottom);
        arrow.Padding = new Padding(S(2), 0, S(2), 0);
    }

    void ShowOpenMenu(Control anchor, List<string> outputs)
    {
        var menu = new ContextMenuStrip { Renderer = new ThemedMenuRenderer() };
        var pins = ProgramPins.Clean(_settings.PinnedPrograms);
        foreach (var pin in pins)
        {
            var p = pin;
            // A pin name is user data: a doubled & shows as text, not a mnemonic.
            menu.Items.Add(p.Name.Replace("&", "&&"), null, (_, _) => OpenInProgram(p, outputs));
        }
        // Open With keeps its single-file rule: it is offered only for a one-file run.
        var openWith = OpenOutputsNotice.OpenWithTarget(outputs);
        if (openWith != null)
        {
            if (menu.Items.Count > 0) menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Loc.T("menu.openWith", "Open &with…"), null, (_, _) => ShellOps.OpenWith(openWith));
        }
        if (menu.Items.Count > 0) menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Loc.T("menu.pinProgram", "Pin a &program…"), null, (_, _) => PinProgram());
        if (pins.Count > 0)
        {
            var remove = new ToolStripMenuItem(Loc.T("menu.removePin", "&Remove a pin"));
            foreach (var pin in pins)
            {
                var p = pin;
                remove.DropDownItems.Add(p.Name.Replace("&", "&&"), null, (_, _) => RemovePin(p));
            }
            menu.Items.Add(remove);
        }
        _modal = true;
        menu.Closed += (_, _) => { _modal = false; BeginInvoke(menu.Dispose); };
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    void OpenInProgram(PinnedProgram pin, List<string> outputs)
    {
        var args = ProgramPins.ArgsFor(outputs);
        if (args.Count == 0) return;
        try { ShellOps.StartProgram(pin.Exe, args); }
        catch (Exception ex)
        {
            Log.Error("Opening a pinned program failed", ex);
            _sub.Text = ex.Message;
        }
    }

    void PinProgram()
    {
        using var dlg = new OpenFileDialog
        {
            Title = Loc.T("menu.pinProgram", "Pin a &program…").Replace("&", "").TrimEnd('…'),
            Filter = "Programs (*.exe)|*.exe",
            CheckFileExists = true,
        };
        DialogResult result;
        _modal = true;
        try { result = dlg.ShowDialog(this); }
        finally { _modal = false; }
        if (result != DialogResult.OK) return;

        var pins = ProgramPins.Clean(_settings.PinnedPrograms);
        switch (ProgramPins.TryAdd(pins, dlg.FileName))
        {
            case ProgramPins.AddResult.Added: SavePins(pins); break;
            case ProgramPins.AddResult.NotExe: _sub.Text = Loc.T("done.pinNotExe", "That file is not a program. Pick an .exe file."); break;
            case ProgramPins.AddResult.Duplicate: _sub.Text = Loc.T("done.pinDuplicate", "That program is already pinned."); break;
            case ProgramPins.AddResult.Full: _sub.Text = Loc.F("done.pinFull", "The pin list is full ({0}). Remove a pin first.", ProgramPins.MaxPins); break;
        }
    }

    void RemovePin(PinnedProgram pin)
    {
        var pins = ProgramPins.Clean(_settings.PinnedPrograms);
        pins.RemoveAll(p => string.Equals(p.Exe, pin.Exe, StringComparison.OrdinalIgnoreCase));
        SavePins(pins);
    }

    void SavePins(List<PinnedProgram> pins)
    {
        _settings.PinnedPrograms = pins;
        if (SettingsStore.Update(s => s.PinnedPrograms = pins) is { } why) _sub.Text = why;
    }

    void OpenOutputs()
    {
        var target = OpenOutputsNotice.TargetFor(
            OpenOutputsNotice.OutputsForRun(_jobs.Select(j => j.Result).OfType<JobResult>()));
        if (target is null) return;
        if (target.Kind == OpenOutputsNotice.TargetKind.RevealFile) ShellOps.Reveal(target.Path);
        else ShellOps.OpenFolder(target.Path);
    }

    void CopyOutputs()
    {
        var outputs = Outputs();
        if (outputs.Count == 0) return;
        ShellOps.CopyText(string.Join(Environment.NewLine, outputs));
        _sub.Text = Loc.N("done.copiedPaths", outputs.Count, "Copied {0} path", "Copied {0} paths");
    }

    bool RequestCancel()
    {
        if (_phase != Phase.Running || _cts is null) return true;
        int active = _jobs.Count(j => !j.Finished);
        var page = new TaskDialogPage
        {
            Caption = "CtxDrop",
            Heading = Loc.N("stop.heading", active, "Stop {0} job?", "Stop {0} jobs?"),
            Text = Loc.T("stop.text", "Unfinished output files are deleted. Files already finished are kept."),
            Buttons = { new TaskDialogButton(Loc.T("button.stop", "Stop")) { Tag = true }, TaskDialogButton.Cancel },
            Icon = TaskDialogIcon.Warning,
            AllowCancel = true,
        };
        if (!ShowTask(page, out var clicked) || clicked.Tag is not true) return false;
        _cts.Cancel();
        _sub.Text = Loc.T("run.stopping", "Stopping…");
        return true;
    }

    // ── FFmpeg, settings, errors ─────────────────────────────────────────────────

    bool PromptForFfmpeg()
    {
        string? path;
        _modal = true;
        try { path = FfmpegSetup.Prompt(this); }
        finally { _modal = false; }
        Activate();
        if (path is null) return false;

        if (!string.Equals(path, FfmpegInstaller.ExePath(), StringComparison.OrdinalIgnoreCase)) _settings.FfmpegPath = path;
        _tools = _tools with { Ffmpeg = path };
        RebuildRows();
        return true;
    }

    /// <summary>LibreOffice is too big to fetch for the user: say what it's for and where to get it.</summary>
    void ExplainOffice()
    {
        var open = new TaskDialogButton(Loc.T("office.open", "Open download page"));
        var copy = new TaskDialogButton(Loc.T("office.copy", "Copy winget command"));
        var page = new TaskDialogPage
        {
            Caption = "CtxDrop",
            Heading = Loc.T("office.heading", "Document conversions need LibreOffice"),
            Text = Loc.F("office.text", "LibreOffice is a free office suite. CtxDrop uses it in the background to convert Word, Excel, PowerPoint and OpenDocument files. Install it, then try again.\n\nOr in a terminal: {0}",
                "winget install " + OfficeLocator.WingetId),
            Icon = TaskDialogIcon.Information,
            Buttons = { open, copy, TaskDialogButton.Close },
        };
        if (!ShowTask(page, out var clicked)) return;
        if (clicked == open) ShellOps.OpenUrl(OfficeLocator.DownloadUrl);
        else if (clicked == copy) ShellOps.CopyText("winget install " + OfficeLocator.WingetId);
    }

    /// <summary>The settings window. The menu stays open behind it, like it does
    /// for the Manage window.</summary>
    void OpenSettings()
    {
        _modal = true;
        try { _host.OpenSettingsWindow(this); }
        finally { _modal = false; }
        if (!IsDisposed) Activate();
    }

    /// <summary>The Manage window: chains, watches and history in one place. A
    /// chain save can add, rename or remove the very rows this menu shows, so
    /// when the chains page saved, the settings, the registry and the rows are
    /// all reloaded before the menu continues.</summary>
    void OpenManage()
    {
        using var dlg = new ManageForm(_host, ManagePage.Chains);
        _modal = true;
        try { dlg.ShowDialog(this); }
        finally { _modal = false; }
        if (IsDisposed) return;
        Activate();
        if (dlg.ChainsChanged)
        {
            var (s, _) = SettingsStore.Load();
            _settings = s;
            _actions = ActionRegistry.Create(_settings);
            var known = _actions.Select(a => a.Id).ToHashSet();
            _settings.PinnedActions = ActionLists.Prune(_settings.PinnedActions, known);
            _settings.RecentActions = ActionLists.Prune(_settings.RecentActions, known, ActionLists.MaxRecent);
            RebuildRows();
        }
        // A retry from the Recent runs page opens as a menu of its own, now that
        // the modal Manage window is out of its way.
        if (dlg.RetrySeed is { } seed) _host.OpenMenu(seed.Paths, null, resumeRun: seed, autoResume: true);
        else if (!dlg.ChainsChanged) _filter.Focus();
    }

    void ShowError(string heading, string text)
    {
        var page = new TaskDialogPage { Caption = "CtxDrop", Heading = heading, Text = text, Icon = TaskDialogIcon.Error, Buttons = { TaskDialogButton.OK } };
        ShowTask(page, out _);
    }

    bool ShowTask(TaskDialogPage page, out TaskDialogButton clicked)
    {
        _modal = true;
        try { clicked = TaskDialog.ShowDialog(this, page); return true; }
        finally { _modal = false; }
    }

    void ShowJobDetails(JobRow job)
    {
        if (job.Result is not { } r) return;
        if (r.Status == JobStatus.Failed)
        {
            var copy = new TaskDialogButton(Loc.T("button.copyError", "Copy error"));
            var page = new TaskDialogPage
            {
                Caption = "CtxDrop", Heading = Loc.F("error.jobFailed", "{0} failed", job.Name), Text = r.Message,
                Icon = TaskDialogIcon.Error, Buttons = { copy, TaskDialogButton.Close },
            };
            if (ShowTask(page, out var clicked) && clicked == copy) ShellOps.CopyText($"{job.Name}: {r.Message}");
        }
        else if (r.Outputs.Count > 0) ShellOps.Reveal(r.Outputs[0]);
    }

    // ── Window behavior ──────────────────────────────────────────────────────────

    protected override void OnActivated(EventArgs e) { base.OnActivated(e); _activatedOnce = true; }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (_modal || !_activatedOnce || !_settings.CloseOnFocusLoss) return;
        if (_phase is Phase.Menu or Phase.Done)
            BeginInvoke(() => { if (!_modal && !IsDisposed && !ContainsFocus && Form.ActiveForm != this) Close(); });
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_phase == Phase.Running && e.CloseReason != CloseReason.WindowsShutDown)
        {
            e.Cancel = true;
            if (RequestCancel()) _closeWhenStopped = true;
            else e.Cancel = true;
            return;
        }
        if (_phase == Phase.Running) _cts?.Cancel();
        base.OnFormClosing(e);
    }

    /// <summary>For Exit from the drop target: stop work (asking first) and close.</summary>
    public void CloseForExit()
    {
        if (_phase == Phase.Running) { if (RequestCancel()) _closeWhenStopped = true; return; }
        Close();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_modal) return base.ProcessCmdKey(ref msg, keyData);
        switch (_phase)
        {
            case Phase.Menu:
                switch (keyData)
                {
                    case Keys.Up: MoveSelection(-1); return true;
                    case Keys.Down: MoveSelection(1); return true;
                    case Keys.PageUp: MoveSelection(-6); return true;
                    case Keys.PageDown: MoveSelection(6); return true;
                    case Keys.Enter:
                        if (_list.SelectedItem is Row r) Execute(r);
                        return true;
                    case Keys.Escape:
                        if (_filter.TextLength > 0) _filter.Clear();
                        else if (!_startView) { _startView = true; RebuildRows(); }
                        else Close();
                        return true;
                }
                if (_filter.TextLength == 0 && ShortcutDigit(keyData) is int n)
                {
                    var row = _list.Items.OfType<Row>().FirstOrDefault(x => x.Shortcut == n);
                    if (row != null) Execute(row);
                    return true;
                }
                break;
            case Phase.Running:
                if (keyData == Keys.Escape) { RequestCancel(); return true; }
                break;
            case Phase.Sample:
                // Esc stops after the sample, like the Stop here button; Enter is
                // left to the focused footer button.
                if (keyData == Keys.Escape) { StopSample(); return true; }
                break;
            case Phase.Done:
            case Phase.Loading:
                switch (keyData)
                {
                    case Keys.Escape or Keys.Enter: Close(); return true;
                    case Keys.O when _phase == Phase.Done: OpenOutputs(); return true;
                    case Keys.C when _phase == Phase.Done: CopyOutputs(); return true;
                }
                break;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    static int? ShortcutDigit(Keys k) => k switch
    {
        >= Keys.D1 and <= Keys.D9 => k - Keys.D0,
        >= Keys.NumPad1 and <= Keys.NumPad9 => k - Keys.NumPad0,
        _ => null,
    };

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Relayout();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Padding.All > 0)
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cts?.Dispose();
            _playTimer.Dispose();
            _player?.Dispose();
            _samplePic.Image?.Dispose();
            _tip.Dispose();
            _fTitle?.Dispose(); _fBody?.Dispose(); _fSmall?.Dispose(); _fSmallBold?.Dispose();
        }
        base.Dispose(disposing);
    }

    // ── Layout & list ────────────────────────────────────────────────────────────

    void SetFooter(string hint, params (string Text, Action OnClick)[] buttons)
    {
        _hint.Text = hint;
        foreach (Control c in _buttons.Controls) c.Dispose();
        _buttons.Controls.Clear();
        foreach (var (text, onClick) in buttons)
        {
            var b = Theme.MakeButton(text, _fSmall ?? Font, (_, _) => onClick());
            b.TabIndex = _buttons.Controls.Count; // Tab visits the footer buttons in reading order
            _buttons.Controls.Add(b);
        }
        if (_fSmall != null) StyleFooterButtons();
    }

    void StyleFooterButtons()
    {
        foreach (Control c in _buttons.Controls)
        {
            c.Font = _fSmall;
            c.Margin = new Padding(S(4), S(6), S(4), S(6));
            c.Padding = new Padding(S(6), 0, S(6), 0);
        }
    }

    void EnsureFonts()
    {
        if (_fontDpi == DeviceDpi && _fBody != null) return;
        _fontDpi = DeviceDpi;
        _fTitle?.Dispose(); _fBody?.Dispose(); _fSmall?.Dispose(); _fSmallBold?.Dispose();
        _fTitle = new Font("Segoe UI Semibold", S(16), GraphicsUnit.Pixel);
        _fBody = new Font("Segoe UI", S(14), GraphicsUnit.Pixel);
        _fSmall = new Font("Segoe UI", S(12), GraphicsUnit.Pixel);
        _fSmallBold = new Font("Segoe UI Semibold", S(11), GraphicsUnit.Pixel);
        _title.Font = _fTitle;
        _sub.Font = _fSmall;
        _filter.Font = _fBody;
        _hint.Font = _fSmall;
        _list.Font = _fBody;
        _sampleFacts.Font = _fBody;
        _playBtn.Font = _fSmall;
        _openBtn.Font = _fSmall;
        _playBtn.Margin = _openBtn.Margin = new Padding(S(4), S(4), S(4), S(4));
        _playBtn.Padding = _openBtn.Padding = new Padding(S(6), 0, S(6), 0);
        StyleFooterButtons();
        SetListItems(_list.Items.Cast<object>().ToList()); // re-measure row heights
    }

    void Relayout()
    {
        EnsureFonts();
        int w = S(440);
        bool showFilter = _phase == Phase.Menu && _items.Count > 0;
        _filterWrap.Visible = showFilter;
        int headerH = showFilter ? S(100) : S(64);
        _header.Height = headerH;
        _title.SetBounds(S(16), S(12), w - S(32), S(24));
        _sub.SetBounds(S(16), S(37), w - S(32), S(20));
        _filterWrap.SetBounds(S(12), S(64), w - S(24), S(30));
        _filter.SetBounds(S(10), (S(30) - _filter.PreferredHeight) / 2, _filterWrap.Width - S(20), _filter.PreferredHeight);
        _bar.Height = S(3);
        _footer.Height = S(42);
        _hint.Padding = new Padding(S(14), 0, 0, 0);

        int listH = S(6);
        foreach (var item in _list.Items) listH += RowHeight(item);
        // The sample step swaps the list for its panel at a fixed content height.
        _list.Visible = _phase != Phase.Sample;
        _samplePanel.Visible = _phase == Phase.Sample;
        _sampleFacts.Height = S(42);
        _sampleFacts.Padding = new Padding(S(14), S(6), S(14), S(4));
        _sampleBar.Padding = new Padding(S(10), S(2), S(10), S(2));
        int contentH = _phase == Phase.Sample ? S(300) : listH;
        var area = Screen.FromPoint(_anchor?.Location ?? _launchCursor).WorkingArea;
        int chrome = headerH + (_bar.Visible ? _bar.Height : 0) + _footer.Height + Padding.Vertical;
        int maxH = Math.Min(S(640), (int)(area.Height * 0.85));
        ClientSize = new Size(w + Padding.Horizontal, Math.Clamp(chrome + contentH, chrome + S(44), Math.Max(maxH, chrome + S(44))));
        PlaceWindow();
        Invalidate();
    }

    void SetListItems(IEnumerable<object> items)
    {
        var selected = _list.SelectedItem;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var i in items) _list.Items.Add(i);
        if (selected != null && _list.Items.Contains(selected)) _list.SelectedItem = selected;
        _list.EndUpdate();
    }

    int RowHeight(object o) => o switch
    {
        Row { Header: not null } => S(30),
        Row => S(36),
        JobRow => S(58),
        _ => S(30),
    };

    void Select(int index)
    {
        bool changed = _list.SelectedIndex != index;
        _lastSel = index;
        _list.SelectedIndex = index;
        // The arrows move the selection while the focus stays in the search box, so a screen reader would
        // hear nothing: say the row's text (the same text Row.ToString gives the list) as it changes.
        if (changed && index >= 0 && index < _list.Items.Count && !_list.Focused && _filter.IsHandleCreated)
            _filter.AccessibilityObject.RaiseAutomationNotification(System.Windows.Forms.Automation.AutomationNotificationKind.Other,
                System.Windows.Forms.Automation.AutomationNotificationProcessing.MostRecent, _list.Items[index].ToString() ?? "");
    }

    void MoveSelection(int delta)
    {
        int count = _list.Items.Count;
        if (count == 0) return;
        int i = _list.SelectedIndex < 0 ? (delta > 0 ? -1 : count) : _list.SelectedIndex;
        int step = Math.Sign(delta), remaining = Math.Abs(delta), target = -1;
        while (remaining > 0)
        {
            i += step;
            if (i < 0 || i >= count) break;
            if (_list.Items[i] is Row { Selectable: true }) { target = i; remaining--; }
        }
        if (target >= 0) Select(target);
    }

    void KeepSelectionOnActions()
    {
        if (_phase != Phase.Menu) return;
        int i = _list.SelectedIndex;
        if (i >= 0 && _list.Items[i] is Row { Selectable: true }) { _lastSel = i; return; }
        if (_lastSel >= 0 && _lastSel < _list.Items.Count && _list.Items[_lastSel] is Row { Selectable: true })
            _list.SelectedIndex = _lastSel;
        else if (i >= 0) _list.ClearSelected();
    }

    void ListMouseMove(object? sender, MouseEventArgs e)
    {
        if (_phase != Phase.Menu) { _list.Cursor = _phase == Phase.Done ? Cursors.Hand : Cursors.Default; return; }
        int i = _list.IndexFromPoint(e.Location);
        bool selectable = i >= 0 && _list.Items[i] is Row { Selectable: true };
        _list.Cursor = selectable ? Cursors.Hand : Cursors.Default;
        if (selectable && i != _list.SelectedIndex) Select(i);
    }

    void ListMouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        int i = _list.IndexFromPoint(e.Location);
        if (i < 0 || !_list.GetItemRectangle(i).Contains(e.Location)) return;
        switch (_list.Items[i])
        {
            case Row { Selectable: true } r when _phase == Phase.Menu: Execute(r); break;
            case JobRow j when _phase == Phase.Done: ShowJobDetails(j); break;
        }
    }

    /// <summary>Right-click an action: pin/unpin, hide/unhide, show hidden actions.</summary>
    void ListMouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Right || _phase != Phase.Menu) return;
        int i = _list.IndexFromPoint(e.Location);
        var row = i >= 0 && _list.GetItemRectangle(i).Contains(e.Location) ? _list.Items[i] as Row : null;
        var menu = new ContextMenuStrip { Renderer = new ThemedMenuRenderer() };
        if (row?.Action is { } a)
        {
            var id = a.Id;
            bool pinned = _settings.PinnedActions.Contains(id), hidden = _settings.HiddenActions.Contains(id);
            menu.Items.Add(pinned ? Loc.T("menu.removeFavorite", "&Remove from favorites") : Loc.T("menu.addFavorite", "&Add to favorites"), null, (_, _) =>
                ChangeLists(s => { s.PinnedActions.Remove(id); if (!pinned) s.PinnedActions.Add(id); }));
            menu.Items.Add(hidden ? Loc.T("menu.unhide", "Show in &menu again") : Loc.T("menu.hide", "&Hide this action"), null, (_, _) =>
                ChangeLists(s => { s.HiddenActions.Remove(id); if (!hidden) { s.HiddenActions.Add(id); s.PinnedActions.Remove(id); } }));
            menu.Items.Add(new ToolStripSeparator());
        }
        int hiddenCount = _settings.HiddenActions.Count;
        var show = new ToolStripMenuItem(Loc.F("menu.showHidden", "&Show hidden actions ({0})", hiddenCount), null, (_, _) => { _showHidden = !_showHidden; RebuildRows(); })
        {
            Checked = _showHidden, Enabled = hiddenCount > 0 || _showHidden,
        };
        menu.Items.Add(show);
        _modal = true;
        menu.Closed += (_, _) => { _modal = false; BeginInvoke(menu.Dispose); };
        menu.Show(_list, e.Location);
    }

    void ChangeLists(Action<Settings> change)
    {
        change(_settings);
        Remember(change);
        RebuildRows();
    }

    /// <summary>
    /// Saves a change made in the menu. If it can't be saved, the reason shows as the menu's warning row (a dialog
    /// would take focus and close the menu); a config.json with errors already shows one.
    /// </summary>
    void Remember(Action<Settings> change)
    {
        if (SettingsStore.Update(change) is { } why) _settingsWarning ??= why;
    }

    void InvalidateJob(JobRow job)
    {
        if (job.Index < _list.Items.Count && ReferenceEquals(_list.Items[job.Index], job))
            _list.Invalidate(_list.GetItemRectangle(job.Index));
    }

    const TextFormatFlags OneLine = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;

    void DrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _list.Items.Count) return;
        var g = e.Graphics;
        var r = e.Bounds;
        using (var bg = new SolidBrush(Theme.Bg)) g.FillRectangle(bg, r);
        bool selected = (e.State & DrawItemState.Selected) != 0;
        int pad = S(16);

        switch (_list.Items[e.Index])
        {
            case Row { Header: { } header } row:
            {
                var text = header.ToUpperInvariant() + (row.Count > 0 ? $"  ·  {row.Count}" : "");
                var rect = new Rectangle(r.X + pad, r.Y + S(8), r.Width - pad * 2, r.Height - S(8));
                TextRenderer.DrawText(g, text, _fSmallBold, rect, Theme.SubText, OneLine);
                break;
            }
            case Row { Info: { } info } row:
            {
                var rect = new Rectangle(r.X + pad, r.Y, r.Width - pad * 2, r.Height);
                TextRenderer.DrawText(g, (row.Warn ? "⚠  " : "") + info, _fSmall, rect, row.Warn ? Theme.Warning : Theme.SubText, OneLine);
                break;
            }
            case Row row:
            {
                var inner = Rectangle.Inflate(r, -S(6), -S(1));
                if (selected) Theme.FillRounded(g, inner, Theme.Selection, S(6));
                var textColor = row.FfmpegMissing || row.OfficeMissing || row.Hidden ? Theme.SubText : Theme.Text;

                if (row.Shortcut > 0)
                {
                    var badge = new Rectangle(r.X + pad - S(2), r.Y + (r.Height - S(20)) / 2, S(20), S(20));
                    Theme.FillRounded(g, badge, selected ? Theme.Blend(Theme.Selection, Theme.Text, 0.12) : Theme.Surface, S(4));
                    TextRenderer.DrawText(g, row.Shortcut.ToString(CultureInfo.InvariantCulture), _fSmall, badge, Theme.SubText,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }

                string tag = RowTag(row);
                int tagW = tag.Length > 0 ? TextRenderer.MeasureText(g, tag, _fSmall, Size.Empty, TextFormatFlags.NoPadding).Width + S(8) : 0;
                int x = r.X + pad + S(28);
                int right = r.Right - pad - tagW;

                var titleSize = TextRenderer.MeasureText(g, row.Title, _fBody, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                var titleRect = new Rectangle(x, r.Y, Math.Min(titleSize.Width + S(2), right - x), r.Height);
                TextRenderer.DrawText(g, row.Title, _fBody, titleRect, textColor, OneLine | TextFormatFlags.NoPadding);

                if (row.Action != null && Loc.ActionDetail(row.Action) is { } detail && titleRect.Right + S(12) < right)
                {
                    var detailRect = new Rectangle(titleRect.Right + S(10), r.Y, right - titleRect.Right - S(10), r.Height);
                    TextRenderer.DrawText(g, detail, _fSmall, detailRect, Theme.SubText, OneLine | TextFormatFlags.NoPadding);
                }
                if (tag.Length > 0)
                {
                    var tagRect = new Rectangle(r.Right - pad - tagW, r.Y, tagW, r.Height);
                    TextRenderer.DrawText(g, tag, _fSmall, tagRect, row.FfmpegMissing || row.OfficeMissing ? Theme.Warning : Theme.SubText,
                        OneLine | TextFormatFlags.Right | TextFormatFlags.NoPadding);
                }
                break;
            }
            case JobRow job:
                DrawJob(g, r, job, pad);
                break;
        }
    }

    void DrawJob(Graphics g, Rectangle r, JobRow job, int pad)
    {
        var status = StatusText(job);
        var statusColor = job.Status switch
        {
            JobStatus.Done => Theme.Success,
            JobStatus.Failed => Theme.Danger,
            _ => Theme.SubText,
        };
        int statusW = S(70);
        var top = new Rectangle(r.X + pad, r.Y + S(5), r.Width - pad * 2 - statusW, S(22));
        TextRenderer.DrawText(g, job.Name, _fBody, top, Theme.Text, OneLine | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, status, _fSmall, new Rectangle(r.Right - pad - statusW, top.Y, statusW, top.Height), statusColor,
            OneLine | TextFormatFlags.Right | TextFormatFlags.NoPadding);

        var lower = new Rectangle(r.X + pad, r.Y + S(27), r.Width - pad * 2, S(13));
        if (job.Status == JobStatus.Running)
        {
            if (job.BatchTotal > 1 && job.CurrentItem is { } current)
                TextRenderer.DrawText(g, current, _fSmall, lower, Theme.SubText, OneLine | TextFormatFlags.NoPadding);
            var track = new Rectangle(lower.X, r.Y + S(45), lower.Width, S(4));
            Theme.FillRounded(g, track, Theme.Surface, S(2));
            var fill = track with { Width = Math.Max(S(4), (int)(track.Width * job.Value)) };
            Theme.FillRounded(g, fill, Theme.Accent, S(2));
        }
        else if (ResultText(job) is { } text)
        {
            TextRenderer.DrawText(g, text, _fSmall, lower, job.Result!.Status == JobStatus.Failed ? Theme.Danger : Theme.SubText, OneLine | TextFormatFlags.NoPadding);
        }
    }
}
