namespace CtxDrop.UI;

internal sealed partial class SettingsForm
{
    readonly SettingsNavigationList _navigation = new() { Dock = DockStyle.Fill };
    readonly ColumnStyle _navigationColumn = new(SizeType.Absolute, 184);
    readonly Label _pageHeading = new() { AutoSize = true, UseMnemonic = false };
    readonly FlowLayoutPanel _pageTabs = new() { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
    readonly Panel _pageBody = new() { Dock = DockStyle.Fill, AutoScroll = false };
    readonly Panel _previewColumn = new() { Dock = DockStyle.Right, Width = 144 };
    Control? _sharedPreview;
    readonly List<SettingsPage> _pages = [];
    SettingsPage? _activePage;
    bool _pageLayoutQueued, _arrangingPage;
    int _sliceIndex;
    List<List<SettingsGroup>> _slices = [];
    readonly List<RadioButton> _sliceButtons = [];

    sealed class SettingsPage(string title, bool separate = false)
    {
        public string Title { get; } = title;
        public bool Separate { get; } = separate;
        public List<SettingsGroup> Groups { get; } = [];
        public SettingsPage Add(string title, params Control[] controls)
        {
            var stack = new SettingsCard(title) { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
            var parts = new List<FlowLayoutPanel>();
            foreach (var control in controls)
            {
                var part = new SettingsCard(title) { Decorated = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
                part.Controls.Add(control); parts.Add(part); stack.Controls.Add(part);
            }
            Groups.Add(new SettingsGroup(title, stack, parts));
            return this;
        }
        public override string ToString() => Title;
    }
    sealed record SettingsGroup(string Title, FlowLayoutPanel Content, IReadOnlyList<FlowLayoutPanel>? Parts = null);

    static Control Labeled(string text, Control control)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 2, 0, 2) };
        row.Controls.Add(RowLabel(text, 0)); row.Controls.Add(control);
        return row;
    }

    void BuildNavigation(SettingsPage appearance, SettingsPage dropBox, SettingsPage shortcuts,
        SettingsPage tools, SettingsPage files, SettingsPage updates, Control buttons)
    {
        _pages.AddRange([appearance, dropBox, shortcuts, tools, files, updates]);
        for (int index = 0; index < _pages.Max(p => p.Groups.Sum(g => g.Parts?.Count ?? 1)); index++)
        {
            int selected = index;
            var button = new RadioButton { Appearance = Appearance.Button, AutoSize = true };
            button.CheckedChanged += (_, _) =>
            { if (!_arrangingPage && button.Checked && _sliceIndex != selected) { RestoreTransientPreview(); _searchDestination = null; _searchFocusPending = false; _sliceIndex = selected; ArrangePage(); } };
            _sliceButtons.Add(button); _pageTabs.Controls.Add(button);
        }
        _navigation.AccessibleName = Loc.T("settings.pages", "Settings Pages");
        _navigation.Items.AddRange(_pages.Cast<object>().ToArray());
        _navigation.TabIndex = 0;
        _pageHeading.Font = _sectionFont;
        _pageHeading.Margin = new Padding(3, 0, 3, 10);
        var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var body = new Panel { Dock = DockStyle.Fill };
        body.Controls.Add(_pageBody); body.Controls.Add(_previewColumn);
        if (_sharedPreview is TableLayoutPanel preview)
        {
            // One canonical painter, reflowed vertically beside the active page.
            var idleLabel = preview.GetControlFromPosition(0, 1)!;
            var readyLabel = preview.GetControlFromPosition(1, 1)!;
            preview.Controls.Clear(); preview.ColumnCount = 1; preview.RowCount = 4;
            preview.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            preview.ColumnStyles.Clear(); preview.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            preview.RowStyles.Clear();
            for (int row = 0; row < 4; row++) preview.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            preview.Controls.Add(_swatchIdle, 0, 0); preview.Controls.Add(idleLabel, 0, 1);
            preview.Controls.Add(_swatchReady, 0, 2); preview.Controls.Add(readyLabel, 0, 3);
            preview.Margin = Padding.Empty; preview.Location = new Point(4, 0);
            _previewColumn.Controls.Add(preview);
        }
        content.Controls.Add(_pageHeading, 0, 0); content.Controls.Add(_pageTabs, 0, 1); content.Controls.Add(body, 0, 2);
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3 };
        root.ColumnStyles.Add(_navigationColumn);
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        _navigation.Margin = new Padding(0, 0, 14, 0);
        root.Controls.Add(BuildSettingsSearchBox(), 0, 0);
        root.SetColumnSpan(_settingsSearch, 2);
        root.Controls.Add(_navigation, 0, 1);
        var contentHost = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        contentHost.Controls.Add(content);
        contentHost.Controls.Add(BuildSettingsSearchResults(content));
        root.Controls.Add(contentHost, 1, 1);
        root.Controls.Add(buttons, 0, 2); root.SetColumnSpan(buttons, 2);
        Controls.Add(root);
        foreach (var group in _pages.SelectMany(p => p.Groups))
        {
            group.Content.Visible = false;
            _pageBody.Controls.Add(group.Content);
            WatchMeasuredContent(group.Content);
        }
        _navigation.SelectedIndexChanged += (_, _) =>
        {
            RestoreTransientPreview();
            if (!_openingSearchResult)
            {
                _searchDestination = null;
                _searchFocusPending = false;
                if (HasSettingsQuery) _settingsSearch.Clear();
            }
            _activePage = _navigation.SelectedItem as SettingsPage;
            _previewColumn.Visible = _activePage == appearance || _activePage == dropBox;
            _sliceIndex = 0;
            ArrangePage();
        };
        _pageBody.Resize += (_, _) => QueuePageLayout();
        _previewColumn.Resize += (_, _) => RefreshPreview();
        DpiChanged += (_, _) => { FitNavigationToWorkingArea(); QueuePageLayout(); };
        ResizeEnd += (_, _) => { FitNavigationToWorkingArea(); QueuePageLayout(); };
        FontChanged += (_, _) => QueuePageLayout();
        Shown += (_, _) => { FitNavigationToWorkingArea(); ArrangePage(); };
        FitNavigationToWorkingArea();
        _navigation.SelectedIndex = 0;
    }

    void FitNavigationToWorkingArea()
    {
        var area = (Visible ? Screen.FromControl(this) : Screen.FromRectangle(_target.Bounds)).WorkingArea;
        double scale = DeviceDpi / 96.0;
        var desired = new Size((int)Math.Round(900 * scale), (int)Math.Round(600 * scale));
        var fitted = FitNavigationBounds(area, desired, Location);
        if (Size != fitted.Size) Size = fitted.Size;
        if (Visible) Location = fitted.Location;
    }

    internal static Rectangle FitNavigationBounds(Rectangle workingArea, Size preferredWindow, Point location)
    {
        var size = new Size(Math.Min(preferredWindow.Width, workingArea.Width), Math.Min(preferredWindow.Height, workingArea.Height));
        return new Rectangle(new Point(Math.Clamp(location.X, workingArea.Left, workingArea.Right - size.Width),
            Math.Clamp(location.Y, workingArea.Top, workingArea.Bottom - size.Height)), size);
    }

    internal static IReadOnlyList<int[]> PartitionSettingsGroups(IReadOnlyList<int> measuredHeights, int available, int gap, bool separate)
    {
        var pages = new List<int[]>(); var page = new List<int>(); int used = 0;
        for (int index = 0; index < measuredHeights.Count; index++)
        {
            int height = measuredHeights[index];
            if (page.Count > 0 && (separate || used + height + gap > available))
            { pages.Add(page.ToArray()); page.Clear(); used = 0; }
            page.Add(index); used += height + gap;
        }
        if (page.Count > 0) pages.Add(page.ToArray());
        return pages;
    }

    void QueuePageLayout()
    {
        if (_arrangingPage || _pageLayoutQueued || IsDisposed || !IsHandleCreated) return;
        _pageLayoutQueued = true;
        BeginInvoke(() => { _pageLayoutQueued = false; if (!IsDisposed) ArrangePage(); });
    }

    void ArrangePage()
    {
        if (_arrangingPage || _activePage is null || _pageBody.ClientSize.Width < 1) return;
        // Native WinForms moves focus when a control or an ancestor is temporarily
        // hidden. Layout may run again after the search handoff, for example when
        // an asynchronous tool label changes. Keep the already-focused setting if
        // this pass still shows it, without restoring a hidden control after navigation.
        var focusedSetting = _pageBody.ContainsFocus
            ? SettingsDescendants(_pageBody).FirstOrDefault(control => control.Focused)
            : null;
        _arrangingPage = true;
        var measuredBody = _pageBody.ClientSize;
        try
        {
            _pageBody.SuspendLayout(); _pageTabs.SuspendLayout();
            bool compact = ClientSize.Width * 96 / DeviceDpi < 850;
            float sidebar = (compact ? 150 : 184) * DeviceDpi / 96f;
            if (Math.Abs(_navigationColumn.Width - sidebar) > 0.5f) _navigationColumn.Width = sidebar;
            foreach (var page in _pages)
                foreach (var group in page.Groups)
                {
                    group.Content.Visible = false;
                    if (group.Content is SettingsCard card) card.Compact = compact;
                    if (group.Parts is null) continue;
                    foreach (var part in group.Parts)
                    {
                        if (part.Parent != group.Content) group.Content.Controls.Add(part);
                        if (part is SettingsCard fragment) { fragment.Decorated = false; fragment.Compact = compact; }
                        part.Visible = true;
                    }
                }
            _pageHeading.Text = _activePage.Title;
            int width = Math.Max(1, _pageBody.ClientSize.Width - 6);
            int gap = (compact ? 8 : 12) * DeviceDpi / 96;
            int available = Math.Max(1, _pageBody.ClientSize.Height);
            var heights = new List<int>(); var measuredGroups = new List<SettingsGroup>();
            foreach (var group in _activePage.Groups)
            {
                ConstrainContent(group.Content, width);
                int height = group.Content.GetPreferredSize(new Size(width, 0)).Height;
                if (height > available && group.Parts is { Count: > 1 })
                {
                    // Oversized logical sections get additional explicit pages
                    // at existing control-row boundaries, never clipped rows.
                    foreach (var part in group.Parts)
                    {
                        _pageBody.Controls.Add(part); part.Visible = false;
                        if (part is SettingsCard fragment) fragment.Decorated = true;
                        ConstrainContent(part, width);
                        measuredGroups.Add(new SettingsGroup(group.Title, part));
                        heights.Add(part.GetPreferredSize(new Size(width, 0)).Height);
                    }
                }
                else { measuredGroups.Add(group); heights.Add(height); }
            }
            _slices = PartitionSettingsGroups(heights, available, gap, _activePage.Separate)
                .Select(indices => indices.Select(index => measuredGroups[index]).ToList()).ToList();
            if (_searchDestination is { } destination && destination.Page == _activePage)
            {
                int matchingSlice = _slices.FindIndex(slice => slice.Any(g =>
                    g.Content == destination.Part || g.Parts?.Contains(destination.Part) == true));
                if (matchingSlice >= 0) _sliceIndex = matchingSlice;
            }
            _sliceIndex = Math.Clamp(_sliceIndex, 0, Math.Max(0, _slices.Count - 1));
            _pageTabs.Visible = _slices.Count > 1;
            for (int index = 0; index < _sliceButtons.Count; index++)
                {
                    var button = _sliceButtons[index];
                    button.Visible = index < _slices.Count;
                    if (index >= _slices.Count) continue;
                    button.Text = string.Join(" / ", _slices[index].Select(g => g.Title)) + $" ({index + 1}/{_slices.Count})";
                    button.Checked = index == _sliceIndex;
                }
            int y = 0;
            if (_slices.Count > 0)
                foreach (var group in _slices[_sliceIndex])
                {
                    var preferred = group.Content.GetPreferredSize(new Size(width, 0));
                    group.Content.SetBounds(0, y, width, preferred.Height);
                    group.Content.Visible = true;
                    y += preferred.Height + gap;
                }
        }
        finally
        {
            _pageTabs.ResumeLayout(); _pageBody.ResumeLayout();
            if (!_searchFocusPending && focusedSetting is { CanFocus: true, Focused: false })
                focusedSetting.Focus();
            _arrangingPage = false;
            // A wrapped native selector can consume another row. Measure the
            // resulting body once more; no recurring timer or idle work.
            if (_pageBody.ClientSize != measuredBody) QueuePageLayout();
            else if (!_pageLayoutQueued) FinishSettingsSearchFocus();
        }
    }

    static void ConstrainContent(Control control, int width)
    {
        if (control is SettingsCard card && (card.MinimumSize.Width != width || card.MaximumSize.Width != width))
        {
            // A card's title and body are measured at this same width. AutoSize
            // must not narrow it afterwards and rewrap the heading unexpectedly.
            card.MinimumSize = Size.Empty;
            card.MaximumSize = new Size(width, 0);
            card.MinimumSize = new Size(width, 0);
        }
        if (control is Label label) label.MaximumSize = new Size(width, 0);
        if (control is Button button) button.MaximumSize = new Size(width, 0);
        if (control is FlowLayoutPanel flow)
        {
            flow.MaximumSize = new Size(width, 0);
            if (flow.FlowDirection == FlowDirection.LeftToRight) flow.WrapContents = true;
        }
        foreach (Control child in control.Controls) ConstrainContent(child, Math.Max(1, width - control.Padding.Horizontal - child.Margin.Horizontal));
    }

    void WatchMeasuredContent(Control control)
    {
        control.TextChanged += (_, _) => QueuePageLayout();
        control.VisibleChanged += (_, _) => { if (!_arrangingPage) QueuePageLayout(); };
        foreach (Control child in control.Controls) WatchMeasuredContent(child);
    }
}
