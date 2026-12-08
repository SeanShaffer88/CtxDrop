namespace CtxDrop.Tests;

/// <summary>The backup store behind undo: journal round-trips, restore, output removal,
/// the changed-since guard, delete, and retention.</summary>
public class BackupStoreTests
{
    static Settings SettingsFor(TestDir d)
    {
        var s = Make.Settings();
        s.BackupDirectory = Path.Combine(d.Path, "backups");
        return s;
    }

    static DropAction FakeAction() => new()
    {
        Id = "test.fake", Title = "Fake", Section = Sections.File,
        Run = (c, ct) => Task.CompletedTask,
    };

    [Fact]
    public void Restore_puts_back_a_backed_up_input()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        var original = d.File("note.txt", "before");
        var batch = BackupStore.Begin(settings, FakeAction());
        BackupStore.RecordInput(batch, original, copy: true);
        BackupStore.Save(batch);

        File.WriteAllText(original, "after — the outside program rewrote it");
        var lines = BackupStore.Restore(batch);

        Assert.Equal("before", File.ReadAllText(original));
        Assert.Contains(lines, l => l.Contains("restored"));
        Assert.Equal("undone", BackupStore.Find(settings, batch.Id)!.Status);
    }

    [Fact]
    public void Undo_removes_the_runs_outputs_but_not_one_the_user_edited()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        var batch = BackupStore.Begin(settings, FakeAction());
        var untouched = d.File("made.txt", "as the run left it");
        var edited = d.File("edited.txt", "as the run left it");
        batch.Outputs.Add(new BackupOutput { Path = untouched, Fingerprint = FileFingerprint.Of(untouched) });
        batch.Outputs.Add(new BackupOutput { Path = edited, Fingerprint = FileFingerprint.Of(edited) });
        BackupStore.Save(batch);

        File.WriteAllText(edited, "the user's own later work, much longer than before");
        File.SetLastWriteTimeUtc(edited, DateTime.UtcNow.AddMinutes(5));
        var lines = BackupStore.Restore(batch);

        Assert.False(File.Exists(untouched));
        Assert.True(File.Exists(edited));
        Assert.Contains(lines, l => l.Contains("left in place"));
    }

    [Fact]
    public void List_is_newest_first_and_delete_removes_the_folder()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        var first = BackupStore.Begin(settings, FakeAction());
        BackupStore.Save(first);
        var second = BackupStore.Begin(settings, FakeAction());
        second.CreatedUtc = first.CreatedUtc.AddMinutes(1);
        BackupStore.Save(second);

        var all = BackupStore.List(settings);
        Assert.Equal([second.Id, first.Id], all.Select(b => b.Id).ToArray());

        BackupStore.Delete(first);
        Assert.False(Directory.Exists(first.Dir));
        Assert.Equal([second.Id], BackupStore.List(settings).Select(b => b.Id).ToArray());
    }

    [Fact]
    public void Prune_removes_batches_past_the_retention_window()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        settings.BackupRetentionDays = 30;
        var old = BackupStore.Begin(settings, FakeAction());
        old.CreatedUtc = DateTime.UtcNow.AddDays(-31);
        BackupStore.Save(old);
        var fresh = BackupStore.Begin(settings, FakeAction());
        BackupStore.Save(fresh);

        BackupStore.Prune(settings);

        Assert.Equal([fresh.Id], BackupStore.List(settings).Select(b => b.Id).ToArray());
    }

    [Fact]
    public void Quarantine_keeps_a_rejected_output_inside_the_batch()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        var batch = BackupStore.Begin(settings, FakeAction());
        var temp = d.File("result.ctxdrop-x.partial.pdf", "not a pdf");
        var target = new OutputTarget
        {
            FinalPath = Path.Combine(d.Path, "result.pdf"),
            TempPath = temp,
        };
        var kept = BackupStore.Quarantine(batch, target);

        Assert.False(File.Exists(temp));
        Assert.True(File.Exists(kept));
        Assert.Contains("quarantine", kept);
    }
}
