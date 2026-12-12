using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using CtxDrop.Core;
using CtxDrop.Domain;

namespace CtxDrop.Desktop;

/// <summary>Optional local floating target. Geometry is logical; placement is clamped in physical screen coordinates.</summary>
sealed class FloatingDropWindow : Window
{
    readonly Settings settings;
    readonly Action<string> notice;
    DesktopSurfaces? surface;
    int wheelRemainder;
    public FloatingDropWindow(Settings settings,Action<string[]> receive,Action<string> notice)
    {
        this.settings=settings;this.notice=notice;
        Title="CtxDrop Floating Target";WindowDecorations=WindowDecorations.None;ShowInTaskbar=false;ShowActivated=false;
        CanResize=false;CanMinimize=false;Topmost=settings.DropTarget.AlwaysOnTop;
        Width=settings.DropTarget.Width;Height=settings.DropTarget.Height;
        var label=new TextBlock(){Text="⇩\nDrop Files",FontSize=14,TextAlignment=Avalonia.Media.TextAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        var face=new Border(){CornerRadius=new CornerRadius(10),Padding=new Thickness(6),Child=label};Content=face;
        AutomationProperties.SetName(this,"CtxDrop floating file drop target");
        ToolTip.SetTip(face,"Drop files here. Ctrl + wheel resizes an unlocked Tile. Drag to move; right-click for options.");
        DragDrop.SetAllowDrop(face,true);
        face.AddHandler(DragDrop.DragOverEvent,(_,e)=>{e.DragEffects=e.DataTransfer.Contains(DataFormat.File)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;});
        face.AddHandler(DragDrop.DropEvent,(_,e)=>{if(e.DataTransfer.TryGetFiles() is {} files)receive(files.Select(f=>f.TryGetLocalPath()).OfType<string>().ToArray());e.Handled=true;});
        PointerPressed+=(_,e)=>{if(!settings.DropTarget.Locked&&e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)BeginMoveDrag(e);};
        PointerReleased+=(_,_)=>Save();
        PointerWheelChanged+=(_,e)=>
        {
            bool ctrl=e.KeyModifiers.HasFlag(KeyModifiers.Control);
            if(!ctrl)return;
            var resized=FloatingTargetResize.Apply(settings.DropTarget.Width,settings.DropTarget.Height,(int)Math.Round(e.Delta.Y*120),wheelRemainder,
                !settings.DropTarget.Locked&&settings.DropTarget.Style==DropBoxStyle.Tile,DropBoxStyle.MinSize,DropBoxStyle.MaxSize);
            wheelRemainder=resized.Remainder;
            if(resized.Changed){settings.DropTarget.Width=resized.Width;settings.DropTarget.Height=resized.Height;ClampSize(center:true);Save();}
            e.Handled=true;
        };
        var hide=new MenuItem(){Header="Hide Target"};hide.Click+=(_,_)=>Close();
        var locked=new MenuItem(){Header="Lock Position and Size",IsChecked=settings.DropTarget.Locked,ToggleType=MenuItemToggleType.CheckBox};
        locked.Click+=(_,_)=>{settings.DropTarget.Locked=locked.IsChecked;Save();};
        face.ContextMenu=new ContextMenu(){ItemsSource=new object[]{locked,new Separator(),hide}};
        Opened+=(_,_)=>
        {
            if(settings.DropTarget.X is {} x&&settings.DropTarget.Y is {} y)Position=new(x,y);
            else if(Screens.Primary is {} screen)Position=new(screen.WorkingArea.Right-(int)(Width*screen.Scaling)-24,screen.WorkingArea.Bottom-(int)(Height*screen.Scaling)-24);
            ClampSize(false);surface=new(this,()=>settings.Theme=="contrast",face);Screens.Changed+=DisplayChanged;
        };
        ScalingChanged+=(_,_)=>ClampSize(false);
        Closing+=(_,_)=>Save();
        Closed+=(_,_)=>{surface?.Dispose();Screens.Changed-=DisplayChanged;};
    }
    void DisplayChanged(object? sender,EventArgs e)=>ClampSize(false);
    public void RefreshAppearance()=>surface?.Refresh();
    void ClampSize(bool center)
    {
        var screen=Screens.ScreenFromPoint(Position)??Screens.Primary;if(screen is null)return;
        double scale=screen.Scaling>0?screen.Scaling:1;
        double oldWidth=Width*scale,oldHeight=Height*scale;
        double width=Math.Min(settings.DropTarget.Width,screen.WorkingArea.Width/scale),height=Math.Min(settings.DropTarget.Height,screen.WorkingArea.Height/scale);
        double x=Position.X+(center?(oldWidth-width*scale)/2:0),y=Position.Y+(center?(oldHeight-height*scale)/2:0);
        Width=width;Height=height;
        Position=new((int)Math.Clamp(x,screen.WorkingArea.X,screen.WorkingArea.Right-Math.Ceiling(width*scale)),(int)Math.Clamp(y,screen.WorkingArea.Y,screen.WorkingArea.Bottom-Math.Ceiling(height*scale)));
    }
    void Save()
    {
        ClampSize(false);settings.DropTarget.X=Position.X;settings.DropTarget.Y=Position.Y;
        var error=SettingsStore.Update(s=>{s.DropTarget.Width=settings.DropTarget.Width;s.DropTarget.Height=settings.DropTarget.Height;s.DropTarget.X=Position.X;s.DropTarget.Y=Position.Y;s.DropTarget.Locked=settings.DropTarget.Locked;});
        if(error is not null)notice(error);
    }
}
