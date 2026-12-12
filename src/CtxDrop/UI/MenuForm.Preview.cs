namespace CtxDrop.UI;

internal sealed partial class MenuForm
{
    readonly Label _previewStrip=new(){Dock=DockStyle.Top,Visible=false,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false};
    readonly SemaphoreSlim _previewGate=new(1,1);
    CancellationTokenSource? _previewCancellation;long _previewGeneration;
    void InitializeOutputPreview()
    {
        _previewStrip.ForeColor=Theme.SubText;_previewStrip.BackColor=Theme.Surface;
        Controls.Add(_previewStrip);Controls.SetChildIndex(_previewStrip,Controls.GetChildIndex(_header));_treeMenu.BringToFront();
        SetPreviewText(null);
        Disposed+=(_,_)=>{_previewCancellation?.Cancel();_previewCancellation?.Dispose();_previewCancellation=null;};
    }
    void QueueLeafPreview(ActionMenuLeaf? leaf)
    {
        if(IsDisposed||Disposing)return;
        long generation=++_previewGeneration;_previewCancellation?.Cancel();_previewCancellation?.Dispose();_previewCancellation=null;
        SetPreviewText(null);
        if(leaf is null||_phase!=Phase.Menu)return;
        string effect=EffectLine.For(leaf.Action,leaf.Targets.Count,_settings.OutputLocation,RegistryById());
        var values=leaf.Action.Params.Where(p=>!p.Sensitive).ToDictionary(p=>p.Key,p=>p.Default,StringComparer.Ordinal);
        if(!SensitiveParameters.HasSensitiveParameters(leaf.Action)&&_settings.LastParams.TryGetValue(leaf.Action.Id,out var last))
            foreach(var (key,value) in last)if(values.ContainsKey(key))values[key]=value;
        _previewCancellation=CancellationTokenSource.CreateLinkedTokenSource(_inspectionCancellation.Token);var ct=_previewCancellation.Token;
        _=Load();
        async Task Load()
        {
            bool acquired=false;
            try
            {
                await _previewGate.WaitAsync(ct);acquired=true;
                var preview=await Task.Run(()=>ActionOutputPreview.Describe(leaf.Action,leaf.Targets,_settings,values,ct),ct);
                if(IsDisposed||Disposing||ct.IsCancellationRequested||generation!=_previewGeneration||_phase!=Phase.Menu)return;
                SetPreviewText(preview is null?null:effect+Environment.NewLine+preview);
            }
            catch(OperationCanceledException){}
            catch(Exception){if(!IsDisposed&&generation==_previewGeneration)SetPreviewText(null);}
            finally{if(acquired)_previewGate.Release();}
        }
    }
    void SetPreviewText(string? text)
    {
        if(IsDisposed||Disposing)return;
        var title=Loc.T("preview.actionOutput","Action Preview");
        text=string.IsNullOrEmpty(text)?title+Environment.NewLine+Loc.T("preview.prompt","Highlight an action to see its effect."):text;
        _previewStrip.Text=text;_previewStrip.AccessibleName=title+": "+text;
        _previewStrip.AccessibleDescription=text;_tip.SetToolTip(_previewStrip,text);
    }
    void QueueSelectedTreePreview()
    {
        if(IsDisposed||Disposing||!IsHandleCreated)return;
        BeginInvoke(()=>
        {
            if(IsDisposed||Disposing)return;
            ToolStripItem? Selected(ToolStripItemCollection items)
            {
                var item=items.Cast<ToolStripItem>().FirstOrDefault(x=>x.Selected);
                if(item is ToolStripDropDownItem drop&&drop.DropDown.Visible)return Selected(drop.DropDownItems)??item;
                return item;
            }
            QueueLeafPreview(Selected(_treeMenu.Items)?.Tag as ActionMenuLeaf);
        });
    }
    void ObservePreviewNavigation(ToolStrip strip)
    {strip.PreviewKeyDown+=(_,_)=>QueueSelectedTreePreview();strip.KeyUp+=(_,_)=>QueueSelectedTreePreview();}
}
