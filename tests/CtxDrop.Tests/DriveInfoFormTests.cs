using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using CtxDrop.UI;

namespace CtxDrop.Tests;

public sealed class OffscreenDriveInspectionTheoryAttribute : TheoryAttribute
{
    public OffscreenDriveInspectionTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("CTXDROP_OFFSCREEN_NATIVE_TESTS") != "1")
            Skip = "Run this test with the off-screen Windows desktop harness.";
    }
}

[Collection("Drive inspection")]
public sealed class DriveInfoFormTests
{
    public enum ExitPath { Close, Veto, Dispose }

    [Theory]
    [InlineData(ExitPath.Close)]
    [InlineData(ExitPath.Veto)]
    [InlineData(ExitPath.Dispose)]
    public Task Active_read_follows_the_close_decision(ExitPath path) => OnSta(() => Exercise(path));

    [Fact]
    public Task Explicit_selection_is_required_and_a_changed_selection_clears_results() => OnSta(() =>
    {
        int reads = 0;
        using var form = new DriveInfoForm((root, _) =>
        {
            Interlocked.Increment(ref reads);
            return "selected " + root;
        });
        _ = form.Handle;
        Assert.False(form.Visible);
        var layout = Assert.Single(form.Controls.OfType<TableLayoutPanel>());
        var header = Assert.Single(layout.Controls.OfType<FlowLayoutPanel>());
        var roots = Assert.Single(header.Controls.OfType<ComboBox>());
        var inspect = Assert.Single(header.Controls.OfType<Button>());
        var status = Assert.Single(layout.Controls.OfType<Label>());
        Assert.Equal(-1, roots.SelectedIndex);
        Assert.False(inspect.Enabled);
        form.InspectAsync().GetAwaiter().GetResult();
        Assert.Equal(0, reads);

        roots.SelectedIndex = 2;
        Assert.True(inspect.Enabled);
        var pending = form.InspectAsync();
        WaitForCompletion(pending);
        Assert.Equal(@"selected C:\", status.Text);
        Assert.Equal(1, reads);
        roots.SelectedIndex = 3;
        Assert.Empty(status.Text);
        Assert.True(inspect.Enabled);
        Assert.Equal(1, reads);
        roots.SelectedIndex = -1;
        Assert.False(inspect.Enabled);
    });

    [OffscreenDriveInspectionTheory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Explicit_cancel_restores_controls_and_discards_late_results(bool escape) => OnSta(() =>
    {
        var desktop = new StringBuilder(256);
        Assert.True(GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), 2,
            desktop, desktop.Capacity * sizeof(char), out _) && desktop.ToString().StartsWith("aitools-test-", StringComparison.Ordinal),
            "Use the aitools off-screen Windows desktop runner.");
        using var entered = new ManualResetEventSlim();
        using var finish = new ManualResetEventSlim();
        int reads = 0;
        CancellationToken observed = default;
        using var form = new DriveInfoForm((root, token) =>
        {
            Interlocked.Increment(ref reads);
            observed = token;
            entered.Set();
            Assert.True(finish.Wait(TimeSpan.FromSeconds(3)));
            return "late " + root;
        });
        Exception? error = null;
        form.Shown += async (_, _) =>
        {
            Task? pending = null;
            try
            {
                var layout = Assert.Single(form.Controls.OfType<TableLayoutPanel>());
                var header = Assert.Single(layout.Controls.OfType<FlowLayoutPanel>());
                var roots = Assert.Single(header.Controls.OfType<ComboBox>());
                var inspect = Assert.Single(header.Controls.OfType<Button>());
                var dismiss = Assert.Single(layout.Controls.OfType<Button>());
                var status = Assert.Single(layout.Controls.OfType<Label>());
                Assert.Equal(-1, roots.SelectedIndex);
                Assert.False(inspect.Enabled);
                Assert.True(roots.Focused);
                roots.SelectedIndex = 25;
                pending = form.InspectAsync();
                Assert.True(entered.Wait(TimeSpan.FromSeconds(3)));
                Assert.False(roots.Enabled);
                Assert.False(inspect.Enabled);
                Assert.Equal(Loc.T("button.cancel", "Cancel"), dismiss.Text);
                Assert.True(dismiss.Focused);
                await form.InspectAsync(); // No second read may start while the first is active.
                Assert.Equal(1, reads);
                if (escape) Assert.True(Escape(form)); else dismiss.PerformClick();
                Assert.True(observed.IsCancellationRequested);
                Assert.False(form.IsDisposed);
                Assert.True(form.Visible);
                Assert.False(roots.Enabled); // A delayed reader has not returned yet.
                finish.Set();
                await pending;
                Assert.Equal(Loc.T("inventory.cancelled", "Inspection cancelled."), status.Text);
                Assert.True(roots.Enabled);
                Assert.True(inspect.Enabled);
                Assert.True(roots.Focused);
                Assert.Equal(Loc.T("button.close", "Close"), dismiss.Text);
                roots.SelectedIndex = 0;
                Assert.Empty(status.Text);
                Assert.Equal(1, reads);
                Assert.True(Escape(form));
                Assert.True(form.IsDisposed || !form.Visible);
            }
            catch (Exception ex) { error = ex; }
            finally
            {
                finish.Set();
                if (pending is not null && !pending.IsCompleted)
                {
                    try { await pending; } catch (Exception ex) { error ??= ex; }
                }
                if (!form.IsDisposed) form.Close();
            }
        };
        Application.Run(form);
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    });

    static bool Escape(DriveInfoForm form) => (bool)typeof(DriveInfoForm)
        .GetMethod("ProcessDialogKey", BindingFlags.Instance | BindingFlags.NonPublic)!
        .Invoke(form, [Keys.Escape])!;

    internal static void WaitForCompletion(Task pending)
    {
        Assert.True(SpinWait.SpinUntil(() =>
        {
            Application.DoEvents();
            return pending.IsCompleted;
        }, TimeSpan.FromSeconds(5)));
        pending.GetAwaiter().GetResult();
    }

    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetUserObjectInformation(IntPtr obj, int index, StringBuilder data, int bytes, out int needed);

    internal static async Task OnSta(Action action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sta = new Thread(() =>
        {
            try
            {
                using var context = new WindowsFormsSynchronizationContext();
                SynchronizationContext.SetSynchronizationContext(context);
                action();
                done.SetResult();
            }
            catch (Exception error) { done.SetException(error); }
        }) { IsBackground = true };
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        try { await done.Task.WaitAsync(TimeSpan.FromSeconds(20)); }
        finally { Assert.True(sta.Join(TimeSpan.FromSeconds(3))); }
    }

    static void Exercise(ExitPath path)
    {
        var timeout = TimeSpan.FromSeconds(5);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        CancellationToken token = default;
        using var form = new DriveInfoForm((root, cancellation) =>
        {
            token = cancellation;
            entered.Set();
            Assert.True(release.Wait(timeout));
            return "late " + root; // Simulate a native call returning despite cancellation.
        });
        _ = form.Handle; // Close must dispatch WM_CLOSE, but the form must never be shown.
        Assert.False(form.Visible);
        var layout = Assert.Single(form.Controls.OfType<TableLayoutPanel>());
        var header = Assert.Single(layout.Controls.OfType<FlowLayoutPanel>());
        var roots = Assert.Single(header.Controls.OfType<ComboBox>());
        var status = Assert.Single(layout.Controls.OfType<Label>());
        roots.SelectedIndex = 25;
        bool? closingCancelled = null, closedCancelled = null;
        form.FormClosing += (_, e) =>
        {
            closingCancelled = token.IsCancellationRequested;
            e.Cancel = path == ExitPath.Veto;
        };
        form.FormClosed += (_, _) => closedCancelled = token.IsCancellationRequested;

        var pending = form.InspectAsync();
        var updates = new List<string>();
        status.TextChanged += (_, _) => updates.Add(status.Text);
        try
        {
            Assert.True(entered.Wait(timeout));
            if (path == ExitPath.Dispose) form.Dispose();
            else form.Close();
            if (path != ExitPath.Dispose) Assert.False(closingCancelled);
            if (path == ExitPath.Close) Assert.True(closedCancelled);
            else Assert.Null(closedCancelled);
            Assert.Equal(path != ExitPath.Veto, token.IsCancellationRequested);
            Assert.Equal(path != ExitPath.Veto, form.IsDisposed);
        }
        finally
        {
            release.Set();
            Assert.True(SpinWait.SpinUntil(() =>
            {
                Application.DoEvents();
                return pending.IsCompleted;
            }, timeout));
            pending.GetAwaiter().GetResult();
        }

        if (path == ExitPath.Veto)
        {
            Assert.Equal(@"late Z:\", Assert.Single(updates));
            Assert.True(roots.Enabled);
        }
        else Assert.Empty(updates);
    }
}
