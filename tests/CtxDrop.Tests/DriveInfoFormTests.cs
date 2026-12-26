using CtxDrop.UI;

namespace CtxDrop.Tests;

[Collection("Drive inspection")]
public sealed class DriveInfoFormTests
{
    public enum ExitPath { Close, Veto, Dispose }

    [Theory]
    [InlineData(ExitPath.Close)]
    [InlineData(ExitPath.Veto)]
    [InlineData(ExitPath.Dispose)]
    public async Task Active_read_follows_the_close_decision(ExitPath path)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sta = new Thread(() =>
        {
            try
            {
                using var context = new WindowsFormsSynchronizationContext();
                SynchronizationContext.SetSynchronizationContext(context);
                Exercise(path);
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
