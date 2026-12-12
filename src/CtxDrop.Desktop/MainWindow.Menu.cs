using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using CtxDrop.Core;

namespace CtxDrop.Desktop;

public sealed partial class MainWindow
{
    ContextMenu? _categoryPopup;
    void ConfigureCategoryList()
    {
        _actions.ItemTemplate=new FuncDataTemplate<ActionMenuNode>((node,_)=>
        {
            if(node is ActionMenuSeparator)return new Separator(){Margin=new Avalonia.Thickness(4,6)};
            string title=node is ActionMenuBranch b?ActionMenuTree.Label(b):node is ActionMenuLeaf leaf?leaf.Action.Title:"";
            var label=new TextBlock(){Text=title+(node is ActionMenuBranch?"    ›":""),Margin=new Avalonia.Thickness(8),FontSize=15};
            AutomationProperties.SetName(label,title);return label;
        });
        _actions.SelectionChanged+=(_,_)=>{_selectedAction=null;_selectedTargets=[];BuildParameters();_run.IsEnabled=false;};
        _actions.PointerReleased+=(_,e)=>{if(e.InitialPressMouseButton==MouseButton.Left)OpenCategory();};
        _actions.Focusable=true;
        _actions.AddHandler(KeyDownEvent,(_,e)=>{if(e.KeyModifiers==KeyModifiers.None&&e.Key is Key.Right or Key.Enter){OpenCategory(keyboard:true);e.Handled=true;}},RoutingStrategies.Tunnel);
        _search.AddHandler(KeyDownEvent,(_,e)=>{if(e.KeyModifiers==KeyModifiers.None&&e.Key==Key.Down){if(_actions.SelectedIndex<0&&_menuTree.Count>0)_actions.SelectedIndex=0;(_actions.ContainerFromIndex(_actions.SelectedIndex)??_actions).Focus();e.Handled=true;}},RoutingStrategies.Tunnel);
    }
    void OpenCategory(bool keyboard=false)
    {
        if(_runCancel is not null||_reviewing||_inspecting)return;
        if(_actions.SelectedItem is ActionMenuLeaf leaf){if(leaf.Enabled)SelectMenuAction(leaf);return;}
        if(_actions.SelectedItem is not ActionMenuBranch branch)return;
        _categoryPopup?.Close();
        _categoryPopup=new ContextMenu(){ItemsSource=branch.Children.Select(MenuControl).ToArray(),Placement=PlacementMode.RightEdgeAlignedTop};
        if(keyboard)_categoryPopup.Opened+=(_,_)=>Avalonia.Threading.Dispatcher.UIThread.Post(()=>{if(_categoryPopup?.Items.OfType<MenuItem>().FirstOrDefault() is {} first){first.IsSelected=true;first.Focus();}});
        var anchor=_actions.ContainerFromIndex(_actions.SelectedIndex)??_actions;
        _categoryPopup.Open(anchor);
    }
    Control MenuControl(ActionMenuNode node)
    {
        if(node is ActionMenuSeparator)return new Separator();
        if(node is ActionMenuBranch branch)
            return new MenuItem(){Header=ActionMenuTree.Label(branch),ItemsSource=branch.Children.Select(MenuControl).ToArray()};
        var leaf=(ActionMenuLeaf)node;
        string title=leaf.Action.TitleFor(leaf.Targets.Count);
        if(leaf.Targets.Count<_menuItems.Count)title+=$" ({leaf.Targets.Count} of {_menuItems.Count} files)";
        var item=new MenuItem(){Header=title,IsEnabled=leaf.Enabled};
        AutomationProperties.SetName(item,title);
        if(leaf.UnavailableReason is {} why)ToolTip.SetTip(item,why);
        item.Click+=(_,e)=>{SelectMenuAction(leaf);e.Handled=true;};
        return item;
    }
    void SelectMenuAction(ActionMenuLeaf leaf)
    {
        if(!leaf.Enabled)return;
        _selectedAction=leaf.Action;_selectedTargets=leaf.Targets;BuildParameters();
        _run.IsEnabled=_runCancel is null&&!_inspecting;
        _status.Text=leaf.Action.DetailText??"Review the options, then choose Run Action.";
        _run.Focus();
    }
    static IEnumerable<ActionMenuLeaf> MenuLeaves(IEnumerable<ActionMenuNode> nodes)=>nodes.SelectMany(n=>n is ActionMenuLeaf leaf?[leaf]:n is ActionMenuBranch branch?MenuLeaves(branch.Children):[]);
    public static string HumanProgress(string line,DropAction action)=>line.StartsWith(action.Id+":",StringComparison.Ordinal)?action.Title+line[action.Id.Length..]:line;
}
