using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;

namespace CtxDrop.Desktop;

/// <summary>Subtle raised surfaces derived from the active system/theme resources; no polling.</summary>
sealed class DesktopSurfaces : IDisposable
{
    readonly Window window;
    readonly Border[] surfaces;
    readonly Func<bool> explicitContrast;
    readonly IPlatformSettings? platform;
    readonly EventHandler themeChanged;
    readonly EventHandler<PlatformColorValues> colorsChanged;
    bool disposed;
    public DesktopSurfaces(Window window,Func<bool> explicitContrast,params Border[] surfaces)
    {
        this.window=window;this.surfaces=surfaces;this.explicitContrast=explicitContrast;platform=Application.Current?.PlatformSettings;
        themeChanged=(_,_)=>Refresh();colorsChanged=(_,_)=>Dispatcher.UIThread.Post(Refresh);
        window.ActualThemeVariantChanged+=themeChanged;
        if(platform is not null)platform.ColorValuesChanged+=colorsChanged;
        Refresh();
    }
    public void Refresh()
    {
        if(disposed)return;
        bool dark=window.ActualThemeVariant==ThemeVariant.Dark;
        bool contrast=explicitContrast()||platform?.GetColorValues().ContrastPreference==ColorContrastPreference.High;
        Color ColorFor(string key,Color fallback)=>window.TryFindResource(key,out var value)&&value is ISolidColorBrush brush?brush.Color:fallback;
        var background=ColorFor("SystemControlBackgroundAltHighBrush",dark?Color.Parse("#30353B"):Color.Parse("#F0F2F5"));
        var outline=ColorFor("SystemControlForegroundBaseMediumLowBrush",dark?Color.Parse("#68737D"):Color.Parse("#9BA6B1"));
        foreach(var surface in surfaces)
        {
            surface.BorderBrush=new SolidColorBrush(outline);surface.BorderThickness=new Thickness(1);
            surface.Background=contrast?new SolidColorBrush(background):new LinearGradientBrush()
            {
                StartPoint=RelativePoint.TopLeft,EndPoint=new RelativePoint(0,1,RelativeUnit.Relative),
                GradientStops=[new(Blend(background,Colors.White,dark?.045:.28),0),new(background,.12),new(Blend(background,Colors.Black,.055),1)]
            };
            surface.BoxShadow=contrast?default:new BoxShadows(new BoxShadow(){OffsetX=0,OffsetY=2,Blur=5,Color=Color.FromArgb(35,0,0,0)});
        }
    }
    static Color Blend(Color a,Color b,double amount)=>Color.FromArgb(255,(byte)Math.Round(a.R*(1-amount)+b.R*amount),(byte)Math.Round(a.G*(1-amount)+b.G*amount),(byte)Math.Round(a.B*(1-amount)+b.B*amount));
    public void Dispose()
    {
        disposed=true;
        window.ActualThemeVariantChanged-=themeChanged;
        if(platform is not null)platform.ColorValuesChanged-=colorsChanged;
    }
}
