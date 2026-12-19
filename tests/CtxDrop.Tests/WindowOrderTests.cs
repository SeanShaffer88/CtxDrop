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

    [Fact]
    public async Task Settings_keyboard_search_opens_the_actual_control_and_escape_clears_results()
    {
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "CtxDrop.portable")));
        await OnSta(() =>
        {
            var settings = new Settings { Hotkey = HotkeyChord.Off, FileClick = new(), WatchRules = [] };
            using var host = new AppHost(settings);
            using var tile = new DropTargetForm(host) { Opacity = 0 };
            using var dialog = new SettingsForm(tile) { Opacity = 0 };
            dialog.Show();
            dialog.Activate();
            Application.DoEvents();

            const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var dispatch = typeof(SettingsForm).GetMethod("ProcessCmdKey", Flags)!;
            bool Send(Keys key)
            {
                object[] args = [Message.Create(dialog.Handle, 0, IntPtr.Zero, IntPtr.Zero), key];
                return (bool)dispatch.Invoke(dialog, args)!;
            }

            static IEnumerable<Control> Descendants(Control control) => control.Controls.Cast<Control>()
                .SelectMany(child => Descendants(child).Prepend(child));
            var all = Descendants(dialog).ToList();
            var search = Assert.Single(all.OfType<TextBox>(), box => box.AccessibleName == Loc.T("settings.search", "Search settings"));
            var list = Assert.Single(all.OfType<ListBox>(), box => box.AccessibleName == Loc.T("settings.searchResults", "Settings search results"));

            Assert.True(Send(Keys.Control | Keys.F));
            Assert.True(search.Focused);
            search.Text = "MCP";
            Assert.True(list.Visible);
            Assert.Contains(list.Items.Cast<object>(), item => item.ToString()!.Contains("MCP", StringComparison.OrdinalIgnoreCase));
            Assert.True(Send(Keys.Down));
            Assert.True(list.Focused);
            Assert.True(Send(Keys.Enter));
            Application.DoEvents();
            Assert.Empty(search.Text);
            Assert.False(list.Visible);
            var mcp = Assert.Single(all.OfType<Button>(), b => b.Text.Contains("MCP", StringComparison.OrdinalIgnoreCase)
                && b.Text.Contains("Cursor", StringComparison.OrdinalIgnoreCase));
            Assert.True(mcp.Visible);
            void RequireMcpFocus()
            {
                var deadline = System.Diagnostics.Stopwatch.StartNew();
                while (!mcp.Focused && deadline.Elapsed < TimeSpan.FromSeconds(2))
                {
                    Application.DoEvents();
                    Thread.Sleep(10);
                }
                Assert.True(mcp.Focused, $"MCP setting did not keep focus. Active control: {dialog.ActiveControl?.GetType().Name}; button can focus: {mcp.CanFocus}.");
            }
            RequireMcpFocus();
            // App events (including the initial tool probe) can request another layout
            // after the search handoff. Exercise it while the real setting has HWND focus.
            typeof(SettingsForm).GetMethod("ArrangePage", Flags)!.Invoke(dialog, null);
            Application.DoEvents();
            RequireMcpFocus();

            Assert.True(Send(Keys.Control | Keys.F));
            search.Text = "no such setting abc98714";
            Assert.False(list.Visible);
            var empty = Assert.Single(all.OfType<Label>(), label => label.Text == Loc.T("settings.searchNone", "No matching settings."));
            Assert.True(empty.Visible);
            Assert.True(Send(Keys.Escape));
            Assert.Empty(search.Text);
            Assert.False(empty.Visible);
            Assert.True(mcp.Visible);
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

