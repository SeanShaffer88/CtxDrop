using System.Reflection;
using CtxDrop.UI;

namespace CtxDrop.Tests;

public sealed class BackupsFormTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public async Task Restore_routes_only_change_files_after_explicit_confirmation(bool doubleClick, bool confirm, bool missingBackup)
    {
        using var directory = new TestDir();
        var settings = Make.Settings();
        settings.BackupDirectory = Path.Combine(directory.Path, "backups");
        var original = directory.File("note.txt", "before");
        var output = directory.File("output.txt", "from this run");
        var batch = BackupStore.Begin(settings, new DropAction
        {
            Id = "test.restore", Title = "Fixture action", Section = Sections.File,
            Run = (_, _) => Task.CompletedTask,
        });
        BackupStore.RecordInput(batch, original, copy: true);
        File.WriteAllText(original, "after");
        BackupStore.RecordOutputs(batch, [new OutputTarget { FinalPath = output, TempPath = output }]);
        BackupStore.Save(batch);
        if (missingBackup) File.Delete(Assert.Single(batch.Inputs).BackupFile!);
        var journal = Path.Combine(batch.Dir, "batch.json");
        var originalBytes = File.ReadAllBytes(original);
        var outputBytes = File.ReadAllBytes(output);
        var journalBytes = File.ReadAllBytes(journal);

        void AssertUnchanged()
        {
            Assert.Equal(originalBytes, File.ReadAllBytes(original));
            Assert.Equal(outputBytes, File.ReadAllBytes(output));
            Assert.Equal(journalBytes, File.ReadAllBytes(journal));
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                int calls = 0;
                using var form = new BackupsForm(settings, (_, page) =>
                {
                    calls++;
                    AssertUnchanged();
                    Assert.Contains(batch.ActionTitle, page.Text);
                    Assert.Equal(2, page.Buttons.Count);
                    Assert.Same(page.Buttons[1], page.DefaultButton);
                    return confirm ? page.Buttons[0] : page.Buttons[1];
                }) { Embedded = true };
                var footer = form.Controls.OfType<FlowLayoutPanel>().Single();
                var restore = footer.Controls.OfType<Button>()
                    .Single(button => button.Text == Loc.T("backups.restore", "&Restore"));
                var list = form.Controls.OfType<ListBox>().Single();
                Assert.True(restore.Enabled);
                Assert.Equal(0, list.SelectedIndex);

                // Invoke the real WinForms control event without opening a window.
                var control = doubleClick ? (Control)list : restore;
                var method = doubleClick ? "OnDoubleClick" : "OnClick";
                control.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(control, [EventArgs.Empty]);
                Assert.Equal(1, calls);
                if (missingBackup)
                {
                    AssertUnchanged();
                    Assert.True(restore.Enabled);
                    Assert.Contains(original, form.Controls.OfType<TextBox>().Single().Text);
                    Assert.Equal("completed", BackupStore.Find(settings, batch.Id)!.Status);
                }
                else if (confirm)
                {
                    Assert.Equal("before", File.ReadAllText(original));
                    Assert.False(File.Exists(output));
                    Assert.Equal("undone", BackupStore.Find(settings, batch.Id)!.Status);
                }
                else AssertUnchanged();
                completion.SetResult();
            }
            catch (Exception error) { completion.SetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(thread.Join(1000));
    }
}
