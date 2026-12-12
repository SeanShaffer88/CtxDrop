using System.Reflection;
using CtxDrop.Core;

namespace CtxDrop.Tests;
public sealed class MoveLocationsDialogTests
{
    [Fact]
    public async Task Added_and_rebound_favorites_render_labels_paths_and_keep_typed_selection_for_remove_and_save()
    {
        using var dir=new TestDir();var settings=Make.Settings();var completion=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread=new Thread(()=>
        {
            try
            {
                const BindingFlags flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
                var type=typeof(Settings).Assembly.GetType("CtxDrop.UI.MoveLocationsDialog",true)!;
                using var form=(Form)Activator.CreateInstance(type,flags,null,[settings],null)!;
                var custom=(ListBox)type.GetField("custom",flags)!.GetValue(form)!;
                var locations=(List<MoveLocation>)type.GetField("locations",flags)!.GetValue(form)!;
                var refresh=type.GetMethod("RefreshLocations",flags)!;_=form.Handle;_=custom.Handle;
                var first=new MoveLocation{Id=Guid.NewGuid().ToString("N"),Label="Codex",Path=dir.Path};locations.Add(first);refresh.Invoke(form,null);
                Assert.Single(custom.Items.Cast<object>());Assert.Same(first,custom.Items[0]);
                void AssertDisplay(MoveLocation location,int index)
                {
                    string? rendered=custom.GetItemText(custom.Items[index]);Assert.NotNull(rendered);Assert.Contains(location.Label,rendered);Assert.Contains(location.Path,rendered);
                    Assert.DoesNotContain(typeof(MoveLocation).FullName!,rendered);
                    var accessible=custom.AccessibilityObject.GetChild(index);Assert.NotNull(accessible);Assert.Contains(location.Label,accessible.Name);Assert.Contains(location.Path,accessible.Name);Assert.DoesNotContain(typeof(MoveLocation).FullName!,accessible.Name);
                }
                AssertDisplay(first,0);
                var second=new MoveLocation{Id=Guid.NewGuid().ToString("N"),Label="Archive & notes",Path=Path.Combine(dir.Path,"missing")};locations.Add(second);refresh.Invoke(form,null);AssertDisplay(first,0);AssertDisplay(second,1);
                custom.SelectedIndex=0;Assert.Same(first,custom.SelectedItem);
                var footer=form.Controls.OfType<FlowLayoutPanel>().Single();
                void Click(string text){var button=footer.Controls.OfType<Button>().Single(x=>x.Text==text);typeof(Button).GetMethod("OnClick",flags)!.Invoke(button,[EventArgs.Empty]);}
                Click(Loc.T("move.remove","Remove favorite"));Assert.Single(locations);Assert.Same(second,custom.Items[0]);AssertDisplay(second,0);
                using(var image=new Bitmap(custom.Width,custom.Height))custom.DrawToBitmap(image,custom.ClientRectangle);
                Click(Loc.T("button.save","Save"));var saved=Assert.Single(settings.MoveLocations);Assert.Equal(second.Id,saved.Id);Assert.Equal(second.Label,saved.Label);Assert.Equal(second.Path,saved.Path);
                completion.SetResult();
            }
            catch(Exception error){completion.SetException(error);}
        }){IsBackground=true};thread.SetApartmentState(ApartmentState.STA);thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(10));Assert.True(thread.Join(1000));
    }
}