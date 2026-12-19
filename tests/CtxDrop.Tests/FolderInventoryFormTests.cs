using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using CtxDrop.UI;

namespace CtxDrop.Tests;

public sealed class OffscreenFolderInventoryFactAttribute : FactAttribute
{
    public OffscreenFolderInventoryFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("CTXDROP_OFFSCREEN_NATIVE_TESTS") != "1")
            Skip = "Run this test with the off-screen Windows desktop harness.";
    }
}

[Collection("Native menu focus")]
public sealed class FolderInventoryFormTests
{
    [OffscreenFolderInventoryFact]
    public async Task Real_folder_results_and_keyboard_cancel_do_not_persist_or_show_stale_entries()
    {
        using var data = new TestDir();
        var file = data.File("café.tmp", "synthetic data");
        Directory.CreateDirectory(Path.Combine(data.Path, "empty"));
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sta = new Thread(() =>
        {
            try
            {
                var desktop = new StringBuilder(256);
                Assert.True(GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), 2,
                    desktop, desktop.Capacity * sizeof(char), out _) && desktop.ToString().StartsWith("aitools-test-", StringComparison.Ordinal),
                    "Use the aitools off-screen Windows desktop runner.");
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                using var form = new FolderInventoryForm((path, token) =>
                {
                    if (path == "cancel-fixture")
                    {
                        // Complete even after cancellation, as an I/O call could just have returned.
                        Assert.True(token.WaitHandle.WaitOne(TimeSpan.FromSeconds(3)));
                        return new(1, false, false, [], false, [new("stale-result", "file")]);
                    }
                    return FolderInventory.Scan(path, token);
                });
                form.Shown += async (_, _) =>
                {
                    try
                    {
                        var controls = Descendants(form).ToArray();
                        var choose = Assert.Single(controls.OfType<Button>(), x => x.Text == Loc.T("inventory.choose", "Choose folder…"));
                        var rows = Assert.Single(controls.OfType<ListBox>());
                        var status = Assert.Single(controls.OfType<Label>());
                        Assert.True(choose.Focused);
                        await form.InspectAsync(data.Path);
                        Assert.Equal(2, rows.Items.Count);
                        Assert.Contains("café.tmp", (string)rows.Items[0]!);
                        Assert.Contains(Loc.T("inventory.tmp", "Possible temporary file"), (string)rows.Items[0]!);
                        Assert.Contains(Loc.T("inventory.emptyRow", "Empty folder"), (string)rows.Items[1]!);
                        Assert.True(rows.Focused);
                        Assert.Equal("synthetic data", File.ReadAllText(file));
                        Assert.False(File.Exists(Path.Combine(data.Path, FolderInventory.ReportName)));

                        await form.InspectAsync(Path.GetPathRoot(data.Path)!);
                        Assert.Empty(rows.Items);
                        Assert.Equal(Loc.T("inventory.refused", "Cannot inspect this folder. Choose an existing local NTFS folder, not a drive root, link, or online-only folder."), status.Text);
                        var pending = form.InspectAsync("cancel-fixture");
                        Assert.Empty(rows.Items);
                        Assert.False(choose.Enabled);
                        Assert.True(Escape(form));
                        await pending;
                        Assert.Empty(rows.Items);
                        Assert.Equal(Loc.T("inventory.cancelled", "Inspection cancelled."), status.Text);
                        Assert.True(choose.Enabled);
                        Assert.True(Escape(form));
                        Assert.True(form.IsDisposed || !form.Visible);
                        completed.TrySetResult();
                    }
                    catch (Exception error)
                    {
                        completed.TrySetException(error);
                        form.Close();
                    }
                };
                Application.Run(form);
            }
            catch (Exception error)
            {
                completed.TrySetException(error);
            }
        }) { IsBackground = true };
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(sta.Join(TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public void Partial_inventory_reports_union_of_limits_and_skip_reasons()
    {
        var report = new FolderInventory.Report(1, true, true, ["depth", "entries", "time"], null, []);
        var summary = FolderInventoryForm.Summary(report);
        Assert.Contains(Loc.T("inventory.incomplete", "Inspection stopped at a limit. Some entries were not checked."), summary);
        Assert.Contains(Loc.T("inventory.depth", "Folder depth limit reached."), summary);
        Assert.Contains(Loc.T("inventory.entryLimit", "Entry limit reached."), summary);
        Assert.Contains(Loc.T("inventory.time", "Time limit reached."), summary);
        Assert.Contains(Loc.T("inventory.skipped", "Some entries were skipped. See any notes below."), summary);
        Assert.Contains(Loc.T("inventory.link", "Link not followed"),
            FolderInventoryForm.RowText(new("ignored", "reparse", SkipReason: "target-not-checked")));
        Assert.Contains(Loc.T("inventory.offline", "Online-only item skipped"),
            FolderInventoryForm.RowText(new("ignored", "offline", SkipReason: "offline-or-recall")));
    }

    static bool Escape(FolderInventoryForm form) => (bool)typeof(FolderInventoryForm)
        .GetMethod("ProcessDialogKey", BindingFlags.Instance | BindingFlags.NonPublic)!
        .Invoke(form, [Keys.Escape])!;

    static IEnumerable<Control> Descendants(Control owner) => owner.Controls.Cast<Control>()
        .SelectMany(child => new[] { child }.Concat(Descendants(child)));

    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetUserObjectInformation(IntPtr obj, int index, StringBuilder data, int bytes, out int needed);
}
