using System.Drawing.Drawing2D;

namespace CtxDrop.UI;

internal sealed partial class MenuForm
{
    readonly MenuStrip _treeMenu = new()
    {
        Dock = DockStyle.Fill, AutoSize = false, LayoutStyle = ToolStripLayoutStyle.VerticalStackWithOverflow,
        GripStyle = ToolStripGripStyle.Hidden, CanOverflow = false, ShowItemToolTips = true,
        AccessibleName = Loc.T("menu.treeActions", "Contextual actions"),
    };
    IReadOnlyDictionary<string, MenuEvidence> _menuEvidence = new Dictionary<string, MenuEvidence>(PathIdentity.Comparer);
    CapabilityRegistry? _menuCapabilities;
    IReadOnlyList<ActionMenuNode> _menuRoots = [];
    int _treeOpenCount;
    bool _treeInvokePending;
    readonly CancellationTokenSource _inspectionCancellation = new();
    readonly List<Bitmap> _treeGlyphs = [];
    bool _treeResourcesDisposed;

    void InitializeTreeMenu()
    {
        _treeMenu.Renderer = new PaletteMenuRenderer();
        _treeMenu.BackColor = Theme.Surface;
        _treeMenu.ForeColor = Theme.Text;
        MainMenuStrip = _treeMenu;
        _treeMenu.OverflowButton.AccessibleName = Loc.T("menu.moreCategories", "More categories");
        _treeMenu.OverflowButton.ToolTipText = Loc.T("menu.moreCategories", "More categories");
        _treeMenu.OverflowButton.DropDown.Renderer = new PaletteMenuRenderer();
        TrackTreeDropDown(_treeMenu.OverflowButton);
        ObservePreviewNavigation(_treeMenu);
        FormClosed += (_, _) => _inspectionCancellation.Cancel();
        Disposed += (_, _) =>
        {
            if(_treeResourcesDisposed)return;_treeResourcesDisposed=true;
            _inspectionCancellation.Cancel(); _inspectionCancellation.Dispose();
            foreach (var glyph in _treeGlyphs) glyph.Dispose();
            _treeGlyphs.Clear();
        };
        Controls.Add(_treeMenu);
        _treeMenu.BringToFront();
        // Fill controls stay first in z-order so top/bottom docks reserve their space before the fill layout.
        _treeMenu.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Right && _treeMenu.GetItemAt(e.Location) is not ToolStripMenuItem)
                ShowTreeLeafContext(null, _treeMenu.PointToScreen(e.Location));
        };
        _treeMenu.AllowDrop = true;
        _treeMenu.DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        _treeMenu.DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0) _host.OpenMenu(paths, null);
        };
    }

    void RebuildMenuTree()
    {
        if (_menuCapabilities is null) return;
        EnsureFonts();
        _treeOpenCount = 0;
        foreach (var item in _treeMenu.Items.Cast<ToolStripItem>().ToArray()) item.Dispose();
        _treeMenu.Items.Clear();
        foreach (var glyph in _treeGlyphs) glyph.Dispose();
        _treeGlyphs.Clear();
        var hidden = _showHidden ? new HashSet<string>(StringComparer.Ordinal) : _settings.HiddenActions.ToHashSet(StringComparer.Ordinal);
        hidden.Add("file.rename");
        var missing = ActionMenuTree.UnavailableReasons(_actions, _items, _menuCapabilities);
        _menuRoots = ActionMenuTree.BuildWithFavorites(_actions, _items, _menuEvidence, _settings.PinnedActions, missing, hidden, _filter.Text);
        var notices = new List<string>();
        if (_settingsWarning is not null) notices.Add(_settingsWarning);
        notices.AddRange(_menuEvidence.Where(pair => !pair.Value.AllowsContentActions && pair.Value.Reason is not null)
            .Select(pair => Path.GetFileName(pair.Key) + ": " + pair.Value.Reason).Take(3));
        if (_items.Count == 0) notices.AddRange(_ingest?.Problems.Take(3) ?? []);
        if (notices.Count > 0)
        {
            string summary = Loc.T("menu.inspectionNotice", "Some files could not be verified. Only safe file tools are offered for them.");
            _treeMenu.Items.Add(new ToolStripLabel(summary)
            {
                AutoSize = false, Height = S(44), TextAlign = ContentAlignment.MiddleLeft,
                ToolTipText = string.Join(Environment.NewLine, notices), AccessibleDescription = string.Join(Environment.NewLine, notices),
                ForeColor = Theme.Warning,
            });
        }
        bool hasPrivacyNotice = SensitiveSelectionNotice.Applies(_items, _raw);
        if (hasPrivacyNotice)
            _treeMenu.Items.Add(new ToolStripLabel(SensitiveSelectionNotice.Heading)
            {
                AutoSize = false, Height = S(35), TextAlign = ContentAlignment.MiddleLeft,
                AccessibleName = SensitiveSelectionNotice.Heading,
                AccessibleDescription = SensitiveSelectionNotice.Message,
                ToolTipText = SensitiveSelectionNotice.Message,
                ForeColor = Theme.Warning,
            });
        // A named cascade stays before the final File branch. ToolStrip's anonymous overflow button
        // always comes last and can hide its own caption in a vertical menu.
        LayoutFileFooter(S(440));
        var area=Screen.FromPoint(_anchor?.Location??_launchCursor).WorkingArea;
        int budget=Math.Min(S(640),(int)(area.Height*.85))-S(100)-_footer.Height-S(52)-Padding.Vertical-S(18);
        var contextual=_menuRoots.Where(node=>node is not ActionMenuSeparator&&node is not ActionMenuBranch{Id:"file" or "favorites"}).ToArray();
        var universal=_menuRoots.OfType<ActionMenuBranch>().FirstOrDefault(node=>node.Id=="file");
        var favorites=_menuRoots.OfType<ActionMenuBranch>().FirstOrDefault(node=>node.Id=="favorites");
        // A favorite branch is a fixed first action row, never hidden under More categories.
        if(favorites is not null)_treeMenu.Items.Add(TreeItem(favorites,root:true));
        int rows=Math.Max(1,(budget-(favorites is null?0:S(35))-(universal is null?0:S(44))-(notices.Count>0?S(44):0)-(hasPrivacyNotice?S(35):0))/S(35));
        int visible=contextual.Length>rows?Math.Max(0,rows-1):contextual.Length;
        foreach(var node in contextual.Take(visible))_treeMenu.Items.Add(TreeItem(node,root:true));
        if(visible<contextual.Length)
            _treeMenu.Items.Add(TreeItem(new ActionMenuBranch("more","menu.moreCategories","More categories",contextual.Skip(visible).ToArray()),root:true));
        if(universal is not null)
        {
            if(contextual.Length>0||favorites is not null)_treeMenu.Items.Add(new ToolStripSeparator());
            _treeMenu.Items.Add(TreeItem(universal,root:true));
        }
        if (_menuRoots.Count == 0)
            _treeMenu.Items.Add(new ToolStripLabel(Loc.T("menu.treeEmpty", "No matching actions")) { AutoSize = false, Height = S(38) });
        SizeTreeItems();
        _hint.Text = Loc.T("menu.treeHint", "↑↓ Select · → Open · ← Back · Enter Run · Esc Close");
        if (IsHandleCreated && _phase == Phase.Menu) Relayout();
    }

    ToolStripItem TreeItem(ActionMenuNode node, bool root = false)
    {
        if (node is ActionMenuSeparator) return new ToolStripSeparator();
        if (node is ActionMenuBranch branch)
        {
            var item = new ToolStripMenuItem(ActionMenuTree.Label(branch).Replace("&", "&&"))
            {
                Tag = branch, AccessibleName = ActionMenuTree.Label(branch), TextAlign = ContentAlignment.MiddleLeft,
                DropDownDirection = ToolStripDropDownDirection.Right,
                Overflow = ToolStripItemOverflow.Never,
            };
            item.MouseEnter+=(_,_)=>QueueLeafPreview(null);
            ObservePreviewNavigation(item.DropDown);
            if (root) item.Image = TreeGlyph(branch.Id);
            foreach (var child in branch.Children) item.DropDownItems.Add(TreeItem(child));
            item.DropDown.Renderer = new PaletteMenuRenderer();
            item.DropDown.Font = _fBody ?? Font;
            item.DropDown.BackColor = Theme.Surface;
            item.DropDown.ForeColor = Theme.Text;
            if (root) TrackTreeDropDown(item);
            return item;
        }
        var leaf = (ActionMenuLeaf)node;
        var action = leaf.Action;
        string title = PartialTitle(action, leaf.Targets.Count);
        var marks = new List<string>();
        if (_settings.PinnedActions.Any(id=>ActionPresentation.CanonicalId(id)==action.Id))
        {
            var favorite = Loc.T("menu.favoriteBadge", "Favorite");
            title += "  ★ " + favorite; marks.Add(favorite);
        }
        int recentRank = _settings.RecentActions.Select(ActionPresentation.CanonicalId).Distinct(StringComparer.Ordinal).ToList().IndexOf(action.Id) + 1;
        if (recentRank > 0)
        {
            var recent = Loc.F("menu.recentBadge", "Recent {0}", recentRank);
            title += "  ·  " + recent; marks.Add(recent);
        }
        if (leaf.UnavailableReason is not null) title += "  ·  " + leaf.UnavailableReason;
        var result = new ToolStripMenuItem(title.Replace("&", "&&"))
        {
            Tag = leaf, Enabled = leaf.Enabled, AccessibleName = title,
            ToolTipText = string.Join(Environment.NewLine, new[] { leaf.UnavailableReason ?? Loc.ActionDetail(action) ?? "" }.Concat(marks).Where(value => value.Length > 0)),
        };
        result.MouseEnter += (_, _) =>
        {
            QueueLeafPreview(leaf);
        };
        result.MouseUp += (_, e) => { if (e.Button == MouseButtons.Right) ShowTreeLeafContext(action, Cursor.Position); };
        result.Click += (_, _) =>
        {
            if (!leaf.Enabled || _treeInvokePending || _phase != Phase.Menu) return;
            _treeInvokePending = true;
            BeginInvoke(() =>
            {
                _treeInvokePending = false;
                if (IsDisposed || _phase != Phase.Menu) return;
                Activate();
                Execute(new Row { Action = action, Count = leaf.Targets.Count, ExactTargets = leaf.Targets, Title = title });
            });
        };
        return result;
    }

    void SizeTreeItems()
    {
        _treeMenu.Font = _fBody ?? Font;
        _treeMenu.ImageScalingSize = new Size(S(18), S(18));
        _treeMenu.Padding = new Padding(S(7), S(6), S(7), S(6));
        int width = Math.Max(S(120), ClientSize.Width - S(18));
        foreach (ToolStripItem item in _treeMenu.Items)
        {
            item.AutoSize = false; item.Width = width;
            if (item is ToolStripMenuItem menuItem) { item.Height = S(35); SizeDropDownFonts(menuItem); }
            else if (item is ToolStripSeparator) item.Height = S(9);
        }
    }

    void SizeDropDownFonts(ToolStripMenuItem item)
    {
        item.DropDown.Font = _fBody ?? Font;
        foreach (var child in item.DropDownItems.OfType<ToolStripMenuItem>()) SizeDropDownFonts(child);
    }

    int TreeContentHeight() => _treeMenu.Padding.Vertical + _treeMenu.Items.Cast<ToolStripItem>().Sum(item => item.Height);

    void TrackTreeDropDown(ToolStripDropDownItem item)
    {
        item.DropDownOpened += (_, _) => {_treeOpenCount++;QueueSelectedTreePreview();};
        item.DropDownClosed += (_, _) =>
        {
            _treeOpenCount = Math.Max(0, _treeOpenCount - 1);
            QueueSelectedTreePreview();
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(() =>
            {
                if (!_treeInvokePending && !_modal && !IsDisposed && _treeOpenCount == 0 && _settings.CloseOnFocusLoss
                    && !ContainsFocus && Form.ActiveForm != this) Close();
            });
        };
    }

    Bitmap TreeGlyph(string id)
    {
        var bitmap = new Bitmap(S(18), S(18));
        _treeGlyphs.Add(bitmap);
        using var graphics = Graphics.FromImage(bitmap);
        using var font = new Font("Segoe MDL2 Assets", S(15), GraphicsUnit.Pixel);
        string glyph = id switch
        {
            "extract" => "\uE896", "convert" => "\uE8AB", "resize" => "\uE740", "pages" => "\uE8A5",
            "protect" or "privacy" => "\uE72E", "rotate" => "\uE7AD", "file" => "\uE8A5",
            "favorites" => "\uE734", _ => "\uE8B7",
        };
        using var color = new SolidBrush(SystemInformation.HighContrast ? SystemColors.MenuText : Theme.Text);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        graphics.DrawString(glyph, font, color, new Rectangle(Point.Empty, bitmap.Size), format);
        return bitmap;
    }

    bool TreeKey(Keys key)
    {
        if (_treeOpenCount > 0) return false; // native dropdowns own their current level and Left/Escape navigation
        var roots = _treeMenu.Items.OfType<ToolStripDropDownItem>().Where(item => item.Enabled && item.Placement == ToolStripItemPlacement.Main).ToList();
        if (_treeMenu.OverflowButton.Visible) roots.Add(_treeMenu.OverflowButton);
        var choices = roots.ToArray();
        int selected = Array.FindIndex(choices, item => item.Selected);
        if (key is Keys.Up or Keys.Down or Keys.Home or Keys.End)
        {
            if (choices.Length == 0) return true;
            int next = key == Keys.Home ? 0 : key == Keys.End ? choices.Length - 1
                : selected < 0 ? key == Keys.Up ? choices.Length - 1 : 0
                : key == Keys.Down ? (selected + 1 + choices.Length) % choices.Length : (selected - 1 + choices.Length) % choices.Length;
            _treeMenu.Focus(); choices[next].Select();QueueSelectedTreePreview(); return true;
        }
        if (key is Keys.Right or Keys.Enter)
        {
            if (choices.Length > 0) { choices[Math.Max(0, selected)].Select(); choices[Math.Max(0, selected)].ShowDropDown(); }
            return true;
        }
        if (key == Keys.Escape)
        {
            if (_filter.TextLength > 0) _filter.Clear(); else Close();
            return true;
        }
        if (key == Keys.Left) { _filter.Focus(); return true; }
        if (_filter.TextLength == 0 && ShortcutDigit(key) is int number && number <= choices.Length)
        { choices[number - 1].Select(); choices[number - 1].ShowDropDown(); return true; }
        return false;
    }

    void ShowTreeLeafContext(DropAction? action, Point screenPoint)
    {
        var popup=BuildTreeLeafContext(action);
        _modal = true;
        popup.Closed += (_, _) => { _modal = false; if(!IsDisposed&&!Disposing&&IsHandleCreated)BeginInvoke(popup.Dispose);else popup.Dispose(); };
        popup.Show(screenPoint);
    }

    ContextMenuStrip BuildTreeLeafContext(DropAction? action)
    {
        var popup = new ContextMenuStrip { Renderer = new PaletteMenuRenderer() };
        if (action is not null)
        {
            string id = action.Id;
            bool pinned = _settings.PinnedActions.Any(value=>ActionPresentation.CanonicalId(value)==id), hidden = _settings.HiddenActions.Any(value=>ActionPresentation.CanonicalId(value)==id);
            popup.Items.Add(pinned ? Loc.T("menu.removeFavorite", "&Remove from favorites") : Loc.T("menu.addFavorite", "&Add to favorites"), null, (_, _) =>
                BeginInvoke(() => ChangeLists(s => { s.PinnedActions.RemoveAll(value=>ActionPresentation.CanonicalId(value)==id); if (!pinned) s.PinnedActions.Add(id); })));
            popup.Items.Add(hidden ? Loc.T("menu.unhide", "Show in &menu again") : Loc.T("menu.hide", "&Hide this action"), null, (_, _) =>
                BeginInvoke(() => ChangeLists(s => { s.HiddenActions.RemoveAll(value=>ActionPresentation.CanonicalId(value)==id); if (!hidden) { s.HiddenActions.Add(id); s.PinnedActions.RemoveAll(value=>ActionPresentation.CanonicalId(value)==id); } })));
            popup.Items.Add(new ToolStripSeparator());
        }
        popup.Items.Add(new ToolStripMenuItem(Loc.F("menu.showHidden", "&Show hidden actions ({0})", _settings.HiddenActions.Count), null,
            (_, _) => BeginInvoke(() => { _showHidden = !_showHidden; RebuildRows(); })) { Checked = _showHidden, Enabled = _settings.HiddenActions.Count > 0 || _showHidden });
        return popup;
    }
}

/// <summary>Subtle raised palette surfaces; high contrast uses solid operating-system colors.</summary>
internal sealed class PaletteMenuRenderer() : ToolStripProfessionalRenderer(new PaletteMenuColors())
{
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        if (SystemInformation.HighContrast) { e.Graphics.Clear(SystemColors.Menu); return; }
        var bounds = new Rectangle(Point.Empty, e.ToolStrip.Size);
        if (bounds.Width < 1 || bounds.Height < 1) return;
        if (Theme.Current != "system")
        {
            e.Graphics.Clear(Theme.Surface);
            if (Theme.CurrentPalette.Design != SurfaceDesign.Flat)
                Theme.PaintControlSurface(e.Graphics, bounds, Theme.CurrentPalette, Theme.Accent, false, false, e.Graphics.DpiX / 96.0, false);
            return;
        }
        using var fill = new LinearGradientBrush(bounds, Theme.Blend(Theme.Surface, Color.White, .055), Theme.Surface, LinearGradientMode.Vertical);
        e.Graphics.FillRectangle(fill, bounds);
    }
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected && !e.Item.Pressed) return;
        var bounds = new Rectangle(1, 1, Math.Max(1, e.Item.Width - 2), Math.Max(1, e.Item.Height - 2));
        Theme.PaintSelection(e.Graphics, bounds, 3, e.Graphics.DpiX / 96.0);
        if (!SystemInformation.HighContrast && Theme.Current == "system")
        {
            using var light = new Pen(Theme.Blend(Theme.Selection, Color.White, .18));
            using var dark = new Pen(Theme.Blend(Theme.Selection, Color.Black, .18));
            e.Graphics.DrawLine(e.Item.Pressed ? dark : light, bounds.Left, bounds.Top, bounds.Right, bounds.Top);
            e.Graphics.DrawLine(e.Item.Pressed ? light : dark, bounds.Left, bounds.Bottom - 1, bounds.Right, bounds.Bottom - 1);
        }
    }
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = !e.Item.Enabled ? SystemColors.GrayText : SystemInformation.HighContrast
            ? e.Item.Selected ? SystemColors.HighlightText : SystemColors.MenuText
            : e.Item.Selected ? Theme.ReadableForeground(Theme.Text, Theme.Selection) : Theme.Text;
        var rootOwner = e.Item.Owner as MenuStrip;
        bool rootCategory = rootOwner is not null && e.Item.Tag is ActionMenuBranch;
        if (rootCategory)
        {
            int pad = (int)Math.Round(12 * rootOwner!.DeviceDpi / 96.0);
            int iconWidth = rootOwner!.ImageScalingSize.Width;
            int left = pad + iconWidth + pad;
            TextRenderer.DrawText(e.Graphics, e.Item.AccessibleName ?? (e.Text ?? "").Replace("&&", "&"), e.TextFont,
                new Rectangle(left, 0, Math.Max(1, e.Item.Width - left - pad * 3), e.Item.Height), e.TextColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(e.Graphics, "›", e.TextFont, new Rectangle(e.Item.Width - pad * 2, 0, pad * 2, e.Item.Height), e.TextColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            return;
        }
        base.OnRenderItemText(e);
    }
    protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
    {
        if (e.Item.Owner is MenuStrip owner && e.Item.Tag is ActionMenuBranch && e.Image is not null)
        {
            int pad = (int)Math.Round(12 * owner.DeviceDpi / 96.0);
            var size = owner.ImageScalingSize;
            e.Graphics.DrawImage(e.Image, new Rectangle(pad, (e.Item.Height - size.Height) / 2, size.Width, size.Height));
            return;
        }
        base.OnRenderItemImage(e);
    }
    sealed class PaletteMenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => SystemInformation.HighContrast ? SystemColors.Menu : Theme.Surface;
        public override Color ImageMarginGradientBegin => ToolStripDropDownBackground;
        public override Color ImageMarginGradientMiddle => ToolStripDropDownBackground;
        public override Color ImageMarginGradientEnd => ToolStripDropDownBackground;
        public override Color MenuBorder => SystemInformation.HighContrast ? SystemColors.MenuText : Theme.Border;
        public override Color MenuItemBorder => MenuBorder;
        public override Color MenuItemSelected => SystemInformation.HighContrast ? SystemColors.Highlight : Theme.Selection;
    }
}
