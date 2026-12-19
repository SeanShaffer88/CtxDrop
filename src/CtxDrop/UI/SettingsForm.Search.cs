using System.Globalization;

namespace CtxDrop.UI;

internal sealed partial class SettingsForm
{
    readonly TextBox _settingsSearch = new() { Dock = DockStyle.Fill, MaxLength = 120, TabIndex = 0 };
    readonly ListBox _settingsMatches = new() { Dock = DockStyle.Fill, IntegralHeight = false,
        HorizontalScrollbar = true, TabIndex = 0 };
    readonly TableLayoutPanel _settingsResults = new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
    readonly Label _noSettingsMatches = new() { AutoSize = true, Dock = DockStyle.Top };
    readonly Button _openSetting = new() { AutoSize = true, Anchor = AnchorStyles.Left, TabIndex = 1 };
    Control? _regularSettingsContent;
    SearchHit? _searchDestination;
    bool _openingSearchResult, _searchFocusPending;
    bool HasSettingsQuery => !string.IsNullOrWhiteSpace(_settingsSearch.Text);

    sealed record SearchHit(SettingsPage Page, FlowLayoutPanel Part, string Display)
    {
        public override string ToString() => Display;
    }

    TextBox BuildSettingsSearchBox()
    {
        string title = Loc.T("settings.search", "Search settings");
        _settingsSearch.AccessibleName = title;
        _settingsSearch.PlaceholderText = title + " (Ctrl+F)";
        _settingsSearch.Margin = new Padding(0, 0, 0, 10);
        _settingsSearch.TextChanged += (_, _) => RefreshSettingsSearch();
        return _settingsSearch;
    }

    Control BuildSettingsSearchResults(Control regularContent)
    {
        _regularSettingsContent = regularContent;
        _settingsMatches.AccessibleName = Loc.T("settings.searchResults", "Settings search results");
        _noSettingsMatches.Text = Loc.T("settings.searchNone", "No matching settings.");
        _openSetting.Text = Loc.T("settings.searchOpen", "Go to setting");
        _settingsResults.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _settingsResults.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _settingsResults.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var body = new Panel { Dock = DockStyle.Fill };
        body.Controls.Add(_settingsMatches);
        body.Controls.Add(_noSettingsMatches);
        _settingsResults.Controls.Add(body, 0, 0);
        _settingsResults.Controls.Add(_openSetting, 0, 1);
        _settingsMatches.SelectedIndexChanged += (_, _) => _openSetting.Enabled = _settingsMatches.SelectedIndex >= 0;
        _settingsMatches.DoubleClick += (_, _) => OpenSettingResult();
        _openSetting.Click += (_, _) => OpenSettingResult();
        _settingsResults.Visible = false;
        return _settingsResults;
    }

    internal static int SettingsSearchScore(string query, IEnumerable<string> labels, string group, string page)
    {
        var terms = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (terms.Length == 0) return 0;
        var compare = CultureInfo.CurrentUICulture.CompareInfo;
        bool Contains(string text, string term) => compare.IndexOf(text, term, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
        int score = 0;
        foreach (string term in terms)
        {
            if (labels.Any(label => Contains(label, term))) score += 4;
            else if (Contains(group, term)) score += 2;
            else if (Contains(page, term)) score += 1;
            else return 0;
        }
        return score;
    }

    static IEnumerable<Control> SettingsDescendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var descendant in SettingsDescendants(child)) yield return descendant;
        }
    }

    IEnumerable<SearchHit> FindSettings(string query)
    {
        var candidates = new List<(SearchHit Hit, int Score)>();
        foreach (var page in _pages)
            foreach (var group in page.Groups)
                foreach (var part in group.Parts ?? [group.Content])
                {
                    // Read labels, never TextBox content, selected ComboBox values, or files.
                    var labels = SettingsDescendants(part)
                        .Select(c => c is Label or ButtonBase ? PlainItem(c.Text) : c.AccessibleName)
                        .Where(text => !string.IsNullOrWhiteSpace(text)).Select(text => text!)
                        .Distinct(StringComparer.CurrentCultureIgnoreCase).ToArray();
                    int score = SettingsSearchScore(query, labels, group.Title, page.Title);
                    if (score == 0) continue;
                    string description = labels.FirstOrDefault(t => SettingsSearchScore(query, [t], "", "") > 0)
                        ?? labels.FirstOrDefault(t => SettingsSearchScore(query, [t], group.Title, page.Title) > 0)
                        ?? labels.FirstOrDefault() ?? group.Title;
                    string breadcrumb = page.Title == group.Title ? PlainItem(page.Title)
                        : PlainItem(page.Title) + " / " + PlainItem(group.Title);
                    string display = description == breadcrumb ? breadcrumb : breadcrumb + ": " + description;
                    candidates.Add((new SearchHit(page, part, display), score));
                }
        return candidates.OrderByDescending(x => x.Score).Select(x => x.Hit)
            .DistinctBy(hit => hit.Display, StringComparer.CurrentCultureIgnoreCase);
    }

    void RefreshSettingsSearch()
    {
        if (_regularSettingsContent is null) return;
        if (HasSettingsQuery)
        {
            if (_regularSettingsContent.Visible) RestoreTransientPreview();
            _settingsMatches.BeginUpdate();
            try
            {
                _settingsMatches.Items.Clear();
                _settingsMatches.Items.AddRange(FindSettings(_settingsSearch.Text).ToArray());
                _settingsMatches.SelectedIndex = _settingsMatches.Items.Count == 0 ? -1 : 0;
            }
            finally { _settingsMatches.EndUpdate(); }
        }
        bool hasMatches = _settingsMatches.Items.Count > 0;
        _noSettingsMatches.Visible = HasSettingsQuery && !hasMatches;
        _settingsMatches.Visible = HasSettingsQuery && hasMatches;
        _openSetting.Visible = HasSettingsQuery && hasMatches;
        _settingsResults.Visible = HasSettingsQuery;
        _regularSettingsContent.Visible = !HasSettingsQuery;
        if (HasSettingsQuery) _settingsResults.BringToFront();
    }

    void OpenSettingResult()
    {
        if (_settingsMatches.SelectedItem is not SearchHit hit) return;
        _openingSearchResult = true;
        try
        {
            _searchDestination = hit;
            _settingsSearch.Clear();
            _navigation.SelectedItem = hit.Page;
            _searchFocusPending = true;
            ArrangePage();
        }
        finally { _openingSearchResult = false; }
    }

    void FinishSettingsSearchFocus()
    {
        if (!_searchFocusPending || _searchDestination is not { } result) return;
        _searchFocusPending = false;
        // Layout may temporarily hide and reparent rows while it recalculates
        // subpages. Focus the setting only after the final pass.
        var focus = SettingsDescendants(result.Part).FirstOrDefault(c => c.TabStop && c.CanSelect);
        if (focus is not null) focus.Select();
        else _navigation.Select();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.F))
        {
            _settingsSearch.Focus();
            _settingsSearch.SelectAll();
            return true;
        }
        if (HasSettingsQuery && keyData == Keys.Escape)
        {
            _settingsSearch.Clear();
            _settingsSearch.Focus();
            return true;
        }
        if (HasSettingsQuery && (_settingsSearch.Focused || _settingsMatches.Focused) && keyData == Keys.Enter)
        {
            OpenSettingResult();
            return true;
        }
        if (_settingsSearch.Focused && HasSettingsQuery && _settingsMatches.Items.Count > 0 &&
            keyData is Keys.Down or Keys.Up)
        {
            _settingsMatches.Focus();
            if (keyData == Keys.Up) _settingsMatches.SelectedIndex = _settingsMatches.Items.Count - 1;
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
