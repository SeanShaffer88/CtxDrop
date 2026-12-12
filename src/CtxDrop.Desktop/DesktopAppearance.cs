using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using CtxDrop.Core;
namespace CtxDrop.Desktop;
/// <summary>System appearance by default; fixed saved choices and custom accents remain explicit overrides.</summary>
public static class DesktopAppearance
{
    public static void Apply(Application app,Settings settings)
    {
        app.RequestedThemeVariant=settings.Theme switch {"light"=>ThemeVariant.Light,"dark" or "amoled" or "graphite" or "neon" or "industrial" or "contrast"=>ThemeVariant.Dark,_=>ThemeVariant.Default};
        var theme=app.Styles.OfType<FluentTheme>().FirstOrDefault();
        if(theme is null)return;
        Color? accent=Color.TryParse(settings.Accent,out var custom)?custom:settings.Theme switch {"neon"=>Color.Parse("#FF2BD6"),"industrial"=>Color.Parse("#E7A94A"),"contrast"=>Colors.Yellow,_=>null};
        if(accent is {} color)
        {
            theme.Palettes[ThemeVariant.Light]=new ColorPaletteResources(){Accent=color};
            theme.Palettes[ThemeVariant.Dark]=new ColorPaletteResources(){Accent=color};
        }
        else {theme.Palettes.Remove(ThemeVariant.Light);theme.Palettes.Remove(ThemeVariant.Dark);}
    }
    /// <summary>Chooses the higher-contrast black or white foreground using relative luminance.</summary>
    public static Color OnAccent(Color color)
    {
        static double Linear(byte b){double c=b/255.0;return c<=.04045?c/12.92:Math.Pow((c+.055)/1.055,2.4);}
        double luminance=.2126*Linear(color.R)+.7152*Linear(color.G)+.0722*Linear(color.B);
        return (luminance+.05)/.05 >= 1.05/(luminance+.05)?Colors.Black:Colors.White;
    }
}
