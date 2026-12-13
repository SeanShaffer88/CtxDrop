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

    [Theory]
    [InlineData("cancel")]
    [InlineData("save")]
    [InlineData("name taken")]
    [InlineData("no saved copy")]
    public async Task Save_copy_uses_a_separate_picker_and_never_requests_restore(string mode)
    {
        using var d = new TestDir();
        var settings = Make.Settings();
        settings.BackupDirectory = Path.Combine(d.Path, "backups");
        var original = d.File("note.txt", "recorded original");
        var output = d.File("made.txt", "the run's output");
        var target = Path.Combine(d.Path, "new copy.txt");
        var batch = BackupStore.Begin(settings, new DropAction
        {
            Id = "test.copy-action", Title = "Copy fixture", Section = Sections.File,
            Run = (_, _) => Task.CompletedTask,
        });
        BackupStore.RecordInput(batch, original, copy: mode != "no saved copy");
        BackupStore.RecordOutputs(batch, [new OutputTarget { FinalPath = output, TempPath = output }]);
        BackupStore.Save(batch);
        var journal = Path.Combine(batch.Dir, "batch.json");
        var journalBytes = File.ReadAllBytes(journal);
        File.WriteAllText(original, "current edit");
        if (mode == "name taken") File.WriteAllText(target, "already there");

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                using var form = new BackupsForm(settings, (_, _) => throw new InvalidOperationException("Save a copy must not confirm Restore."),
                    (_, name) =>
                    {
                        Assert.StartsWith("note", name);
                        Assert.EndsWith(".txt", name);
                        return mode == "cancel" ? null : target;
                    }) { Embedded = true };
                var panel = form.Controls.OfType<FlowLayoutPanel>().Single();
                var save = panel.Controls.OfType<Button>().Single(b => b.Text == Loc.T("backups.saveCopy", "Save a copy…"));
                var report = form.Controls.OfType<TextBox>().Single();
                if (mode == "no saved copy") Assert.False(save.Enabled);
                else
                {
                    Assert.True(save.Enabled);
                    typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(save, [EventArgs.Empty]);
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    while (!save.Enabled && timer.Elapsed < TimeSpan.FromSeconds(5))
                    {
                        Application.DoEvents();
                        Thread.Sleep(5);
                    }
                    Assert.True(save.Enabled);
                }
                if (mode == "save")
                {
                    Assert.Equal("recorded original", File.ReadAllText(target));
                    Assert.Contains(target, report.Text);
                }
                else if (mode == "name taken")
                {
                    Assert.Equal("already there", File.ReadAllText(target));
                    Assert.Equal(Loc.T("backups.copyNameTaken", "That name is in use. Choose a different name. No file was replaced."), report.Text);
                }
                else Assert.False(File.Exists(target));

                Assert.Equal("current edit", File.ReadAllText(original));
                Assert.Equal("the run's output", File.ReadAllText(output));
                Assert.Equal(journalBytes, File.ReadAllBytes(journal));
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
