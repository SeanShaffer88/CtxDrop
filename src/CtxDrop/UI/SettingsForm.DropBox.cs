namespace CtxDrop.UI;

internal sealed partial class SettingsForm
{
    SettingsPage BuildDropBox(Control styles, Control size, Control switches) =>
        new SettingsPage(Loc.T("settings.dropBox", "Drop Box"))
            .Add(Loc.T("settings.behavior", "Behavior"),
                Labeled(Loc.T("target.style", "Drop &box style"), styles),
                Labeled(Loc.T("settings.size", "Si&ze"), size),
                Labeled(Loc.T("target.tileOpacity", "Tile &Opacity"), _opacity), switches);
}
