using System.Runtime.InteropServices;
using CtxDrop.Core;
using CtxDrop.UI;

namespace CtxDrop.Tests;

[Collection("Native menu focus")]
public sealed class WindowOrderTests
{
    [Fact]
    public async Task Only_anchored_or_file_click_menus_use_the_topmost_band()
    {
        using var dir = new TestDir();
        string file = dir.File("clicked.txt", "owned fixture");
        await OnSta(() =>
        {
            using var ordinary = new MenuForm(null!, [file], null);
            using var fromDropBox = new MenuForm(null!, [file], new Rectangle(20, 20, 92, 92));
            using var fromExplorer = new MenuForm(null!, [file], null, capturedPoint: new Point(100, 100));
            Assert.False(IsNativeTopmost(ordinary));
            Assert.True(IsNativeTopmost(fromDropBox));
            Assert.True(IsNativeTopmost(fromExplorer));
            Assert.Equal("owned fixture", File.ReadAllText(file));
        });
    }

    [Fact]
    public async Task Settings_matches_the_higher_band_of_the_visible_tile_or_its_owner()
    {
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "CtxDrop.portable")));
        await OnSta(() =>
        {
            var settings = new Settings { Hotkey = HotkeyChord.Off, FileClick = new(), WatchRules = [] };
            using var host = new AppHost(settings);
            using var tile = new DropTargetForm(host) { Opacity = 0, TopMost = true };
            using var requester = new Form { TopMost = false };
            using var dialog = new SettingsForm(tile) { Opacity = 0 };

            dialog.KeepAbove(requester);
            Assert.False(IsNativeTopmost(dialog)); // a hidden tile cannot cover Settings
            tile.Show();
            dialog.KeepAbove(requester);
            Assert.True(IsNativeTopmost(dialog));
            tile.TopMost = false;
            dialog.KeepAbove(requester);
            Assert.False(IsNativeTopmost(dialog));
            requester.TopMost = true;
            dialog.KeepAbove(requester);
            Assert.True(IsNativeTopmost(dialog));
        });
    }

    static bool IsNativeTopmost(Form form) => (GetWindowLong(form.Handle, -20) & 0x8) != 0;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    static extern int GetWindowLong(IntPtr window, int index);

    static async Task OnSta(Action action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { action(); done.SetResult(); }
            catch (Exception error) { done.SetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(thread.Join(1000));
    }
}

