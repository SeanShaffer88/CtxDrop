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
        BackupStore.RecordInputResults(batch);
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
    public void Restore_checks_all_required_backups_before_changing_any_original()
    {
        using var d = new TestDir();
        var batch = BackupStore.Begin(SettingsFor(d), FakeAction());
        var first = d.File("first.txt", "first saved version");
        var second = d.File("second.txt", "second saved version");
        BackupStore.RecordInput(batch, first, copy: true);
        BackupStore.RecordInput(batch, second, copy: true);
        var output = d.File("output.txt", "output from the run");
        batch.Outputs.Add(new BackupOutput { Path = output, Fingerprint = FileFingerprint.Of(output) });
        BackupStore.Save(batch);
        File.WriteAllText(first, "first current version");
        File.WriteAllText(second, "second current version");
        File.Delete(batch.Inputs[1].BackupFile!);

        var failure = Record.Exception(() => BackupStore.Restore(batch));

        Assert.IsAssignableFrom<IOException>(failure);
        Assert.Equal("first current version", File.ReadAllText(first));
        Assert.Equal("second current version", File.ReadAllText(second));
        Assert.Equal("output from the run", File.ReadAllText(output));
        Assert.Equal("completed", BackupStore.Load(batch.Dir)!.Status);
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
    public void Prune_keeps_a_blocked_batch_until_a_restore_succeeds()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        settings.BackupRetentionDays = 30;
        var original = d.File("note.txt", "before");
        var batch = BackupStore.Begin(settings, FakeAction());
        batch.CreatedUtc = DateTime.UtcNow.AddDays(-31);
        BackupStore.RecordInput(batch, original, copy: true);
        BackupStore.Save(batch);
        File.WriteAllText(original, "newer work");

        Assert.ThrowsAny<IOException>(() => BackupStore.Restore(batch));
        BackupStore.Prune(settings);
        Assert.Equal(batch.Id, Assert.Single(BackupStore.List(settings)).Id);

        File.Delete(original);
        BackupStore.Restore(BackupStore.Load(batch.Dir)!);
        BackupStore.Prune(settings);
        Assert.Empty(BackupStore.List(settings));
    }

    [Fact]
    public void Undo_keeps_outputs_edited_without_a_change_of_size_or_time()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        var folder = Path.Combine(d.Path, "pages");
        var inFolder = d.File("pages/a.txt", "from the run");
        var file = d.File("made.txt", "from the run");
        var batch = BackupStore.Begin(settings, FakeAction());
        BackupStore.RecordOutputs(batch,
        [
            new OutputTarget { FinalPath = file, TempPath = file },
            new OutputTarget { FinalPath = folder, TempPath = folder, IsFolder = true },
        ]);
        foreach (var path in new[] { file, inFolder })
        {
            var time = File.GetLastWriteTimeUtc(path);
            File.WriteAllText(path, "my own edit!");
            File.SetLastWriteTimeUtc(path, time);
        }

        BackupStore.Restore(batch);

        Assert.Equal("my own edit!", File.ReadAllText(file));
        Assert.Equal("my own edit!", File.ReadAllText(inFolder));
    }

    static BackupBatch BatchWithFolder(TestDir d, Settings settings, string folder, params (string Rel, string Content)[] files)
    {
        var batch = BackupStore.Begin(settings, FakeAction());
        foreach (var (rel, content) in files)
        {
            var full = Path.Combine(folder, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }
        BackupStore.RecordOutputs(batch,
            [new OutputTarget { FinalPath = folder, TempPath = folder, IsFolder = true }]);
        return batch;
    }

    [Fact]
    public void Undo_removes_an_untouched_folder_output_completely()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        var folder = Path.Combine(d.Path, "pages");
        var batch = BatchWithFolder(d, settings, folder, ("page-1.png", "one"), ("sub/page-2.png", "two"));

        var lines = BackupStore.Restore(batch);

        Assert.False(Directory.Exists(folder));
        Assert.Contains(lines, l => l.Contains("removed folder"));
    }

    [Fact]
    public void Undo_keeps_files_the_user_added_to_a_folder_output()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        var folder = Path.Combine(d.Path, "extracted");
        var batch = BatchWithFolder(d, settings, folder, ("a.txt", "from the run"));
        var added = Path.Combine(folder, "mine.txt");
        File.WriteAllText(added, "the user's own file");

        var lines = BackupStore.Restore(batch);

        Assert.True(File.Exists(added));
        Assert.False(File.Exists(Path.Combine(folder, "a.txt"))); // the run's file is gone
        Assert.True(Directory.Exists(folder));                    // but the folder stays
        Assert.Contains(lines, l => l.Contains("left in place"));
    }

    [Fact]
    public void Undo_keeps_a_folder_file_the_user_edited()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        var folder = Path.Combine(d.Path, "extracted");
        var batch = BatchWithFolder(d, settings, folder, ("a.txt", "from the run"));
        var edited = Path.Combine(folder, "a.txt");
        File.WriteAllText(edited, "edited by the user, now longer");

        BackupStore.Restore(batch);

        Assert.True(File.Exists(edited));
        Assert.Equal("edited by the user, now longer", File.ReadAllText(edited));
    }

    [Fact]
    public void Undo_leaves_a_legacy_folder_output_untouched()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        var folder = Path.Combine(d.Path, "old");
        var batch = BatchWithFolder(d, settings, folder, ("a.txt", "from the run"));
        batch.Outputs[0].Files.Clear(); // a journal written before folder contents were tracked

        var lines = BackupStore.Restore(batch);

        Assert.True(File.Exists(Path.Combine(folder, "a.txt")));
        Assert.Contains(lines, l => l.Contains("left in place"));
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
