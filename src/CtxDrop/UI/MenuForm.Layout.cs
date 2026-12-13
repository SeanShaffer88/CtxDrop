namespace CtxDrop.UI;

internal sealed partial class MenuForm
{
    // ── Layout & list ────────────────────────────────────────────────────────────

    void SetFooter(string hint, params (string Text, Action OnClick)[] buttons)
    {
        _hint.Text = hint;
        foreach (Control c in _buttons.Controls.Cast<Control>().ToArray()) c.Dispose();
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
            UseFont(c, _fSmall);
            c.Margin = new Padding(S(4), S(6), S(4), S(6));
            c.Padding = new Padding(S(6), 0, S(6), 0);
        }
    }

    void EnsureFonts()
    {
        if (_fontDpi == DeviceDpi && _fBody != null) return;
        _fontDpi = DeviceDpi;
        Font?[] old = [_fTitle, _fBody, _fSmall, _fSmallBold];
        _fTitle = new Font("Segoe UI Semibold", S(16), GraphicsUnit.Pixel);
        _fBody = new Font("Segoe UI", S(14), GraphicsUnit.Pixel);
        _fSmall = new Font("Segoe UI", S(12), GraphicsUnit.Pixel);
        _fSmallBold = new Font("Segoe UI Semibold", S(11), GraphicsUnit.Pixel);
        UseFont(_title, _fTitle);
        UseFont(_sub, _fSmall);
        UseFont(_filter, _fBody);
        UseFont(_hint, _fSmall);
        UseFont(_list, _fBody);
        UseFont(_sampleFacts, _fBody);
        UseFont(_playBtn, _fSmall);
        UseFont(_openBtn, _fSmall);
        _playBtn.Margin = _openBtn.Margin = new Padding(S(4), S(4), S(4), S(4));
        _playBtn.Padding = _openBtn.Padding = new Padding(S(6), 0, S(6), 0);
        StyleFooterButtons();
        SetListItems(_list.Items.Cast<object>().ToList()); // re-measure row heights
        foreach (var font in old) font?.Dispose();
    }

    /// <summary>
    /// Fonts here are already sized for the screen. WinForms scales a font once more when a control's handle
    /// is created on a screen whose scale differs from the one at sign-in, so create the handle first. The
    /// null assignment drops a scaled copy that an equal assignment would keep.
    /// </summary>
    void UseFont(Control control, Font font)
    {
        // Once per control and font: assigning again would rebuild menus and break screen readers mid-use.
        if (_appliedFonts.TryGetValue(control, out var applied) && ReferenceEquals(applied, font)) return;
        if (IsHandleCreated) _ = control.Handle;
        control.Font = null!;
        control.Font = font;
        if (control.IsHandleCreated) _appliedFonts.AddOrUpdate(control, font);
    }

    readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, Font> _appliedFonts = new();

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
        _previewStrip.Height=S(52);_previewStrip.Padding=new Padding(S(12),S(4),S(12),S(4));UseFont(_previewStrip,_fSmall);
        _previewStrip.Visible=_phase==Phase.Menu;
        LayoutFileFooter(w);
        _hint.Padding = new Padding(S(14), 0, 0, 0);

        int listH = S(6);
        foreach (var item in _list.Items) listH += RowHeight(item);
        // The sample step swaps the list for its panel at a fixed content height.
        _list.Visible = _phase is not (Phase.Sample or Phase.Menu);
        _treeMenu.Visible = _phase == Phase.Menu;
        SizeTreeItems();
        _samplePanel.Visible = _phase == Phase.Sample;
        _sampleFacts.Height = S(42);
        _sampleFacts.Padding = new Padding(S(14), S(6), S(14), S(4));
        _sampleBar.Padding = new Padding(S(10), S(2), S(10), S(2));
        int contentH = _phase == Phase.Sample ? S(300) : _phase == Phase.Menu ? TreeContentHeight() : listH;
        var area = Screen.FromPoint(_anchor?.Location ?? _launchCursor).WorkingArea;
        int chrome = headerH + (_previewStrip.Visible?_previewStrip.Height:0) + (_bar.Visible ? _bar.Height : 0) + _footer.Height + Padding.Vertical;
        int maxH = Math.Min(S(640), (int)(area.Height * 0.85));
        ClientSize = new Size(w + Padding.Horizontal, Math.Clamp(chrome + contentH, chrome + S(44), Math.Max(maxH, chrome + S(44))));
        SizeTreeItems();
        StyleFooterButtons();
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
        if (changed && index >= 0 && index < _list.Items.Count && _filter.Focused)
            Announce(_filter, _list.Items[index] + (string.IsNullOrEmpty(_hint.Text) ? "" : Environment.NewLine + _hint.Text));
    }

    static void Announce(Control source, string text)
    {
        if (source.IsHandleCreated && text.Length > 0)
            source.AccessibilityObject.RaiseAutomationNotification(System.Windows.Forms.Automation.AutomationNotificationKind.Other,
                System.Windows.Forms.Automation.AutomationNotificationProcessing.MostRecent, text);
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
        _tip.SetToolTip(_list, i >= 0 && _list.Items[i] is Row { SkipDetails: { Length: > 0 } details } ? details : "");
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
        var show = new ToolStripMenuItem(Loc.F("menu.showHidden", "&Show hidden actions ({0})", hiddenCount), null, (_, _) =>
        {
            _showHidden = !_showHidden;

            RebuildRows();
        })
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
                if (selected) Theme.PaintSelection(g, inner, S(6), DeviceDpi / 96.0);
                var backdrop = selected ? Theme.Selection : Theme.Bg;
                var hint = Theme.ReadableForeground(Theme.SubText, backdrop);
                var textColor = row.FfmpegMissing || row.OfficeMissing || row.Hidden
                    ? hint : Theme.ReadableForeground(Theme.Text, backdrop);

                if (row.Shortcut > 0)
                {
                    var badge = new Rectangle(r.X + pad - S(2), r.Y + (r.Height - S(20)) / 2, S(20), S(20));
                    var badgeFill = selected ? Theme.Blend(Theme.Selection, Theme.Text, 0.12) : Theme.Surface;
                    Theme.FillRounded(g, badge, badgeFill, S(4));
                    TextRenderer.DrawText(g, row.Shortcut.ToString(CultureInfo.InvariantCulture), _fSmall, badge,
                        Theme.ReadableForeground(Theme.SubText, badgeFill),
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
                    TextRenderer.DrawText(g, detail, _fSmall, detailRect, hint, OneLine | TextFormatFlags.NoPadding);
                }
                if (tag.Length > 0)
                {
                    var tagRect = new Rectangle(r.Right - pad - tagW, r.Y, tagW, r.Height);
                    var tagColor = row.FfmpegMissing || row.OfficeMissing
                        ? Theme.ReadableForeground(Theme.Warning, backdrop) : hint;
                    TextRenderer.DrawText(g, tag, _fSmall, tagRect, tagColor,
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
