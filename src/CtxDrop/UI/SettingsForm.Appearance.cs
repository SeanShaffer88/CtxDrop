namespace CtxDrop.UI;

internal sealed partial class SettingsForm
{
    SettingsPage BuildAppearance(Control popupThemes, Control tileThemes, Control accent, Control preview)
    {
        popupThemes.AccessibleName = Loc.T("settings.popupTheme", "&Popup theme").Replace("&", "");
        tileThemes.AccessibleName = Loc.T("settings.tileTheme", "&Tile theme").Replace("&", "");
        var selector = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        var menus = new RadioButton { Appearance = Appearance.Button, AutoSize = true,
            Text = Loc.T("settings.menusWindows", "Menus && Windows"), Checked = true };
        var tile = new RadioButton { Appearance = Appearance.Button, AutoSize = true,
            Text = Loc.T("settings.dropBoxTheme", "Drop Box Theme") };
        selector.Controls.AddRange([menus, tile]);
        var themes = new Panel { Height = 115, Width = 240 };
        themes.Controls.AddRange([popupThemes, tileThemes]);
        popupThemes.Location = tileThemes.Location = Point.Empty;
        tileThemes.Visible = false;
        void SelectThemes(bool showTile)
        {
            RestoreTransientPreview();
            popupThemes.Visible = !showTile;
            tileThemes.Visible = showTile;
            QueuePageLayout();
        }
        menus.CheckedChanged += (_, _) => { if (menus.Checked) SelectThemes(false); };
        tile.CheckedChanged += (_, _) => { if (tile.Checked) SelectThemes(true); };
        themes.Layout += (_, _) =>
        {
            var preferred = (tile.Checked ? tileThemes : popupThemes).GetPreferredSize(Size.Empty);
            if (themes.Size != preferred) themes.Size = preferred;
        };
        _sharedPreview = preview;
        var styles = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        styles.Controls.AddRange([selector, themes]);
        return new SettingsPage(Loc.T("settings.appearance", "Appearance"))
            .Add(Loc.T("settings.styles", "Styles"), styles)
            .Add(Loc.T("settings.color", "Color"), [accent, .._glassRows,
                Labeled(Loc.T("target.language", "L&anguage"), _language)]);
    }

    void RestoreTransientPreview()
    {
        _hoverTileTheme = _hoverStyle = null;
        _target.RestoreAppearance();
        PaintSelf(Theme.For(Theme.Current));
        RefreshPreview();
    }
}
