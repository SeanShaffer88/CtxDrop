using System.Collections.Specialized;
using System.Drawing.Drawing2D;

namespace CtxDrop.UI;
internal enum FileGlyph { Copy,Move,Rename,Properties,Delete }
internal sealed class FileIconButton(FileGlyph glyph):Button
{
    bool hover,pressed;
    protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
    protected override void OnMouseLeave(EventArgs e){hover=false;pressed=false;Invalidate();base.OnMouseLeave(e);}
    protected override void OnMouseDown(MouseEventArgs e){pressed=e.Button==MouseButtons.Left;Invalidate();base.OnMouseDown(e);}
    protected override void OnMouseUp(MouseEventArgs e){pressed=false;Invalidate();base.OnMouseUp(e);}
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;g.Clear(SystemInformation.HighContrast?SystemColors.Control:Theme.Surface);g.SmoothingMode=SmoothingMode.AntiAlias;
        Theme.PaintControlSurface(g,ClientRectangle,Theme.CurrentPalette,Theme.Accent,hover||pressed,pressed,DeviceDpi/96.0,SystemInformation.HighContrast);
        var color=!Enabled?SystemColors.GrayText:SystemInformation.HighContrast
            ?hover||pressed?SystemColors.HighlightText:SystemColors.ControlText
            :Theme.ReadableForeground(Theme.Text,hover||pressed?Theme.Selection:Theme.Surface);
        using var pen=new Pen(color,1.6f);using var brush=new SolidBrush(color);
        g.TranslateTransform(Width/2f-10,Height/2f-10);
        switch(glyph)
        {
            case FileGlyph.Copy:g.DrawRectangle(pen,7,2,10,12);g.DrawRectangle(pen,3,6,10,12);break;
            case FileGlyph.Move:g.DrawLines(pen,[new(2,6),new(2,17),new(18,17),new(18,6),new(10,6),new(8,3),new(2,3),new(2,6)]);g.DrawLine(pen,8,10,16,10);g.DrawLines(pen,[new(13,7),new(16,10),new(13,13)]);break;
            case FileGlyph.Rename:g.DrawLines(pen,[new(3,17),new(5,12),new(14,3),new(18,7),new(9,16),new(3,17)]);g.DrawLine(pen,12,5,16,9);break;
            case FileGlyph.Properties:g.DrawEllipse(pen,2,2,16,16);g.FillEllipse(brush,9,5,2,2);g.DrawLine(pen,10,9,10,15);break;
            case FileGlyph.Delete:g.DrawLine(pen,3,5,17,5);g.DrawRectangle(pen,5,7,10,11);g.DrawRectangle(pen,8,2,4,3);g.DrawLine(pen,8,9,8,15);g.DrawLine(pen,12,9,12,15);break;
        }
        g.ResetTransform();if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-4,-4));
    }
}

internal sealed partial class MenuForm
{
    readonly WindowsFileManagementPlatform _filePlatform=new();
    FileSelectionSnapshot _fileSelection=new([],[]);
    readonly FlowLayoutPanel _fileBar=new(){Dock=DockStyle.Left,AutoSize=true,WrapContents=false,Padding=new Padding(6,0,0,0)};
    readonly Dictionary<FileGlyph,FileIconButton> _fileButtons=[];
    bool _fileToolbarBusy,_fileOperationActive;
    FileManagementLedger? _fileLedger;
    void InitializeFileToolbar()
    {
        _hint.Visible=false;
        _footer.Controls.Remove(_hint);Disposed+=(_,_)=>_hint.Dispose();
        void Add(FileGlyph glyph,string name,Action run)
        {
            var button=new FileIconButton(glyph){Size=new Size(S(30),S(30)),Margin=new Padding(S(3),S(6),S(3),S(6)),AccessibleName=name,AccessibleRole=AccessibleRole.PushButton};
            _tip.SetToolTip(button,name);button.Click+=(_,_)=>run();_fileButtons.Add(glyph,button);_fileBar.Controls.Add(button);
        }
        Add(FileGlyph.Copy,Loc.T("files.copy","Copy files"),async()=>await CopySelectedFiles());
        Add(FileGlyph.Move,Loc.T("files.move","Move files"),async()=>await ShowMoveDestinations());
        Add(FileGlyph.Rename,Loc.T("files.rename","Rename files"),()=>RenameSelectedFiles());
        Add(FileGlyph.Properties,Loc.T("files.properties","Properties"),()=>ShowSelectedProperties());
        Add(FileGlyph.Delete,Loc.T("files.delete","Delete to Recycle Bin"),async()=>await DeleteSelectedFiles());
        _footer.Controls.Add(_fileBar);_fileBar.BringToFront();UpdateFileToolbar();
    }
    void UpdateFileToolbar()
    {
        bool idle=_phase==Phase.Menu&&!_fileToolbarBusy&&!_fileOperationActive;
        bool complete=_items.Count>0&&_fileSelection.Problems.Count==0&&_fileSelection.Files.Count==_items.Count;
        foreach(var (glyph,button) in _fileButtons)button.Enabled=idle&&(glyph==FileGlyph.Properties?_items.Count>0:complete)&&(glyph!=FileGlyph.Delete||_filePlatform.CanTrash);
    }
    void LayoutFileFooter(int availableWidth)
    {
        _hint.Visible=false;UpdateFileToolbar();
        foreach(var button in _fileButtons.Values){button.Size=new Size(S(30),S(30));button.Margin=new Padding(S(3),S(5),S(3),S(5));}
        int width=Math.Max(S(200),availableWidth);
        bool twoRows=_fileBar.GetPreferredSize(Size.Empty).Width+_buttons.GetPreferredSize(Size.Empty).Width>width;
        _fileBar.Dock=twoRows?DockStyle.Top:DockStyle.Left;_buttons.Dock=twoRows?DockStyle.Bottom:DockStyle.Right;
        _buttons.WrapContents=twoRows;
        _footer.Height=twoRows?_fileBar.GetPreferredSize(Size.Empty).Height+_buttons.GetPreferredSize(new Size(width,0)).Height:S(44);
    }
    async Task CopySelectedFiles()
    {
        if(_fileToolbarBusy||_phase!=Phase.Menu)return;_fileToolbarBusy=true;UpdateFileToolbar();
        try
        {
            var ct=_inspectionCancellation.Token;var problems=await Task.Run(()=>FileManagement.Validate(_fileSelection,_filePlatform,ct),ct);
            if(IsDisposed)return;if(problems.Count>0)throw new IOException(string.Join(Environment.NewLine,problems));
            var paths=new StringCollection();paths.AddRange(_items.Select(item=>item.Path).ToArray());Clipboard.SetFileDropList(paths);
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(!IsDisposed)ShowError(Loc.T("files.failed","File operation failed"),ex.Message);}
        finally{_fileToolbarBusy=false;if(!IsDisposed)UpdateFileToolbar();}
    }
    void ShowSelectedProperties()
    {
        if(_phase!=Phase.Menu||_items.Count==0)return;
        using var dialog=new FilePropertiesDialog(_items,_fileSelection,_filePlatform);_modal=true;
        try{dialog.ShowDialog(this);}finally{_modal=false;}
    }
    void RenameSelectedFiles()
    {
        if(_phase!=Phase.Menu||_fileToolbarBusy)return;
        var action=_actions.FirstOrDefault(a=>a.Id=="file.rename");if(action is null)return;
        Execute(new Row{Action=action,ExactTargets=_items,Count=_items.Count,Title=Loc.ActionTitle(action)});
    }
    async Task ShowMoveDestinations()
    {
        if(_phase!=Phase.Menu||_fileToolbarBusy)return;
        _fileToolbarBusy=true;UpdateFileToolbar();
        IReadOnlyList<MoveDestination> destinations;
        try{var ct=_inspectionCancellation.Token;destinations=await Task.Run(()=>MoveDestinations.Build(_settings,WindowsMoveLocations.Resolve(),path=>{ct.ThrowIfCancellationRequested();return Directory.Exists(path);}),ct);}
        catch(OperationCanceledException){return;}
        catch(Exception ex){if(!IsDisposed)ShowError(Loc.T("files.failed","File operation failed"),ex.Message);return;}
        finally{_fileToolbarBusy=false;if(!IsDisposed)UpdateFileToolbar();}
        if(IsDisposed||Disposing||_phase!=Phase.Menu)return;
        var popup=new ContextMenuStrip{Renderer=new PaletteMenuRenderer()};
        bool custom=false;
        foreach(var destination in destinations)
        {
            if(!destination.IsDefault&&!custom){if(popup.Items.Count>0)popup.Items.Add(new ToolStripSeparator());custom=true;}
            var item=new ToolStripMenuItem(destination.Label.Replace("&","&&")){Enabled=destination.Available,ToolTipText=destination.Path,AccessibleName=destination.Label};
            item.Click+=(_,_)=>BeginInvoke(async()=>await MoveSelectedFiles(destination.Path));popup.Items.Add(item);
        }
        if(popup.Items.Count>0)popup.Items.Add(new ToolStripSeparator());
        popup.Items.Add(Loc.T("move.choose","Choose folder…"),null,(_,_)=>BeginInvoke(ChooseMoveFolder));
        popup.Items.Add(Loc.T("move.manage","Manage move locations…"),null,(_,_)=>BeginInvoke(ManageMoveLocations));
        _modal=true;popup.Closed+=(_,_)=>{_modal=false;if(!IsDisposed&&IsHandleCreated)BeginInvoke(popup.Dispose);else popup.Dispose();};
        popup.Show(_fileButtons[FileGlyph.Move],new Point(0,_fileButtons[FileGlyph.Move].Height));
    }
    async void ChooseMoveFolder()
    {
        using var picker=new FolderBrowserDialog{Description=Loc.T("move.pick","Choose a destination folder")};_modal=true;
        DialogResult result;try{result=picker.ShowDialog(this);}finally{_modal=false;}
        if(result==DialogResult.OK)await MoveSelectedFiles(picker.SelectedPath);
    }
    void ManageMoveLocations()
    {
        using var dialog=new MoveLocationsDialog(_settings);_modal=true;DialogResult result;
        try{result=dialog.ShowDialog(this);}finally{_modal=false;}
        if(result==DialogResult.OK)Remember(settings=>
        {
            settings.HiddenMoveDefaults=_settings.HiddenMoveDefaults.ToList();
            settings.MoveLocations=_settings.MoveLocations.Select(location=>new MoveLocation{Id=location.Id,Label=location.Label,Path=location.Path}).ToList();
        });
    }
    async Task MoveSelectedFiles(string destination)
    {
        if(_phase!=Phase.Menu||_fileToolbarBusy)return;
        var rows=_fileSelection.Files.Select(file=>(file.Path,FileManagement.MoveDestination(file,destination))).ToArray();
        if(!ReviewFileOperation(Loc.T("files.move","Move files"),Loc.F("files.moveReview","Move exactly {0} selected files? Existing destinations are never overwritten. CtxDrop cannot undo a completed Move.",rows.Length),rows,Loc.T("files.move","Move files")))return;
        await RunFileManagement(ct=>FileManagement.MoveAsync(_fileSelection,destination,_filePlatform,ct));
    }
    async Task DeleteSelectedFiles()
    {
        if(_phase!=Phase.Menu||_fileToolbarBusy)return;
        var rows=_fileSelection.Files.Select(file=>(file.Path,Loc.T("files.recycleDestination","Windows Recycle Bin"))).ToArray();
        if(!ReviewFileOperation(Loc.T("files.delete","Delete to Recycle Bin"),Loc.F("files.deleteReview","Send exactly {0} selected files to the Recycle Bin? No permanent-delete fallback is allowed.",rows.Length),rows,Loc.T("files.delete","Delete to Recycle Bin")))return;
        await RunFileManagement(ct=>FileManagement.TrashAsync(_fileSelection,_filePlatform,ct));
    }
    bool ReviewFileOperation(string title,string explanation,IReadOnlyList<(string Source,string Destination)> rows,string command)
    {
        using var dialog=new FileOperationReviewDialog(title,explanation,rows,command);_modal=true;
        try{return dialog.ShowDialog(this)==DialogResult.OK;}finally{_modal=false;}
    }
    async Task RunFileManagement(Func<CancellationToken,Task<FileManagementLedger>> operation)
    {
        if(!TryEnter(Phase.Running))return;_fileOperationActive=true;_cts?.Dispose();_cts=new();UpdateFileToolbar();
        SetListItems([new Row{Info=Loc.T("files.working","Working on the reviewed file selection…")}]);
        SetFooter("",(Loc.T("button.cancel","Cancel"),()=>RequestCancel()));Relayout();
        try{_fileLedger=await Task.Run(()=>operation(_cts.Token));}
        catch(OperationCanceledException){_fileLedger=new([new("",null,FileManagementStatus.Cancelled,Loc.T("files.cancelled","Canceled"))]);}
        catch(Exception ex){_fileLedger=new([new("",null,FileManagementStatus.Failed,ex.Message)]);}
        finally{_fileOperationActive=false;}
        if(IsDisposed)return;if(!TryEnter(Phase.Done))return;
        _title.Text=Loc.T("files.finished","File operation finished");
        _sub.Text=Loc.F("files.resultCount","{0} file results",_fileLedger.Results.Count);
        SetListItems(_fileLedger.Results.Select(result=>(object)new Row{Info=Path.GetFileName(result.Source)+" · "+result.Status,Warn=result.Status is FileManagementStatus.Failed or FileManagementStatus.Partial,
            SkipDetails=result.Message+Environment.NewLine+result.Destination+Environment.NewLine+result.PreservedStage}).ToList());
        SetFooter("",(Loc.T("button.close","Close"),Close),(Loc.T("files.details","Details"),()=>ShowFileLedger()));Relayout();
        if(_closeWhenStopped)Close();
    }
    void ShowFileLedger()
    {
        if(_fileLedger is null)return;using var dialog=new FileLedgerDialog(_fileLedger);_modal=true;
        try{dialog.ShowDialog(this);}finally{_modal=false;}
    }
}

internal sealed class FileLedgerDialog:Form
{
    readonly FileManagementLedger ledger;int index;readonly TextBox report=new(){Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both,WordWrap=false};readonly Button previous,next;
    public FileLedgerDialog(FileManagementLedger ledger)
    {
        this.ledger=ledger;Text=Loc.T("files.details","Details");ClientSize=new Size(680,400);StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,FlowDirection=FlowDirection.RightToLeft};
        var close=Theme.MakeButton(Loc.T("button.close","Close"),Font,(_,_)=>Close());CancelButton=close;
        next=Theme.MakeButton(Loc.T("files.next","Next"),Font,(_,_)=>{index++;ShowResult();});previous=Theme.MakeButton(Loc.T("files.previous","Previous"),Font,(_,_)=>{index--;ShowResult();});
        footer.Controls.Add(close);footer.Controls.Add(next);footer.Controls.Add(previous);Controls.Add(report);Controls.Add(footer);Theme.PaintTree(this);Shown+=(_,_)=>{FileOperationReviewDialog.ClampDialog(this);ShowResult();};
    }
    void ShowResult(){var result=ledger.Results[index];report.Text=$"{index+1} / {ledger.Results.Count}\r\n{result.Status}\r\n{result.Source}\r\n{result.Destination}\r\n{result.Message}\r\n{result.PreservedStage}";previous.Enabled=index>0;next.Enabled=index+1<ledger.Results.Count;}
}
