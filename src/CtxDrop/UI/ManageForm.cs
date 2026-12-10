namespace CtxDrop.UI;

/// <summary>Which page the Manage window opens on.</summary>
internal enum ManagePage { Chains, Watches, History, Recent }

/// <summary>
/// One window for the four editors: chains, watch rules, run history
/// (the undo backups), and the recent runs. A tab strip at the top picks the page; the picked tab
/// wears the accent, like a selected row in a list. Each page is the editor
/// form itself, hosted in the panel under the tabs (top level off, no
/// border, docked to fill). The editors keep their own save flows — a save
/// still saves. What changes is the end: a page that finishes hides and gives
/// the tab strip the focus, so the user lands back in this window and picks
/// the next page, instead of the editor vanishing as a dialog. The whole
/// tree is painted from the palette by Theme.PaintTree.
/// </summary>
internal sealed class ManageForm : Form
{
    readonly AppHost _host;
    readonly PageTab _tabChains = new() { AutoSize = true, TabIndex = 0 };
    readonly PageTab _tabWatches = new() { AutoSize = true, TabIndex = 1 };
    readonly PageTab _tabHistory = new() { AutoSize = true, TabIndex = 2 };
    readonly PageTab _tabRecent = new() { AutoSize = true, TabIndex = 3 };

    /// <summary>
    /// A tab of the strip. Screen readers hear "tab" and whether it is the selected one; the accent color
    /// alone would only tell sighted users. Left and Right move between the tabs, as in a real tab strip.
    /// </summary>
    internal sealed class PageTab : Button
    {
        bool _selected;

        public PageTab() => AccessibleRole = AccessibleRole.PageTab;

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Selected
        {
            get => _selected;
            set
            {
                if (_selected == value) return;
                _selected = value;
                if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.StateChange, -1);
            }
        }

        protected override AccessibleObject CreateAccessibilityInstance() => new TabAccessible(this);

        protected override bool IsInputKey(Keys keyData) =>
            keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode is not (Keys.Left or Keys.Right) || Parent is null) return;
            var tabs = Parent.Controls.OfType<PageTab>().Where(t => t.Visible).ToList();
            int i = tabs.IndexOf(this);
            if (i < 0) return;
            var next = tabs[(i + (e.KeyCode == Keys.Right ? 1 : tabs.Count - 1)) % tabs.Count];
            next.Focus();
            next.PerformClick();
            e.Handled = true;
        }

        sealed class TabAccessible(PageTab tab) : ButtonBaseAccessibleObject(tab)
        {
            public override AccessibleRole Role => AccessibleRole.PageTab;
            public override AccessibleStates State =>
                (base.State | AccessibleStates.Selectable) | (tab.Selected ? AccessibleStates.Selected : AccessibleStates.None);
        }
    }
    readonly Panel _pageHost = new() { Dock = DockStyle.Fill };
    ChainsForm? _chainsPage;
    WatchForm? _watchPage;
    BackupsForm? _historyPage;
    RecentRunsForm? _recentPage;
    Form? _currentPage;
    ManagePage? _activePage;

    /// <summary>True when the chains page saved while this window was open.
    /// The picker reads it after the window closes and reloads its rows,
    /// because a save can add, rename or remove the chains it shows.</summary>
    public bool ChainsChanged { get; private set; }

    /// <summary>The pending run the Recent runs page asked to start (a retry of
    /// a run's failed files), set when this window closes for it. Whoever opened
    /// this window reads it after the close and opens the run.</summary>
    public PendingRun? RetrySeed { get; private set; }

    public ManageForm(AppHost host, ManagePage page)
    {
        _host = host;
        Text = Loc.T("manage.title", "Manage");
        Icon = Theme.AppIcon;
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(840, 680);
        // Small enough for a small or scaled screen (1024x600 at 150% shows
        // about 682x400 logical pixels): the pages shrink their lists to fit.
        MinimumSize = new Size(620, 380);
        Font = SystemFonts.MessageBoxFont;
        Padding = new Padding(14);

        _tabChains.Text = Loc.T("chains.title", "Chains");
        _tabWatches.Text = Loc.T("manage.watch", "Watch folders");
        _tabHistory.Text = Loc.T("backups.title", "Undo backups");
        _tabRecent.Text = Loc.T("manage.recent", "Recent runs");
        _tabChains.Click += (_, _) => ShowPage(ManagePage.Chains);
        _tabWatches.Click += (_, _) => ShowPage(ManagePage.Watches);
        _tabHistory.Click += (_, _) => ShowPage(ManagePage.History);
        _tabRecent.Click += (_, _) => ShowPage(ManagePage.Recent);
        var tabs = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, TabIndex = 0,
            Padding = new Padding(0, 0, 0, 8),
        };
        tabs.Controls.Add(_tabChains);
        tabs.Controls.Add(_tabWatches);
        tabs.Controls.Add(_tabHistory);
        tabs.Controls.Add(_tabRecent);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, TabIndex = 0 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(tabs, 0, 0);
        root.Controls.Add(_pageHost, 0, 1);
        Controls.Add(root);

        Theme.PaintTree(this);

        KeyPreview = true;
        ShowPage(page);
    }

    /// <summary>Pulls the window inside the working area once it has a real
    /// size and DPI: the default size spills off a small or scaled screen.
    /// The pages are docked, so they take the smaller size and their lists
    /// scroll; nothing on a page has a fixed place to lose.</summary>
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var area = Screen.FromRectangle(Bounds).WorkingArea;
        if (Width > area.Width || Height > area.Height)
            Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
        if (Right > area.Right) Left = Math.Max(area.Left, area.Right - Width);
        if (Bottom > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); }
    }

    void ShowPage(ManagePage page)
    {
        Form form = page switch
        {
            ManagePage.Chains => _chainsPage ??= CreateChainsPage(),
            ManagePage.Watches => _watchPage ??= CreateWatchPage(),
            ManagePage.Recent => _recentPage ??= CreateRecentPage(),
            _ => _historyPage ??= CreateHistoryPage(),
        };
        if (_currentPage is not null && _currentPage != form) _currentPage.Hide();
        _currentPage = form;
        _activePage = page;
        if (!form.Visible) form.Show();
        RefreshTabs();
    }

    /// <summary>The picked tab wears the accent, the rest wear the surface —
    /// the same rule the lists follow, so selection reads the same everywhere.</summary>
    void RefreshTabs()
    {
        foreach (var (button, page) in new[]
        {
            (_tabChains, ManagePage.Chains), (_tabWatches, ManagePage.Watches), (_tabHistory, ManagePage.History),
            (_tabRecent, ManagePage.Recent),
        })
        {
            bool active = _activePage == page;
            button.Selected = active;
            button.BackColor = active ? Theme.Accent : Theme.Surface;
            button.ForeColor = active ? Theme.OnAccentFor(Theme.CurrentPalette) : Theme.Text;
            button.FlatAppearance.BorderColor = active ? Theme.Accent : Theme.Border;
            button.FlatAppearance.MouseOverBackColor = active
                ? Theme.Blend(Theme.Accent, Theme.OnAccentFor(Theme.CurrentPalette), 0.15)
                : Theme.Hover;
        }
    }

    /// <summary>A page asked to finish: hide it and hand the focus back to the
    /// tab strip. The page keeps its state; picking its tab again shows it as
    /// it was.</summary>
    void HidePage(Form page)
    {
        page.Hide();
        if (_currentPage == page) _currentPage = null;
        var tab = page == _chainsPage ? _tabChains
            : page == _watchPage ? _tabWatches
            : page == _recentPage ? _tabRecent
            : _tabHistory;
        _activePage = null; // so picking the same tab again reopens its page
        RefreshTabs();
        tab.Focus();
    }

    T Embed<T>(T form) where T : Form
    {
        form.TopLevel = false;
        form.FormBorderStyle = FormBorderStyle.None;
        form.Dock = DockStyle.Fill;
        _pageHost.Controls.Add(form);
        return form;
    }

    ChainsForm CreateChainsPage()
    {
        var form = new ChainsForm { Embedded = true };
        form.Saved += () => ChainsChanged = true;
        form.Finished += () => HidePage(form);
        return Embed(form);
    }

    WatchForm CreateWatchPage()
    {
        var form = new WatchForm(_host) { Embedded = true };
        form.Finished += () => HidePage(form);
        return Embed(form);
    }

    BackupsForm CreateHistoryPage()
    {
        var (settings, _) = SettingsStore.Load();
        var form = new BackupsForm(settings) { Embedded = true };
        form.Finished += () => HidePage(form);
        return Embed(form);
    }

    RecentRunsForm CreateRecentPage()
    {
        var form = new RecentRunsForm { Embedded = true };
        form.Finished += () => HidePage(form);
        // A retry leaves this window: the run needs the menu, and the menu
        // cannot open over a modal dialog. The seed rides out on RetrySeed;
        // whoever opened this window starts the run once it has closed.
        form.RetryRequested += seed => { RetrySeed = seed; Close(); };
        return Embed(form);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        // Close the pages properly (not just dispose), so the watch page
        // unsubscribes from the watch services it listens to.
        foreach (var page in new Form?[] { _chainsPage, _watchPage, _historyPage, _recentPage })
            if (page is { IsDisposed: false }) page.Close();
        base.OnFormClosed(e);
    }
}
