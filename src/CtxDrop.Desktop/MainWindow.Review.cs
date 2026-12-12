using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using CtxDrop.Core;

namespace CtxDrop.Desktop;

public sealed partial class MainWindow
{
    async Task<bool> ConfirmSourceChangesAsync(DropAction action,string[] selectedPaths)
    {
        var registry=Automation.RunnableActions(_settings).GroupBy(a=>a.Id,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.First(),StringComparer.OrdinalIgnoreCase);
        if(!EffectLine.ChangesOriginals(action,registry))return true;
        var (items,_,_)=Automation.Inspect(selectedPaths,_settings);var targets=action.Targets(items);
        var dialog=new Window(){Title="Review Source Changes",Width=480,Height=330,MinWidth=360,MinHeight=260,WindowStartupLocation=WindowStartupLocation.CenterOwner,CanResize=true};
        var run=new Button(){Content="Run",MinWidth=90};run.Click+=(_,_)=>dialog.Close(true);
        var cancel=new Button(){Content="Cancel",IsCancel=true,IsDefault=true,MinWidth=90};cancel.Click+=(_,_)=>dialog.Close(false);
        dialog.Content=new Grid(){Margin=new Thickness(18),RowDefinitions=new RowDefinitions("Auto,*,Auto"),RowSpacing=14,Children={
            At(new TextBlock(){Text="This action can change the original files.",FontSize=18,TextWrapping=Avalonia.Media.TextWrapping.Wrap},0),
            At(new ScrollViewer(){Content=new TextBlock(){Text=EffectLine.For(action,targets.Count,_settings.OutputLocation,registry)+"\n\n"+string.Join("\n",targets.Take(12).Select(i=>i.Name)),TextWrapping=Avalonia.Media.TextWrapping.Wrap}},1),
            At(new StackPanel(){Orientation=Orientation.Horizontal,Spacing=10,HorizontalAlignment=HorizontalAlignment.Right,Children={cancel,run}},2)}};
        _reviewing=true;
        try{return await dialog.ShowDialog<bool>(this);}
        finally{_reviewing=false;}
    }
}
