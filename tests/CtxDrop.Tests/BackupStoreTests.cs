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

        File.WriteAllText(original, "after - the outside program rewrote it");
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
        BackupStore.RecordOutputs(batch,
        [
            new OutputTarget { FinalPath = untouched, TempPath = untouched },
            new OutputTarget { FinalPath = edited, TempPath = edited },
        ]);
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
    public void Restore_keeps_an_edit_before_it_locks_the_existing_result()
    {
        using var d = new TestDir();
        var original = d.File("note.txt", "saved original");
        var output = d.File("output.txt", "result");
        var batch = BackupStore.Begin(SettingsFor(d), FakeAction());
        BackupStore.RecordInput(batch, original, copy: true);
        File.WriteAllText(original, "processed");
        BackupStore.RecordOutputs(batch, [new OutputTarget { FinalPath = output, TempPath = output }]);
        BackupStore.Save(batch);

        Assert.Throws<BackupStore.RestoreBlockedException>(() => BackupStore.Restore(batch, null,
            beforeCheckingExistingInput: path => File.WriteAllText(path, "new edit")));
        Assert.Equal("new edit", File.ReadAllText(original));
        Assert.Equal("result", File.ReadAllText(output));
        Assert.Equal("saved original", File.ReadAllText(batch.Inputs.Single().BackupFile!));
        var journal = BackupStore.Load(batch.Dir)!;
        Assert.True(journal.Held);
        Assert.Equal("completed", journal.Status);
    }

    [Fact]
    public void Restore_waits_for_an_editor_to_release_the_file_before_retrying()
    {
        using var d = new TestDir();
        var original = d.File("note.txt", "saved original");
        var batch = BackupStore.Begin(SettingsFor(d), FakeAction());
        BackupStore.RecordInput(batch, original, copy: true);
        File.WriteAllText(original, "processed");
        BackupStore.RecordInputResults(batch);
        BackupStore.Save(batch);

        FileStream? editor = null;
        try
        {
            Assert.Throws<BackupStore.RestoreBlockedException>(() => BackupStore.Restore(batch, null,
                beforeCheckingExistingInput: path => editor = new FileStream(path, FileMode.Open, FileAccess.Write,
                    FileShare.ReadWrite | FileShare.Delete)));
            Assert.NotNull(editor);
            Assert.True(BackupStore.Load(batch.Dir)!.Held);
        }
        finally { editor?.Dispose(); }

        Assert.Equal("processed", File.ReadAllText(original));
        BackupStore.Restore(BackupStore.Load(batch.Dir)!);
        Assert.Equal("saved original", File.ReadAllText(original));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Undo_keeps_a_replacement_output_even_if_its_contents_and_stamp_match(bool folderOutput)
    {
        using var d = new TestDir();
        var batch = BackupStore.Begin(SettingsFor(d), FakeAction());
        var output = Path.GetFullPath(d.File(folderOutput ? "export/made.txt" : "made.txt", "exported content"));
        var root = folderOutput ? Path.GetDirectoryName(output)! : output;
        BackupStore.RecordOutputs(batch, [new OutputTarget { FinalPath = root, TempPath = root, IsFolder = folderOutput }]);
        var writeTime = File.GetLastWriteTimeUtc(output);
        string kept = Path.Combine(d.Path, "former-export.txt");
        int calls = 0;

        BackupStore.Restore(batch, null, beforeCheckingOutput: path =>
        {
            if (!string.Equals(path, output, StringComparison.OrdinalIgnoreCase)) return;
            calls++;
            File.Move(path, kept);
            File.WriteAllText(path, "exported content");
            File.SetLastWriteTimeUtc(path, writeTime);
        });

        Assert.Equal(1, calls);
        Assert.Equal("exported content", File.ReadAllText(output));
        Assert.Equal("exported content", File.ReadAllText(kept));
    }

    [Fact]
    public void Restore_lock_does_not_allow_an_editor_to_open_for_write_or_rename()
    {
        using var d = new TestDir();
        var path = d.File("note.txt", "my file");
        var other = Path.Combine(d.Path, "renamed.txt");
        using (WindowsRestoreHandle.Open(path))
        {
            Assert.ThrowsAny<IOException>(() =>
            {
                using var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            });
            Assert.ThrowsAny<IOException>(() => File.Move(path, other));
        }
        Assert.Equal("my file", File.ReadAllText(path));
        Assert.False(File.Exists(other));
    }

    [Fact]
    public void Undo_does_not_remove_an_empty_folder_the_user_added()
    {
        using var d = new TestDir();
        var folder = Path.Combine(d.Path, "pages");
        var batch = BatchWithFolder(d, SettingsFor(d), folder, ("from-run/a.txt", "generated"));
        var added = Path.Combine(folder, "created-later");
        Directory.CreateDirectory(added);

        BackupStore.Restore(batch);

        Assert.True(Directory.Exists(added));
        Assert.False(Directory.Exists(Path.Combine(folder, "from-run")));
    }

    [Fact]
    public void Legacy_fingerprint_only_does_not_authorize_output_removal()
    {
        using var d = new TestDir();
        var path = d.File("legacy.txt", "keep this");
        var batch = BackupStore.Begin(SettingsFor(d), FakeAction());
        batch.Outputs.Add(new BackupOutput { Path = path, Fingerprint = FileFingerprint.Of(path) });

        var lines = BackupStore.Restore(batch);

        Assert.Equal("keep this", File.ReadAllText(path));
        Assert.Contains(lines, l => l.Contains("left in place"));
    }

    [Fact]
    public void Restore_preserves_both_versions_if_the_name_is_taken_during_publication()
    {
        using var d = new TestDir();
        var original = d.File("note.txt", "saved original");
        var output = d.File("added.txt", "other output");
        var batch = BackupStore.Begin(SettingsFor(d), FakeAction());
        BackupStore.RecordInput(batch, original, copy: true);
        File.WriteAllText(original, "processed");
        BackupStore.RecordOutputs(batch, [new OutputTarget { FinalPath = output, TempPath = output }]);
        BackupStore.Save(batch);

        var error = Assert.Throws<BackupStore.RestoreBlockedException>(() => BackupStore.Restore(batch, path =>
        {
            Assert.Equal(original, path);
            using var arrived = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            arrived.Write("new edit"u8);
        }));

        var journal = BackupStore.Load(batch.Dir)!;
        var recovery = Assert.Single(journal.RestoreHolds);
        Assert.Equal(original, recovery.InputPath);
        Assert.Contains(recovery.HeldPath, error.Message);
        Assert.True(journal.Held);
        Assert.Equal("completed", journal.Status);
        Assert.Equal("new edit", File.ReadAllText(original));
        Assert.Equal("processed", File.ReadAllText(recovery.HeldPath));
        Assert.Equal("saved original", File.ReadAllText(batch.Inputs.Single().BackupFile!));
        Assert.Equal("other output", File.ReadAllText(output));
        Assert.Empty(Directory.EnumerateFiles(d.Path, "*.partial"));
    }

    [Fact]
    public void Undo_does_not_remove_a_file_also_listed_as_an_input()
    {
        using var d = new TestDir();
        var path = d.File("note.txt", "my file");
        var batch = BackupStore.Begin(SettingsFor(d), FakeAction());
        BackupStore.RecordInput(batch, path, copy: true);
        BackupStore.RecordOutputs(batch, [new OutputTarget { FinalPath = path, TempPath = path }]);

        var lines = BackupStore.Restore(batch);

        Assert.Equal("my file", File.ReadAllText(path));
        Assert.Contains(lines, l => l.Contains("also a batch input"));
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
