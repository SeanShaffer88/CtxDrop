namespace CtxDrop.UI;

/// <summary>Which page the Manage window opens on.</summary>
internal enum ManagePage { Chains, Watches, History }

/// <summary>
/// One window for the three editors: chains, watch rules, and run history
/// (the undo backups). A list on the left picks the page; each page is the
/// editor form itself, hosted in the panel on the right (top level off, no
/// border, docked to fill). The editors keep their own save flows — a save
/// still saves. What changes is the end: a page that finishes hides and gives
/// the page list the focus, so the user lands back in this window and picks
/// the next page, instead of the editor vanishing as a dialog.
/// </summary>
internal sealed class ManageForm : Form
{
    readonly AppHost _host;
    readonly ListBox _pages = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    readonly Panel _pageHost = new() { Dock = DockStyle.Fill };
    ChainsForm? _chainsPage;
    WatchForm? _watchPage;
    BackupsForm? _historyPage;
    Form? _currentPage;

    /// <summary>True when the chains page saved while this window was open.
    /// The picker reads it after the window closes and reloads its rows,
    /// because a save can add, rename or remove the chains it shows.</summary>
    public bool ChainsChanged { get; private set; }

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
        MinimumSize = new Size(720, 660);
        Font = SystemFonts.MessageBoxFont;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Padding = new Padding(14);

        _pages.Items.AddRange([
            Loc.T("chains.title", "Chains"),
            Loc.T("watch.title", "Watch folder"),
            Loc.T("backups.title", "Undo backups"),
        ]);
        _pages.AccessibleName = Text;
        _pages.TabIndex = 0;
        _pages.SelectedIndexChanged += (_, _) =>
        {
            if (_pages.SelectedIndex >= 0) ShowPage((ManagePage)_pages.SelectedIndex);
        };

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, TabIndex = 0 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(_pages, 0, 0);
        root.Controls.Add(_pageHost, 1, 0);
        Controls.Add(root);

        KeyPreview = true;
        _pages.SelectedIndex = (int)page;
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
            _ => _historyPage ??= CreateHistoryPage(),
        };
        if (_currentPage is not null && _currentPage != form) _currentPage.Hide();
        _currentPage = form;
        if (!form.Visible) form.Show();
    }

    /// <summary>A page asked to finish: hide it and hand the focus back to the
    /// page list. The page keeps its state; picking it again shows it as it was.</summary>
    void HidePage(Form page)
    {
        page.Hide();
        if (_currentPage == page) _currentPage = null;
        _pages.SelectedIndex = -1; // so picking the same page again reopens it
        _pages.Focus();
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

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        // Close the pages properly (not just dispose), so the watch page
        // unsubscribes from the watch services it listens to.
        foreach (var page in new Form?[] { _chainsPage, _watchPage, _historyPage })
            if (page is { IsDisposed: false }) page.Close();
        base.OnFormClosed(e);
    }
}
