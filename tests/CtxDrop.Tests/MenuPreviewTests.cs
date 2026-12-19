using System.Reflection;
using System.Diagnostics;

namespace CtxDrop.Tests;

[CollectionDefinition("Native menu focus",DisableParallelization=true)]
public class NativeMenuFocusCollection { }

[Collection("Native menu focus")]
public class MenuPreviewTests
{
    [Fact]
    public async Task Hidden_sta_preview_ignores_stale_selection_and_enter_respects_focus_and_exact_targets()
    {
        using var dir=new TestDir();var first=Make.Item(dir.File("passwords.txt","synthetic-source-not-for-display"),dir.Path);var other=Make.Item(dir.File("other.bin",new byte[]{0,1}),dir.Path);
        var original=File.ReadAllBytes(first.Path);var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string stage="start";
        var thread=new Thread(()=>
        {
            try
            {
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                const BindingFlags flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
                var type=typeof(Settings).Assembly.GetType("CtxDrop.UI.MenuForm",true)!;
                using var form=(Form)Activator.CreateInstance(type,flags,null,[null,new string[]{first.Path},null,null,null,false,null],null)!;
                stage="show";form.ShowInTaskbar=false;form.Opacity=0;form.Location=new(-32000,-32000);form.Show();
                object? Field(string name)=>type.GetField(name,flags)!.GetValue(form);
                void Set(string name,object value)=>type.GetField(name,flags)!.SetValue(form,value);
                void Pump(Func<bool> condition){var clock=Stopwatch.StartNew();while(!condition()){Assert.True(clock.Elapsed<TimeSpan.FromSeconds(8));Application.DoEvents();Thread.Yield();}}
                stage="load";Pump(()=>Field("_phase")!.ToString()=="Menu");
                var settings=Make.Settings();settings.CloseOnFocusLoss=false;settings.OutputLocation="subfolder";settings.SubfolderName="uncreated";Set("_settings",settings);Set("_items",new List<InputItem>{first,other});
                using var entered=new ManualResetEventSlim();using var release=new ManualResetEventSlim();
                var slow=new DropAction{Id="test.slow",Title="Slow",Section=Sections.Text,PlannedOutput=(i,p)=>{entered.Set();release.Wait(TimeSpan.FromSeconds(5));return new("STALE",".out");}};
                int ran=0;IReadOnlyList<InputItem>? actual=null;
                var current=new DropAction{Id="test.current",Title="Current",Section=Sections.Text,Accepts=i=>i.Kind==FileKind.Text,PlannedOutput=(i,p)=>new("CURRENT",".out"),Instant=targets=>{ran++;actual=targets;}};
                Set("_actions",new List<DropAction>{slow,current});
                var queue=type.GetMethod("QueueLeafPreview",flags)!;var preview=(Label)Field("_previewStrip")!;
                stage="root geometry";var initialMenu=(MenuStrip)Field("_treeMenu")!;var initialRoot=initialMenu.Items.OfType<ToolStripMenuItem>().First();
                var privacy = Assert.Single(initialMenu.Items.OfType<ToolStripLabel>(),
                    x => x.Text == SensitiveSelectionNotice.Heading);
                Assert.False(privacy.CanSelect);
                Assert.Equal(SensitiveSelectionNotice.Message, privacy.AccessibleDescription);
                Assert.Equal(SensitiveSelectionNotice.Message, privacy.ToolTipText);
                Assert.DoesNotContain("passwords.txt", privacy.Text + privacy.AccessibleDescription);
                var footer=(Panel)Field("_footer")!;
                var footerButtons=(FlowLayoutPanel)Field("_buttons")!;
                var closeButton=Assert.Single(footerButtons.Controls.OfType<Button>(), button => button.Text == Loc.T("button.close", "Close"));
                Assert.True(closeButton.Visible && closeButton.Enabled && closeButton.TabStop);
                var beforeHover=initialMenu.PointToScreen(initialRoot.Bounds.Location);var windowBeforeHover=form.Bounds;
                var treeBeforeHover=initialMenu.Bounds;var footerBeforeHover=footer.Bounds;Assert.True(preview.Visible);
                string prompt=Loc.T("preview.prompt","Highlight an action to see its effect.");Assert.Contains(prompt,preview.Text);
                void StableGeometry(){Assert.Equal(beforeHover,initialMenu.PointToScreen(initialRoot.Bounds.Location));Assert.Equal(windowBeforeHover,form.Bounds);Assert.Equal(treeBeforeHover,initialMenu.Bounds);Assert.Equal(footerBeforeHover,footer.Bounds);Assert.True(preview.Visible);Assert.Equal(0,ran);}
                stage="clear preview";queue.Invoke(form,[null]);
                Assert.Contains(prompt,preview.Text);StableGeometry();
                stage="slow preview";queue.Invoke(form,[new ActionMenuLeaf(slow,[first])]);Pump(()=>entered.IsSet);
                stage="current preview";queue.Invoke(form,[new ActionMenuLeaf(current,[first])]);release.Set();Pump(()=>preview.AccessibleDescription?.Contains("CURRENT")==true);Assert.DoesNotContain("STALE",preview.Text);
                Assert.Contains("CURRENT",preview.AccessibleDescription);Assert.False(Directory.Exists(Path.Combine(dir.Path,"uncreated")));
                StableGeometry();
                stage="clear preview";queue.Invoke(form,[null]);
                Assert.Contains(prompt,preview.Text);StableGeometry();
                var privateAction=new DropAction{Id="test.private",Title="Private",Section=Sections.Text,Params=[new("private", "Private",ParamKind.Text,"CANARY",Sensitive:true)],PlannedOutput=(i,p)=>throw new InvalidOperationException("Private planner must not run")};
                queue.Invoke(form,[new ActionMenuLeaf(privateAction,[first])]);Assert.Contains(prompt,preview.Text);Assert.DoesNotContain("CANARY",preview.AccessibleDescription??"");StableGeometry();
                var unsupported=new DropAction{Id="test.no-preview",Title="No preview",Section=Sections.Text};
                queue.Invoke(form,[new ActionMenuLeaf(unsupported,[first])]);Assert.Contains(prompt,preview.Text);StableGeometry();
                Assert.Equal(new[]{first.Path,other.Path}.Order(),Directory.GetFiles(dir.Path).Order());
                settings.PinnedActions=["text.lines.filter"];settings.HiddenActions=["text.lines.filter"];
                var canonical=ActionRegistry.Create(settings).Single(a=>a.Id=="text.filterlines");
                using(var context=(ContextMenuStrip)type.GetMethod("BuildTreeLeafContext",flags)!.Invoke(form,[canonical])!)
                {
                    Assert.Equal(Loc.T("menu.removeFavorite","&Remove from favorites"),context.Items[0].Text);
                    Assert.Equal(Loc.T("menu.unhide","Show in &menu again"),context.Items[1].Text);
                    ((ToolStripMenuItem)context.Items[0]).PerformClick();Pump(()=>settings.PinnedActions.Count==0);
                    ((ToolStripMenuItem)context.Items[1]).PerformClick();Pump(()=>settings.HiddenActions.Count==0);
                }
                stage="favorites root and search reset";
                var menu=(MenuStrip)Field("_treeMenu")!;
                var rebuild=type.GetMethod("RebuildMenuTree",flags)!;
                var filter=(TextBox)Field("_filter")!;
                settings.PinnedActions=[current.Id];
                rebuild.Invoke(form,null);
                ToolStripMenuItem FirstBranch()=>menu.Items.OfType<ToolStripMenuItem>().First();
                var root=FirstBranch();
                Assert.Equal("favorites",Assert.IsType<ActionMenuBranch>(root.Tag).Id);
                Assert.Equal(Loc.T("menu.category.favorites","Favorites"),root.AccessibleName);
                var pinned=Assert.IsType<ActionMenuLeaf>(Assert.Single(root.DropDownItems.Cast<ToolStripItem>()).Tag);
                Assert.Same(current,pinned.Action);Assert.Equal([first],pinned.Targets);
                filter.Text="Current";
                Assert.DoesNotContain(menu.Items.OfType<ToolStripMenuItem>(), item => item.Tag is ActionMenuBranch { Id: "favorites" });
                filter.Clear();
                root=FirstBranch();
                Assert.Equal("favorites",Assert.IsType<ActionMenuBranch>(root.Tag).Id);
                Assert.Equal(0,ran);
                var buttons=(FlowLayoutPanel)Field("_buttons")!;using var button=new Button{Text="Focus proof",TabStop=true};buttons.Controls.Add(button);button.Focus();Assert.True(button.Focused);
                var process=type.GetMethod("ProcessCmdKey",flags)!;object[] arguments=[Message.Create(form.Handle,0,IntPtr.Zero,IntPtr.Zero),Keys.Enter];process.Invoke(form,arguments);Assert.Equal(0,ran);Assert.False(root.DropDown.Visible);
                filter.Focus();Assert.True(filter.Focused);root.Select();process.Invoke(form,[Message.Create(form.Handle,0,IntPtr.Zero,IntPtr.Zero),Keys.Enter]);Assert.True(root.DropDown.Visible);Assert.Equal(0,ran);
                ((ToolStripMenuItem)root.DropDownItems[0]).PerformClick();Pump(()=>ran==1);Assert.Equal([first],actual);Assert.Equal(original,File.ReadAllBytes(first.Path));Assert.False(Directory.Exists(Path.Combine(dir.Path,"uncreated")));
                form.Dispose();done.TrySetResult();
            }
            catch(Exception error){done.TrySetException(error);}
        }){IsBackground=true};thread.SetApartmentState(ApartmentState.STA);thread.Start();
        try{await done.Task.WaitAsync(TimeSpan.FromSeconds(25));}catch(TimeoutException){throw new Xunit.Sdk.XunitException("Native menu test blocked at: "+stage);}Assert.True(thread.Join(1000));
    }
}
