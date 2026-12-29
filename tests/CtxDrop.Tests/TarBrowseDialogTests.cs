using System.Reflection;
using CtxDrop.UI;

namespace CtxDrop.Tests;

[Collection("Drive inspection")]
public sealed class TarBrowseDialogTests
{
    static InputItem Fixture() => new()
    {
        Path = @"C:\synthetic\test.tar", BaseDir = @"C:\synthetic",
        Size = 2048, Kind = FileKind.Archive, Format = "tar", Readable = true
    };

    [Fact]
    public Task Metadata_view_starts_only_after_explicit_inspection_and_filters_without_second_read() =>
        DriveInfoFormTests.OnSta(() =>
        {
            int reads = 0;
            using var form = new TarBrowseDialog(Fixture(), (_, _) =>
            {
                Interlocked.Increment(ref reads);
                return Task.FromResult(new TarBrowse.Snapshot(
                    [new("folder", true, 0), new("folder/file.txt", false, 10)], 10));
            });
            _ = form.Handle;
            Assert.False(form.Visible);
            var layout = Assert.Single(form.Controls.OfType<TableLayoutPanel>());
            var filter = Assert.Single(layout.Controls.OfType<TextBox>());
            var members = Assert.Single(layout.Controls.OfType<ListView>());
            var status = Assert.Single(layout.Controls.OfType<Label>(), l => l.AccessibleRole == AccessibleRole.StatusBar);
            Assert.Empty(members.Items.Cast<ListViewItem>());
            Assert.False(filter.Enabled);
            Assert.Equal(0, reads);

            DriveInfoFormTests.WaitForCompletion(form.InspectAsync());
            Assert.Equal(1, reads);
            Assert.Equal(2, members.Items.Count);
            Assert.True(filter.Enabled);
            Assert.Contains("10", status.Text);
            filter.Text = "FILE.TXT";
            var shown = Assert.Single(members.Items.Cast<ListViewItem>());
            Assert.Equal("folder/file.txt", shown.Text);
            Assert.Equal(1, reads);
            Assert.Single(layout.Controls.OfType<Button>()); // close/cancel, no output or extract
            Assert.False(members.CheckBoxes);
        });

    [Fact]
    public Task Escape_cancels_active_review_and_discards_late_result() =>
        DriveInfoFormTests.OnSta(() =>
        {
            using var entered = new ManualResetEventSlim();
            using var finish = new ManualResetEventSlim();
            CancellationToken readToken = default;
            using var form = new TarBrowseDialog(Fixture(), (_, ct) =>
            {
                readToken = ct; entered.Set();
                if (!finish.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
                return Task.FromResult(new TarBrowse.Snapshot([new("late", false, 1)], 1));
            });
            _ = form.Handle;
            var pending = form.InspectAsync();
            try
            {
                Assert.True(entered.Wait(TimeSpan.FromSeconds(3)));
                Assert.True((bool)typeof(TarBrowseDialog)
                    .GetMethod("ProcessDialogKey", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(form, [Keys.Escape])!);
                Assert.True(readToken.IsCancellationRequested);
            }
            finally { finish.Set(); }
            DriveInfoFormTests.WaitForCompletion(pending);
            var layout = Assert.Single(form.Controls.OfType<TableLayoutPanel>());
            Assert.Empty(Assert.Single(layout.Controls.OfType<ListView>()).Items.Cast<ListViewItem>());
            Assert.False(Assert.Single(layout.Controls.OfType<TextBox>()).Enabled);
            Assert.Equal(Loc.T("inventory.cancelled", "Inspection cancelled."),
                Assert.Single(layout.Controls.OfType<Label>(), l => l.AccessibleRole == AccessibleRole.StatusBar).Text);
        });
}
