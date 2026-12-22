using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using CtxDrop.Core;

namespace CtxDrop.Desktop;

public sealed partial class MainWindow
{
    RecoveryPreview? _recoveryPreview;
    Dictionary<string,DropAction> _recoveryActions=new(StringComparer.OrdinalIgnoreCase);
    Control RecoveryPanel()
    {
        _savedRuns.ItemTemplate=new FuncDataTemplate<SavedRunView>((view,_)=>new StackPanel(){Margin=new Thickness(6),Spacing=4,Children={new TextBlock(){Text=view?.Title,FontWeight=Avalonia.Media.FontWeight.SemiBold,TextWrapping=Avalonia.Media.TextWrapping.Wrap},new TextBlock(){Text=view?.Summary,FontSize=12,TextWrapping=Avalonia.Media.TextWrapping.Wrap}}});
        _savedRuns.SelectionChanged+=(_,_)=>{_retryUncertain.IsChecked=false;UpdateRecoverySelection();};
        _retryUncertain.IsCheckedChanged+=(_,_)=>UpdateRecoverySelection();
        _resume.Click+=async(_,_)=>await ResumeSavedAsync();
        _discard.Click+=(_,_)=>
        {
            if(_runCancel is not null||_savedRuns.SelectedItem is not SavedRunView view)return;
            if(!PendingRuns.Remove(view.Run.Id))_recoveryInfo.Text="CtxDrop cannot remove the saved record. Check the settings folder.";
            else{_status.Text="Saved record discarded. Source and output files were not deleted.";RefreshRecovery();}
        };
        var details=new StackPanel(){Spacing=14,Children={new TextBlock(){Text="Review Remaining Work",FontSize=20},_recoveryInfo,_retryUncertain,new TextBlock(){Text="Discard removes only the saved record. Unselected files stay pending.",TextWrapping=Avalonia.Media.TextWrapping.Wrap},new StackPanel(){Orientation=Orientation.Horizontal,Spacing=8,Children={_discard,_resume}}}};
        var columns=new Grid(){ColumnDefinitions=new ColumnDefinitions("3*,4*"),ColumnSpacing=18,Margin=new Thickness(16)};
        columns.Children.Add(_savedRuns);var scroll=new ScrollViewer(){Content=details};Grid.SetColumn(scroll,1);columns.Children.Add(scroll);
        return columns;
    }
    void RefreshRecovery()
    {
        string? selected=(_savedRuns.SelectedItem as SavedRunView)?.Run.Id;
        _recoveryActions=Automation.RunnableActions(_settings).GroupBy(a=>a.Id,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.First(),StringComparer.OrdinalIgnoreCase);
        var views=PendingRuns.Load().OrderByDescending(r=>r.CreatedUtc).Select(r=>new SavedRunView(r,
            _recoveryActions.TryGetValue(r.ActionId,out var a)?a.Title:"Unavailable action",
            $"{r.Paths.Count} {(r.Paths.Count==1?"file":"files")} · {r.CreatedUtc.ToLocalTime():g}\n"+string.Join(", ",r.Paths.Take(3).Select(Path.GetFileName)))).ToArray();
        _savedRuns.ItemsSource=views;
        _savedRuns.SelectedItem=views.FirstOrDefault(v=>v.Run.Id==selected)??views.FirstOrDefault();
        UpdateRecoverySelection();
    }
    void UpdateRecoverySelection()
    {
        _resume.IsEnabled=false;_discard.IsEnabled=false;_retryUncertain.IsEnabled=false;
        if(_savedRuns.SelectedItem is not SavedRunView view){_recoveryPreview=null;_recoveryInfo.Text="There are no saved runs. Work never starts automatically.";return;}
        _discard.IsEnabled=_runCancel is null;
        try
        {
            var preview=DesktopRecovery.Preview(view.Run,_settings,RunHistory.Load());_recoveryPreview=preview;
            if(preview.Refusal is {} reason){_recoveryInfo.Text=reason;return;}
            var plan=preview.Plan!;
            _recoveryInfo.Text=$"{plan.Skipped.Count} complete files will be skipped.\n{plan.ToRun.Count} files remain.\n{plan.Changed.Count} files changed since the saved run.\n{plan.Uncertain.Count} files need review before retry."
                +(preview.HasJournal?"":"\nThere is no result record. Choose to retry uncertain files only if you want to repeat work that can already be complete.")
                +(view.Run.OutputDirectory is {} output?"\nOutput: "+output:"\nOutput: beside source files.");
            _retryUncertain.IsEnabled=plan.Uncertain.Count>0&&_runCancel is null;
            _resume.IsEnabled=_runCancel is null&&DesktopRecovery.Choose(preview,_retryUncertain.IsChecked==true).Count>0;
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException){_recoveryInfo.Text="CtxDrop cannot prepare this saved run: "+e.Message;}
    }
    async Task ResumeSavedAsync()
    {
        if(_runCancel is not null||_recoveryPreview is not {} preview||preview.Refusal is not null)return;
        var paths=DesktopRecovery.Choose(preview,_retryUncertain.IsChecked==true).ToArray();
        if(paths.Length==0)return;
        await ReceiveAsync(paths);
        _search.Text="";RefreshPage();
        var leaf=MenuLeaves(_menuTree).FirstOrDefault(l=>l.Action.Id==preview.Pending.ActionId);
        if(leaf is null||!leaf.Enabled){_status.Text=leaf?.UnavailableReason??"The saved action cannot use these files now.";return;}
        SelectMenuAction(leaf);
        _output.Text=preview.Pending.OutputDirectory??"";
        _resuming=DesktopRecovery.ForResume(preview);_tabs.SelectedIndex=0;
        try {await RunAsync();}
        finally {_resuming=null;}
    }
    void RefreshHistory()
    {
        if(_historyLines.Count>0)return;
        foreach(var run in RunHistory.Load().OrderByDescending(r=>r.StartedUtc).Take(50))
        {
            var outputs=run.Files.SelectMany(f=>f.Outputs).Take(5);
            _historyLines.Add($"{run.StartedUtc.ToLocalTime():g} · {run.ActionTitle}\n{run.Files.Count} {(run.Files.Count==1?"file":"files")} · {run.Files.Count(f=>f.State==RunFileState.Done)} complete"
                +(run.RequiresPrivateInput?"\nPrivate input was not saved. Start this action again to enter it.":"")+"\n"+string.Join("\n",outputs));
        }
        _history.ItemsSource=_historyLines.ToArray();
    }
    sealed record SavedRunView(PendingRun Run,string Title,string Summary){public override string ToString()=>Title+" · "+Summary;}
}
