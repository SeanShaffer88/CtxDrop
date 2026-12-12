namespace CtxDrop.UI;

internal sealed class FileOperationReviewDialog : Form
{
    public FileOperationReviewDialog(string title,string explanation,IReadOnlyList<(string Source,string Destination)> paths,string command)
    {
        Text=title;Icon=Theme.AppIcon;StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;
        AutoScaleMode=AutoScaleMode.Dpi;ClientSize=new Size(720,420);MinimumSize=new Size(360,260);
        var header=new Label{Dock=DockStyle.Top,Height=62,Text=explanation,Padding=new Padding(12),UseMnemonic=false};
        var list=new ListView{Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,ShowItemToolTips=true,VirtualMode=true,VirtualListSize=paths.Count,AccessibleName=Loc.T("files.reviewPaths","Exact selected file paths")};
        list.Columns.Add(Loc.T("files.source","Source"),340);list.Columns.Add(Loc.T("files.destination","Destination"),340);
        list.RetrieveVirtualItem+=(_,e)=>e.Item=new ListViewItem([paths[e.ItemIndex].Source,paths[e.ItemIndex].Destination]){ToolTipText=paths[e.ItemIndex].Source+Environment.NewLine+paths[e.ItemIndex].Destination};
        var exactPaths=new TextBox{Dock=DockStyle.Bottom,Height=78,Multiline=true,ReadOnly=true,WordWrap=true,ScrollBars=ScrollBars.Vertical,AccessibleName=Loc.T("files.reviewPaths","Exact selected file paths")};
        void ShowPaths(int index){if(index>=0&&index<paths.Count)exactPaths.Text=paths[index].Source+Environment.NewLine+paths[index].Destination;}
        ShowPaths(0);list.SelectedIndexChanged+=(_,_)=>{if(list.SelectedIndices.Count>0)ShowPaths(list.SelectedIndices[0]);};
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(8)};
        var cancel=Theme.MakeButton(Loc.T("button.cancel","Cancel"),Font,(_,_)=>{DialogResult=DialogResult.Cancel;Close();});
        var run=Theme.MakeButton(command,Font,(_,_)=>{DialogResult=DialogResult.OK;Close();});
        footer.Controls.Add(cancel);footer.Controls.Add(run);Controls.Add(list);Controls.Add(exactPaths);Controls.Add(footer);Controls.Add(header);
        AcceptButton=cancel;CancelButton=cancel;Theme.PaintTree(this);
        Shown+=(_,_)=>{ClampDialog(this);cancel.Focus();};
    }
    internal static void ClampDialog(Form form)
    {
        var area=Screen.FromControl(form.Owner??form).WorkingArea;
        form.MinimumSize=new Size(Math.Min(form.MinimumSize.Width,area.Width),Math.Min(form.MinimumSize.Height,area.Height));
        form.Size=new Size(Math.Min(form.Width,area.Width),Math.Min(form.Height,area.Height));
        form.Location=Placement.Clamp(form.Location,form.Size,area,0);
    }
}

internal sealed class FilePropertiesDialog : Form
{
    readonly IReadOnlyList<InputItem> items;readonly FileSelectionSnapshot selection;readonly IFileManagementPlatform platform;
    readonly Label page=new(){Dock=DockStyle.Top,Height=32,Padding=new Padding(10,6,10,0),UseMnemonic=false};
    readonly TextBox metadata=new(){Dock=DockStyle.Top,Height=144,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both,WordWrap=false};
    readonly TextBox hashes=new(){Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both,WordWrap=false};
    readonly Button previous,next,stop;CancellationTokenSource? hashing;int index,generation;
    public FilePropertiesDialog(IReadOnlyList<InputItem> items,FileSelectionSnapshot selection,IFileManagementPlatform platform)
    {
        this.items=items;this.selection=selection;this.platform=platform;
        Text=Loc.T("files.properties","Properties");Icon=Theme.AppIcon;StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;
        AutoScaleMode=AutoScaleMode.Dpi;ClientSize=new Size(650,440);MinimumSize=new Size(340,260);
        metadata.AccessibleName=Loc.T("files.metadata","Read-only file metadata");hashes.AccessibleName=Loc.T("files.hashes","Checksums");
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(8)};
        var close=Theme.MakeButton(Loc.T("button.close","Close"),Font,(_,_)=>Close());CancelButton=close;
        next=Theme.MakeButton(Loc.T("files.next","Next"),Font,async(_,_)=>{index++;await LoadActive();});
        previous=Theme.MakeButton(Loc.T("files.previous","Previous"),Font,async(_,_)=>{index--;await LoadActive();});
        stop=Theme.MakeButton(Loc.T("files.stopHash","Stop hashing"),Font,(_,_)=>hashing?.Cancel());
        footer.Controls.Add(close);footer.Controls.Add(next);footer.Controls.Add(previous);footer.Controls.Add(stop);
        Controls.Add(hashes);Controls.Add(metadata);Controls.Add(page);Controls.Add(footer);Theme.PaintTree(this);
        Shown+=async(_,_)=>{FileOperationReviewDialog.ClampDialog(this);await LoadActive();};
        FormClosing+=(_,_)=>hashing?.Cancel();Disposed+=(_,_)=>hashing?.Dispose();
    }
    async Task LoadActive()
    {
        int current=++generation;hashing?.Cancel();hashing?.Dispose();hashing=new();var ct=hashing.Token;stop.Enabled=true;
        var item=items[index];var snapshot=selection.Files.FirstOrDefault(file=>PathIdentity.Comparer.Equals(file.Path,item.Path));
        page.Text=Loc.F("files.propertiesPage","File {0} of {1}",index+1,items.Count)+" · "+item.Name;
        previous.Enabled=index>0;next.Enabled=index+1<items.Count;
        metadata.Text=Loc.T("files.name","Name")+": "+item.Name+Environment.NewLine+Loc.T("files.path","Path")+": "+item.Path+Environment.NewLine
            +Loc.T("files.type","Type")+": "+item.Format+Environment.NewLine+Loc.T("files.size","Size")+": "+Fmt.Bytes(snapshot?.Length??item.Size)+Environment.NewLine
            +Loc.T("files.modified","Modified (UTC)")+": "+snapshot?.LastWriteUtc.ToString("u");
        hashes.Text=Loc.T("files.hashing","Calculating checksums for this file…");
        if(snapshot is null){hashes.Text=Loc.T("files.unavailable","The file is unavailable or its identity could not be captured.");stop.Enabled=false;return;}
        try
        {
            var values=await Task.Run(()=>FileManagement.HashesAsync(snapshot,platform,ct),ct);
            if(IsDisposed||current!=generation)return;
            hashes.Text=string.Join(Environment.NewLine,FileTools.HashAlgorithms.Select(algorithm=>algorithm.ToUpperInvariant()+": "+values[algorithm]));
        }
        catch(OperationCanceledException){if(!IsDisposed&&current==generation)hashes.Text=Loc.T("files.hashCancelled","Checksum calculation canceled.");}
        catch(Exception ex){if(!IsDisposed&&current==generation)hashes.Text=Loc.T("files.hashFailed","Checksums unavailable: ")+ex.Message;}
        finally{if(!IsDisposed&&current==generation)stop.Enabled=false;}
    }
}

internal sealed class MoveLocationsDialog : Form
{
    readonly Settings settings;readonly CheckedListBox defaults=new(){Dock=DockStyle.Top,Height=140,CheckOnClick=true};
    readonly ListBox custom=new(){Dock=DockStyle.Fill,FormattingEnabled=true,HorizontalScrollbar=true};
    readonly List<MoveLocation> locations;
    public MoveLocationsDialog(Settings settings)
    {
        this.settings=settings;locations=settings.MoveLocations.Select(location=>new MoveLocation{Id=location.Id,Label=location.Label,Path=location.Path}).ToList();
        Text=Loc.T("move.manage","Manage move locations…");Icon=Theme.AppIcon;StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;
        AutoScaleMode=AutoScaleMode.Dpi;ClientSize=new Size(520,440);MinimumSize=new Size(340,280);
        defaults.AccessibleName=Loc.T("move.defaults","Show default destinations");custom.AccessibleName=Loc.T("move.favorites","Custom destinations");
        custom.Format+=(_,e)=>{if(e.ListItem is MoveLocation location)e.Value=location.Label+" — "+location.Path;};
        foreach(var id in MoveDestinations.DefaultIds)defaults.Items.Add(MoveDestinations.DefaultLabel(id),!settings.HiddenMoveDefaults.Contains(id));
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(8)};
        var cancel=Theme.MakeButton(Loc.T("button.cancel","Cancel"),Font,(_,_)=>Close());CancelButton=cancel;
        var save=Theme.MakeButton(Loc.T("button.save","Save"),Font,(_,_)=>
        {
            settings.HiddenMoveDefaults=MoveDestinations.DefaultIds.Where((_,i)=>!defaults.GetItemChecked(i)).ToList();settings.MoveLocations=locations;MoveDestinations.Normalize(settings);DialogResult=DialogResult.OK;Close();
        });
        var add=Theme.MakeButton(Loc.T("move.add","Add folder…"),Font,(_,_)=>AddLocation());
        var remove=Theme.MakeButton(Loc.T("move.remove","Remove favorite"),Font,(_,_)=>{if(custom.SelectedItem is MoveLocation location){locations.Remove(location);RefreshLocations();}});
        footer.Controls.Add(cancel);footer.Controls.Add(save);footer.Controls.Add(remove);footer.Controls.Add(add);
        Controls.Add(custom);Controls.Add(defaults);Controls.Add(footer);RefreshLocations();Theme.PaintTree(this);Shown+=(_,_)=>FileOperationReviewDialog.ClampDialog(this);
    }
    void RefreshLocations(){custom.DataSource=null;custom.DataSource=locations.ToArray();}
    void AddLocation()
    {
        if(locations.Count>=128){MessageBox.Show(this,Loc.T("move.limit","At most 128 custom destinations are allowed."),Text,MessageBoxButtons.OK,MessageBoxIcon.Information);return;}
        using var folder=new FolderBrowserDialog{Description=Loc.T("move.pick","Choose a destination folder")};if(folder.ShowDialog(this)!=DialogResult.OK)return;
        using var prompt=new Form{Text=Loc.T("move.label","Destination label"),ClientSize=new Size(380,108),StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false};
        var input=new TextBox{Dock=DockStyle.Top,MaxLength=80,Text=Path.GetFileName(Path.TrimEndingDirectorySeparator(folder.SelectedPath)),AccessibleName=Loc.T("move.label","Destination label")};
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,FlowDirection=FlowDirection.RightToLeft};
        var cancel=new Button{Text=Loc.T("button.cancel","Cancel"),DialogResult=DialogResult.Cancel,AutoSize=true};var ok=new Button{Text=Loc.T("button.add","Add"),DialogResult=DialogResult.OK,AutoSize=true};
        footer.Controls.Add(cancel);footer.Controls.Add(ok);prompt.Controls.Add(input);prompt.Controls.Add(footer);prompt.AcceptButton=ok;prompt.CancelButton=cancel;Theme.PaintTree(prompt);
        if(prompt.ShowDialog(this)!=DialogResult.OK||string.IsNullOrWhiteSpace(input.Text))return;
        locations.Add(new(){Id=Guid.NewGuid().ToString("N"),Label=input.Text.Trim(),Path=folder.SelectedPath});RefreshLocations();
    }
}
