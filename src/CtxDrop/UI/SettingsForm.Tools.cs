namespace CtxDrop.UI;

internal sealed partial class SettingsForm
{
    SettingsPage BuildTools(params Control[] aiButtons)
    {
        return new SettingsPage(Loc.T("settings.tools", "Tools"))
            .Add("FFmpeg", _ffmpeg)
            .Add(Loc.T("target.ai", "A&I Tools"), [..aiButtons, _aiStatus]);
    }
}
