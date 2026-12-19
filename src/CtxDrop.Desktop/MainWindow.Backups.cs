using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Layout;
using CtxDrop.Core;

namespace CtxDrop.Desktop;

public sealed partial class MainWindow
{
    readonly ListBox _backups=new();
    readonly TextBlock _backupReport=new(){TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    readonly Button _restore=new(){Content="Restore…",MinWidth=112,IsEnabled=false};
    BackupBatch[] _batches=[];

    Control BackupsPanel()
    {
        AutomationProperties.SetAutomationId(_restore, "RestoreSelectedBackup");
        _backups.SelectionChanged+=(_,_)=>UpdateBackupSelection();
        _restore.Click+=async(_,_)=>await RestoreSelectedAsync();
        var details=new StackPanel(){Spacing=14,Children={new TextBlock(){Text="Undo a Run",FontSize=20},_restore,_backupReport}};
        var columns=new Grid(){ColumnDefinitions=new ColumnDefinitions("3*,4*"),ColumnSpacing=18,Margin=new Thickness(16)};
        columns.Children.Add(_backups);var scroll=new ScrollViewer(){Content=details};Grid.SetColumn(scroll,1);columns.Children.Add(scroll);
        RefreshBackups();
        return columns;
    }
    void RefreshBackups()
    {
        _batches=BackupStore.List(_settings).ToArray();
        _backups.ItemsSource=_batches.Select(b=>$"{b.CreatedUtc.ToLocalTime():g} · {b.ActionTitle} · {b.Status}").ToArray();
        _backups.SelectedIndex=_batches.Length>0?0:-1;
        UpdateBackupSelection();
    }
    BackupBatch? SelectedBackup=>_backups.SelectedIndex>=0&&_backups.SelectedIndex<_batches.Length?_batches[_backups.SelectedIndex]:null;
    void UpdateBackupSelection()=>_restore.IsEnabled=_runCancel is null&&SelectedBackup is {Status:"completed"};
    async Task RestoreSelectedAsync()
    {
        if(_runCancel is not null||_reviewing||SelectedBackup is not {Status:"completed"} batch)return;
        var dialog=new Window(){Title="Restore Backup",Width=440,Height=240,MinWidth=360,MinHeight=220,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var restore=new Button(){Content="Restore",MinWidth=90};
        AutomationProperties.SetAutomationId(restore, "ConfirmRestoreBackup");
        restore.Click+=(_,_)=>dialog.Close(true);
        var cancel=new Button(){Content="Cancel",IsCancel=true,IsDefault=true,MinWidth=90};cancel.Click+=(_,_)=>dialog.Close(false);
        dialog.Content=new Grid(){Margin=new Thickness(18),RowDefinitions=new RowDefinitions("*,Auto"),RowSpacing=14,Children={
            At(new TextBlock(){Text=$"{batch.ActionTitle}\n\nRestore can replace files that this run changed with saved copies. It can delete files that this run made.",TextWrapping=Avalonia.Media.TextWrapping.Wrap},0),
            At(new StackPanel(){Orientation=Orientation.Horizontal,Spacing=10,HorizontalAlignment=HorizontalAlignment.Right,Children={cancel,restore}},1)}};
        _reviewing=true;
        try{if(!await dialog.ShowDialog<bool>(this))return;}
        finally{_reviewing=false;}
        string report;
        try{report=string.Join("\n",BackupStore.Restore(batch));}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){report=e.Message;Log.Error("Restore from the desktop stopped",e);}
        RefreshBackups();
        _backupReport.Text=report;
    }
}
