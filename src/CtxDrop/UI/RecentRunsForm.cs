namespace CtxDrop.UI;

/// <summary>
/// The recent runs, read from the run journal: every run through the job pipeline
/// recorded what it did to each file, as each job finished. A picked run can open
/// the folder its outputs went to, and its failed files can run again with the
/// same action and the same parameters. This page is history only — undo lives
/// on the Undo backups page and is not touched here.
/// </summary>
internal sealed class RecentRunsForm : Form
{
    readonly ListBox _list = new() { Dock = DockStyle.Top, Height = 190 };
    readonly TextBox _report = new()
    {
        Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
        ScrollBars = ScrollBars.Vertical, WordWrap = true,
    };
    readonly Button _open = new() { AutoSize = true };
    readonly Button _retry = new() { AutoSize = true };
    List<RunRecord> _runs = [];

    /// <summary>True when hosted as a page of the Manage window: Close asks the
    /// host to hide the page (<see cref="Finished"/>) instead of closing a dialog.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool Embedded { get; set; }

    /// <summary>Raised when the page is done and wants to give the window back
    /// (embedded mode only; a dialog just closes).</summary>
    internal event Action? Finished;

    /// <summary>Raised with a ready-made pending run when the user asks to retry a
    /// run's failed files. The Manage window closes; its caller opens the run.</summary>
    internal event Action<PendingRun>? RetryRequested;

    public RecentRunsForm()
    {
        Text = Loc.T("manage.recent", "Recent runs");
        Icon = Theme.AppIcon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(580, 430);
        Font = SystemFonts.MessageBoxFont;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Padding = new Padding(14);

        _list.BackColor = Theme.Bg;
        _list.ForeColor = Theme.Text;
        _list.AccessibleName = Loc.T("recent.listName", "Recent runs list");
        _list.TabIndex = 1;
        _list.SelectedIndexChanged += (_, _) => UpdateDetail();
        _list.DoubleClick += (_, _) => { if (_open.Enabled) OpenOutputs(); };
        _report.BackColor = Theme.Bg;
        _report.ForeColor = Theme.Text;
        _report.AccessibleName = Loc.T("recent.reportName", "Run details");
        _report.TabIndex = 3;

        _open.Text = Loc.T("recent.open", "&Open outputs");
        _open.Tag = "primary"; // the window's main action wears the accent
        _open.TabIndex = 0;
        _open.Click += (_, _) => OpenOutputs();
        _retry.Text = Loc.T("recent.retry", "&Retry failed files");
        _retry.TabIndex = 1;
        _retry.Click += (_, _) => RetryFailed();
        var close = new Button { Text = Loc.T("recent.close", "&Close"), AutoSize = true, DialogResult = DialogResult.Cancel, TabIndex = 2 };
        close.Click += (_, _) => { if (Embedded) Finished?.Invoke(); };
        CancelButton = close;

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true, Padding = new Padding(0, 8, 0, 0), TabIndex = 2,
        };
        buttons.Controls.Add(close);
        buttons.Controls.Add(_retry);
        buttons.Controls.Add(_open);

        Controls.Add(_report);
        Controls.Add(buttons);
        Controls.Add(_list);

        // One painter for the whole tree, and the list draws its own rows, the
        // same as every other Manage page.
        Theme.PaintTree(this);
        Theme.OwnerDrawList(_list);

        Reload();
    }

    void Reload()
    {
        _runs = [.. RunHistory.Load()];
        _list.Items.Clear();
        foreach (var r in _runs) _list.Items.Add(Line(r));
        if (_runs.Count > 0) _list.SelectedIndex = 0;
        UpdateDetail();
    }

    void UpdateDetail()
    {
        var run = Selected;
        _open.Enabled = run is not null && OutputsFolder(run) is not null;
        _retry.Enabled = run is not null && !run.RequiresPrivateInput && run.Files.Any(f => f.State == RunFileState.Failed);
        _report.Text = run is null
            ? Loc.T("recent.empty", "There are no runs. This list shows each run that completes.")
            : Detail(run);
    }

    RunRecord? Selected => _list.SelectedIndex >= 0 && _list.SelectedIndex < _runs.Count
        ? _runs[_list.SelectedIndex] : null;

    static string Line(RunRecord run) => Loc.F("recent.line", "{0} · {1} · {2}",
        run.StartedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture),
        run.ActionTitle, Outcome(run));

    static string Outcome(RunRecord run)
    {
        int done = run.Files.Count(f => f.State == RunFileState.Done);
        int failed = run.Files.Count(f => f.State == RunFileState.Failed);
        int uncertain = run.Files.Count(f => f.State == RunFileState.Uncertain);
        var parts = new List<string>();
        if (done > 0) parts.Add(Loc.N("done.ok", done, "{0} done", "{0} done"));
        if (failed > 0) parts.Add(Loc.N("done.failed", failed, "{0} failed", "{0} failed"));
        if (uncertain > 0) parts.Add(Loc.N("recent.unfinished", uncertain, "{0} not finished", "{0} not finished"));
        return string.Join(" · ", parts);
    }

    static string Detail(RunRecord run)
    {
        var lines = new List<string> { Line(run) };
        if (run.RequiresPrivateInput) lines.Add(Loc.T("param.privateNotice", "Private inputs are used for this run only. They are not saved in presets or a resume queue."));
        if (!string.IsNullOrWhiteSpace(run.OutputDir))
            lines.Add(Loc.F("recent.outputsTo", "Outputs: {0}", run.OutputDir));
        lines.Add("");
        foreach (var f in run.Files)
        {
            var state = f.State switch
            {
                RunFileState.Done => Loc.T("recent.stateDone", "Done"),
                RunFileState.Failed => Loc.T("recent.stateFailed", "Failed"),
                _ => Loc.T("recent.stateUncertain", "Not finished"),
            };
            var line = Loc.F("recent.fileLine", "{0} · {1}", Path.GetFileName(f.InputPath), state);
            if (f.Outputs.Count > 0)
                line += " → " + string.Join(", ", f.Outputs.Select(Path.GetFileName));
            lines.Add(line);
        }
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>Where Open outputs goes: the run's own output folder when it has
    /// one and it is still there, else the folder of the first output it left.</summary>
    static string? OutputsFolder(RunRecord run)
    {
        if (!string.IsNullOrWhiteSpace(run.OutputDir) && Directory.Exists(run.OutputDir))
            return run.OutputDir;
        var first = run.Files.SelectMany(f => f.Outputs).FirstOrDefault();
        var dir = first is null ? null : Path.GetDirectoryName(first);
        return dir is not null && Directory.Exists(dir) ? dir : null;
    }

    void OpenOutputs()
    {
        if (Selected is { } run && OutputsFolder(run) is { } dir) ShellOps.OpenFolder(dir);
    }

    void RetryFailed()
    {
        if (Selected is not { } run) return;
        if (run.RequiresPrivateInput) return;
        var failed = run.Files.Where(f => f.State == RunFileState.Failed).Select(f => f.InputPath).ToList();
        if (failed.Count == 0) return;
        // A fresh pending run carries the retry: the same action, the same
        // parameters, only the files that failed. The resumed-run path runs it,
        // and the journal records it as its own run.
        var seed = new PendingRun
        {
            ActionId = run.ActionId,
            Paths = failed,
            Parameters = new Dictionary<string, string>(run.Parameters),
        };
        RetryRequested?.Invoke(seed);
    }
}
