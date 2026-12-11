using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Automation;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using CtxDrop.Core;
using CtxDrop.Platform;
namespace CtxDrop.Desktop;

/// <summary>Portable desktop composition over the same registry, parameters and automation pipeline as CLI/MCP.</summary>
public sealed class MainWindow : Window
{
    readonly Settings _settings;
    readonly TextBox _search=new(){PlaceholderText="Search actions",MinWidth=180};
    readonly ListBox _actions=new(){MinHeight=160};
    readonly StackPanel _parameters=new(){Spacing=8};
    readonly TextBlock _selection=new(){Text="Choose files or drop them here.",TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    readonly TextBlock _status=new(){Text="Ready",TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    readonly Button _run=new(){Content="Run Action",MinWidth=124};
    readonly Button _cancel=new(){Content="Cancel",IsEnabled=false};
    readonly Button _reveal=new(){Content="Open Output Folder",IsEnabled=false};
    readonly TextBlock _pageLabel=new();
    readonly Dictionary<string,Func<string>> _values=new(StringComparer.Ordinal);
    readonly TextBox _output=new(){PlaceholderText="Beside source files"};
    readonly ListBox _history=new();
    readonly List<string> _historyLines=[];
    List<DropAction> _available=[];
    string[] _paths=[];
    int _page;
    const int PageSize=6;
    CancellationTokenSource? _runCancel;
    string? _lastOutput;

    public MainWindow()
    {
        (_settings,var warning)=SettingsStore.Load();
        Title="CtxDrop";Width=820;Height=640;MinWidth=600;MinHeight=480;
        AutomationProperties.SetName(_search,"Search actions");AutomationProperties.SetName(_actions,"Actions");
        var itemAccessibility=new Style(selector=>selector.OfType<ListBoxItem>());
        itemAccessibility.Setters.Add(new Setter(AutomationProperties.NameProperty,new Binding("Title")));
        _actions.Styles.Add(itemAccessibility);
        _run.Classes.Add("accent");
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        var choose=new Button(){Content="Choose Files…"};choose.Click+=async(_,_)=>await ChooseFilesAsync();
        var folder=new Button(){Content="Choose Folder…"};folder.Click+=async(_,_)=>{var result=await StorageProvider.OpenFolderPickerAsync(new(){AllowMultiple=true,Title="Choose folders"});Receive(result.Select(x=>x.TryGetLocalPath()).OfType<string>().ToArray());};
        var drop=new Border(){Padding=new Thickness(16),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(4),Child=new StackPanel(){Spacing=10,Children={new TextBlock(){Text="Drop Files Here",FontSize=20,FontWeight=Avalonia.Media.FontWeight.SemiBold},_selection,new StackPanel(){Orientation=Orientation.Horizontal,Spacing=8,Children={choose,folder}}}}};
        DragDrop.SetAllowDrop(drop,true);
        drop.AddHandler(DragDrop.DragOverEvent,(_,e)=>{e.DragEffects=e.DataTransfer.Contains(DataFormat.File)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;});
        drop.AddHandler(DragDrop.DropEvent,(_,e)=>{if(e.DataTransfer.TryGetFiles() is {} files)Receive(files.Select(f=>f.TryGetLocalPath()).OfType<string>().ToArray());e.Handled=true;});
        _search.TextChanged+=(_,_)=>{_page=0;RefreshPage();};
        _actions.ItemTemplate=new FuncDataTemplate<DropAction>((action,_)=>new StackPanel(){Margin=new Thickness(4),Spacing=2,Children={new TextBlock(){Text=action?.Title,FontWeight=Avalonia.Media.FontWeight.SemiBold},new TextBlock(){Text=action?.DetailText??action?.Section,FontSize=12,Opacity=.8,TextWrapping=Avalonia.Media.TextWrapping.Wrap}}});
        _actions.SelectionChanged+=(_,_)=>BuildParameters();
        _actions.DoubleTapped+=async(_,_)=>await RunAsync();
        var previous=new Button(){Content="Previous"};previous.Click+=(_,_)=>{if(_page>0){_page--;RefreshPage();}};
        var next=new Button(){Content="Next"};next.Click+=(_,_)=>{_page++;RefreshPage();};
        var navigation=new StackPanel(){Orientation=Orientation.Horizontal,Spacing=8,Children={previous,next,_pageLabel}};
        var actionGrid=new Grid(){ColumnDefinitions=new ColumnDefinitions("3*,2*"),ColumnSpacing=16};
        actionGrid.Children.Add(new Grid(){RowDefinitions=new RowDefinitions("Auto,*,Auto"),RowSpacing=10,Children={At(_search,0),At(_actions,1),At(navigation,2)}});
        var parameters=new ScrollViewer(){Content=_parameters,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled};Grid.SetColumn(parameters,1);actionGrid.Children.Add(parameters);
        _run.Click+=async(_,_)=>await RunAsync();_cancel.Click+=(_,_)=>_runCancel?.Cancel();
        _reveal.Click+=(_,_)=>{if(_lastOutput is not null)try{PlatformServices.Current.RevealInFileManager(_lastOutput);}catch(Exception e){_status.Text=e.Message;}};
        var commands=new StackPanel(){Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=8,Children={_reveal,_cancel,_run}};
        var content=new Grid(){RowDefinitions=new RowDefinitions("Auto,*,Auto,Auto"),RowSpacing=14,Margin=new Thickness(16),Children={At(drop,0),At(actionGrid,1),At(_status,2),At(commands,3)}};
        var tabs=new TabControl(){ItemsSource=new TabItem[]{new(){Header="Actions",Content=content},new(){Header="Recent Runs",Content=_history},new(){Header="Settings",Content=SettingsPanel()}}};
        Content=tabs;
        KeyDown+=async(_,e)=>{if(e.Key==Key.Escape){_runCancel?.Cancel();e.Handled=true;}else if(e.Key==Key.Enter&&e.KeyModifiers==KeyModifiers.Control){await RunAsync();e.Handled=true;}};
        Opened+=(_,_)=>{RestorePlacement();PortablePlatformServices.ClipboardWriter=text=>Dispatcher.UIThread.Post(async()=>{if(Clipboard is {} clipboard){ var data=new DataTransfer(); data.Add(DataTransferItem.Create(DataFormat.Text,text)); try {await clipboard.SetDataAsync(data);} catch(Exception e){_status.Text="Cannot copy to clipboard: "+e.Message;} }});if(warning is not null)_status.Text=warning;};
        Closing+=(_,e)=>{if(_runCancel is not null){e.Cancel=true;_runCancel.Cancel();_status.Text="Cancelling the running action. Close the window after it stops.";return;}SavePlacement();};
        Closed+=(_,_)=>PortablePlatformServices.ClipboardWriter=null;
    }
    static T At<T>(T control,int row)where T:Control{Grid.SetRow(control,row);return control;}
    async Task ChooseFilesAsync()
    {
        var files=await StorageProvider.OpenFilePickerAsync(new(){AllowMultiple=true,Title="Choose files"});
        if(files.Count>0)Receive(files.Select(f=>f.TryGetLocalPath()).OfType<string>().ToArray());
    }
    public void Receive(string[] paths)
    {
        if(paths.Length==0){Show();Activate();return;}
        if(_runCancel is not null){_status.Text="Wait for the current action or cancel it before selecting new files.";return;}
        _paths=paths;_page=0;
        try
        {
            var (items,problems,truncated)=Automation.Inspect(paths,_settings);
            _selection.Text=$"{items.Count} {(items.Count==1?"file":"files")} selected: "+string.Join(", ",items.Take(3).Select(i=>i.Name))+(items.Count>3?"…":"")+(truncated?" · selection limit reached":"");
            _available=Automation.RunnableActions(_settings).Where(a=>a.Targets(items).Count>0).ToList();
            _status.Text=problems.Count>0?string.Join("\n",problems.Take(3)):"Choose an action. Output stays beside the source unless you choose a folder.";
            RefreshPage();Show();Activate();
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException){_status.Text=e.Message;}
    }
    void RefreshPage()
    {
        var query=_search.Text?.Trim()??"";
        var list=_available.Where(a=>query.Length==0||a.Title.Contains(query,StringComparison.CurrentCultureIgnoreCase)||a.Section.Contains(query,StringComparison.CurrentCultureIgnoreCase)).ToList();
        int pages=Math.Max(1,(list.Count+PageSize-1)/PageSize);_page=Math.Clamp(_page,0,pages-1);
        _actions.ItemsSource=list.Skip(_page*PageSize).Take(PageSize).ToArray();
        _actions.SelectedIndex=list.Count>0?0:-1;
        _pageLabel.Text=$"Page {_page+1} of {pages} · {list.Count} actions";
        _run.IsEnabled=list.Count>0&&_runCancel is null;
    }
    void BuildParameters()
    {
        _parameters.Children.Clear();_values.Clear();
        if(_actions.SelectedItem is not DropAction action)return;
        _parameters.Children.Add(new TextBlock(){Text=action.Title,FontSize=16,FontWeight=Avalonia.Media.FontWeight.SemiBold,TextWrapping=Avalonia.Media.TextWrapping.Wrap});
        foreach(var p in action.Params)
        {
            _parameters.Children.Add(new TextBlock(){Text=p.Label});
            string value=_settings.LastParams.TryGetValue(action.Id,out var saved)&&saved.TryGetValue(p.Key,out var v)?v:p.Default;
            if(p.Kind==ParamKind.Bool){var field=new CheckBox(){Content=p.Label,IsChecked=value=="true"};AutomationProperties.SetName(field,p.Label);_parameters.Children.Add(field);_values[p.Key]=()=>field.IsChecked==true?"true":"false";}
            else if(p.Choices is {} choices){var entries=choices.Select(c=>new Choice(c,p.ChoiceLabel(c))).ToArray();var field=new ComboBox(){ItemsSource=entries,SelectedItem=entries.FirstOrDefault(c=>c.Value==value)??entries.FirstOrDefault(),HorizontalAlignment=HorizontalAlignment.Stretch};AutomationProperties.SetName(field,p.Label);_parameters.Children.Add(field);_values[p.Key]=()=>((Choice?)field.SelectedItem)?.Value??p.Default;}
            else{var field=new TextBox(){Text=value,PlaceholderText=p.Hint??p.Default};AutomationProperties.SetName(field,p.Label);_parameters.Children.Add(field);_values[p.Key]=()=>field.Text??"";}
        }
        if(action.Params.Count==0)_parameters.Children.Add(new TextBlock(){Text="No options needed.",Opacity=.8});
    }
    async Task RunAsync()
    {
        if(_runCancel is not null||_actions.SelectedItem is not DropAction action||_paths.Length==0)return;
        if(action.Instant is {} instant)
        {
            try {var (items,_,_)=Automation.Inspect(_paths,_settings);instant(action.Targets(items));_status.Text="Complete.";}
            catch(Exception e){_status.Text=e.Message;}
            return;
        }
        Dictionary<string,string> values=_values.ToDictionary(p=>p.Key,p=>p.Value());
        try {values=Automation.ResolveParams(action,values);}catch(Exception e)when(e is ArgumentException or AutomationException){_status.Text=e.Message;return;}
        _runCancel=new();_run.IsEnabled=false;_cancel.IsEnabled=true;_actions.IsEnabled=false;_parameters.IsEnabled=false;_status.Text="Running…";
        try
        {
            var progress=new Progress<string>(line=>_status.Text=line);
            var executionSettings=JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(_settings))!;
            if(string.IsNullOrWhiteSpace(_output.Text))executionSettings.OutputLocation="beside";
            var result=await Automation.RunAsync(new(action.Id,_paths,values,string.IsNullOrWhiteSpace(_output.Text)?null:_output.Text),executionSettings,progress,_runCancel.Token);
            string report=DescribeResult(result);
            _status.Text=report;
            _historyLines.Insert(0,$"{DateTime.Now:g} · {action.Title}\n{report}");if(_historyLines.Count>50)_historyLines.RemoveAt(50);_history.ItemsSource=_historyLines.ToArray();
            _lastOutput=FindFirstOutput(result);_reveal.IsEnabled=_lastOutput is not null;
            _settings.LastParams[action.Id]=values;var error=SettingsStore.Update(s=>s.LastParams[action.Id]=values);if(error is not null)_status.Text+=" "+error;
        }
        catch(OperationCanceledException){_status.Text="Cancelled. Incomplete output was discarded.";}
        catch(Exception e){_status.Text=e.Message;Log.Error("Portable desktop action failed",e);}
        finally{_runCancel.Dispose();_runCancel=null;_cancel.IsEnabled=false;_actions.IsEnabled=true;_parameters.IsEnabled=true;RefreshPage();}
    }
    public static string DescribeResult(System.Text.Json.Nodes.JsonObject result)
    {
        var rows=(result["results"] as System.Text.Json.Nodes.JsonArray)?.OfType<System.Text.Json.Nodes.JsonObject>().ToArray()??[];
        bool skipped=rows.Length>0&&rows.All(r=>r["status"]?.ToString()=="skipped");
        string heading=skipped?"Nothing to change.":result["ok"]?.GetValue<bool>()==true?"Complete.":"The action failed.";
        var messages=rows.Select(r=>r["message"]?.ToString()).Where(s=>!string.IsNullOrWhiteSpace(s)).Distinct().Take(5);
        var outputs=(result["outputs"] as System.Text.Json.Nodes.JsonArray)?.Select(o=>o?.ToString()).OfType<string>().Take(5)??[];
        return string.Join("\n",new[]{heading}.Concat(messages!).Concat(outputs.Select(p=>"Saved: "+p)));
    }
    static string? FindFirstOutput(System.Text.Json.Nodes.JsonNode node)
    {
        if(node is System.Text.Json.Nodes.JsonObject o){if(o["outputs"] is System.Text.Json.Nodes.JsonArray outputs)foreach(var v in outputs)if(v is System.Text.Json.Nodes.JsonValue value&&value.TryGetValue<string>(out var path)&&File.Exists(path))return path;foreach(var v in o.Select(p=>p.Value).OfType<System.Text.Json.Nodes.JsonNode>()){var found=FindFirstOutput(v);if(found is not null)return found;}}
        else if(node is System.Text.Json.Nodes.JsonArray a)foreach(var v in a.OfType<System.Text.Json.Nodes.JsonNode>()){var found=FindFirstOutput(v);if(found is not null)return found;}
        return null;
    }
    Control SettingsPanel()
    {
        var theme=new ComboBox(){ItemsSource=new[]{"system","light","dark","amoled","neon","industrial","contrast"},SelectedItem=_settings.Theme};
        var ffmpeg=new TextBox(){Text=_settings.FfmpegPath,PlaceholderText="Find FFmpeg on PATH"};
        var office=new TextBox(){Text=_settings.OfficePath,PlaceholderText="Find LibreOffice on PATH"};
        var save=new Button(){Content="Save Settings"};
        save.Click+=(_,_)=>
        {
            string selected=theme.SelectedItem?.ToString()??_settings.Theme;
            var error=SettingsStore.Update(s=>{s.Theme=selected;s.FfmpegPath=ffmpeg.Text;s.OfficePath=office.Text;});
            if(error is not null){_status.Text=error;return;}
            _settings.Theme=selected;_settings.FfmpegPath=ffmpeg.Text;_settings.OfficePath=office.Text;
            if(Application.Current is {} app) DesktopAppearance.Apply(app,_settings);
            _status.Text="Settings saved.";
        };
        return new ScrollViewer(){Content=new StackPanel(){Spacing=10,Margin=new Thickness(20),Children={new TextBlock(){Text="Appearance",FontSize=20},new TextBlock(){Text="System uses the operating system theme, accent and contrast colors."},theme,new TextBlock(){Text="Output folder (leave empty to save beside source files)"},_output,new TextBlock(){Text="FFmpeg path"},ffmpeg,new TextBlock(){Text="LibreOffice path"},office,save,new TextBlock(){Text="All processing is local. Optional tools run only when you select an action.",TextWrapping=Avalonia.Media.TextWrapping.Wrap}}}};
    }
    string StatePath=>Path.Combine(AppPaths.ConfigDir,"desktop-window.json");
    void RestorePlacement()
    {
        try
        {
            if(!File.Exists(StatePath)||new FileInfo(StatePath).Length>4096)return;
            var state=JsonSerializer.Deserialize<WindowPlacement>(File.ReadAllText(StatePath));if(state is null)return;
            var areas=Screens.All.Select(s=>new WorkingArea(s.WorkingArea.X,s.WorkingArea.Y,s.WorkingArea.Width,s.WorkingArea.Height,s.Scaling)).ToArray();
            var safe=WindowPlacementRules.Restore(state,areas);
            if(safe is null)return;
            Width=safe.Width;Height=safe.Height;Position=new PixelPoint(safe.X,safe.Y);WindowStartupLocation=WindowStartupLocation.Manual;
            if(safe.Maximized)WindowState=WindowState.Maximized;
        }
        catch(Exception e)when(e is IOException or JsonException or UnauthorizedAccessException){Log.Error("Restoring desktop placement failed",e);}
    }
    void SavePlacement()
    {
        try
        {
            if(WindowState==WindowState.Minimized)return;
            Directory.CreateDirectory(AppPaths.ConfigDir);
            var state=new WindowPlacement(Position.X,Position.Y,Width,Height,RenderScaling,WindowState==WindowState.Maximized);
            string temp=StatePath+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{File.WriteAllText(temp,JsonSerializer.Serialize(state));File.Move(temp,StatePath,true);}finally{if(File.Exists(temp))File.Delete(temp);}
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){Log.Error("Saving desktop placement failed",e);}
    }
    sealed record Choice(string Value,string Label){public override string ToString()=>Label;}
}
