namespace CtxDrop.Tests;

public sealed class BackupCopyTests
{
    static (BackupBatch Batch, string Original, string Output) MakeBatch(TestDir d, byte[] saved)
    {
        var settings = Make.Settings();
        settings.BackupDirectory = Path.Combine(d.Path, "backups");
        var batch = BackupStore.Begin(settings, new DropAction
        {
            Id = "test.backup-copy", Title = "Backup fixture", Section = Sections.File,
            Run = (_, _) => Task.CompletedTask,
        });
        var original = d.File("original.txt", saved);
        var output = d.File("output.txt", "output bytes");
        BackupStore.RecordInput(batch, original, copy: true);
        BackupStore.RecordOutputs(batch, [new OutputTarget { FinalPath = output, TempPath = output }]);
        BackupStore.Save(batch);
        File.WriteAllText(original, "later edit");
        return (batch, original, output);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Save_keeps_current_file_and_journal(bool empty)
    {
        using var d = new TestDir();
        byte[] bytes = empty ? [] : [0x00, 0x82, 0xff];
        var (batch, original, output) = MakeBatch(d, bytes);
        var savedCopy = batch.Inputs.Single().BackupFile!;
        var journal = Path.Combine(batch.Dir, "batch.json");
        var journalBytes = File.ReadAllBytes(journal);
        var target = Path.Combine(d.Path, "original (backup).txt");

        Assert.Equal(BackupCopy.Result.Saved, BackupCopy.Save(BackupStore.Load(batch.Dir)!, target));

        Assert.Equal(bytes, File.ReadAllBytes(target));
        Assert.Equal(bytes, File.ReadAllBytes(savedCopy));
        Assert.Equal("later edit", File.ReadAllText(original));
        Assert.Equal("output bytes", File.ReadAllText(output));
        Assert.Equal(journalBytes, File.ReadAllBytes(journal));
        Assert.Empty(Directory.EnumerateFiles(d.Path, "*.partial"));
    }

    [Fact]
    public void A_taken_name_and_a_name_in_the_store_are_not_modified()
    {
        using var d = new TestDir();
        var (batch, original, output) = MakeBatch(d, [17]);
        var other = d.File("taken.txt", "keep me");
        string journal = Path.Combine(batch.Dir, "batch.json");
        byte[] journalBytes = File.ReadAllBytes(journal);

        Assert.Equal(BackupCopy.Result.NameTaken, BackupCopy.Save(batch, other));
        Assert.Equal(BackupCopy.Result.NameTaken, BackupCopy.Save(batch, original));
        Assert.Equal(BackupCopy.Result.NameTaken, BackupCopy.Save(batch, output));
        Assert.Equal(BackupCopy.Result.Unavailable, BackupCopy.Save(batch, journal));
        Assert.Equal(BackupCopy.Result.Unavailable, BackupCopy.Save(batch, Path.Combine(batch.Dir, "extra.txt")));

        Assert.Equal("keep me", File.ReadAllText(other));
        Assert.Equal("later edit", File.ReadAllText(original));
        Assert.Equal("output bytes", File.ReadAllText(output));
        Assert.Equal(journalBytes, File.ReadAllBytes(journal));
        Assert.False(File.Exists(Path.Combine(batch.Dir, "extra.txt")));
        Assert.Empty(Directory.EnumerateFiles(d.Path, "*.partial"));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("locked")]
    [InlineData("outside")]
    [InlineData("multiple")]
    public void Unavailable_or_ambiguous_original_does_not_create_an_output(string state)
    {
        using var d = new TestDir();
        var (batch, original, output) = MakeBatch(d, [17]);
        var input = batch.Inputs.Single();
        var saved = input.BackupFile!;
        var target = Path.Combine(d.Path, "not-created.txt");
        var journal = Path.Combine(batch.Dir, "batch.json");
        var journalBytes = File.ReadAllBytes(journal);
        if (state == "missing") File.Delete(saved);
        if (state == "outside") input.BackupFile = d.File("not-a-backup.txt", "outside the batch");
        if (state == "multiple") BackupStore.RecordInput(batch, d.File("other.txt", "two"), copy: true);

        using (var locked = state == "locked" ? File.Open(saved, FileMode.Open, FileAccess.Read, FileShare.None) : null)
            Assert.Equal(BackupCopy.Result.Unavailable, BackupCopy.Save(batch, target));

        Assert.False(File.Exists(target));
        Assert.Equal("later edit", File.ReadAllText(original));
        Assert.Equal("output bytes", File.ReadAllText(output));
        Assert.Equal(journalBytes, File.ReadAllBytes(journal));
        Assert.Empty(Directory.EnumerateFiles(d.Path, "*.partial"));
    }

    [Fact]
    public void A_name_taken_while_copying_wins_and_the_stage_is_removed()
    {
        using var d = new TestDir();
        var target = Path.Combine(d.Path, "raced.txt");
        Assert.Equal(BackupCopy.Result.NameTaken, BackupCopy.SaveToNewPath(target, stage =>
        {
            File.WriteAllText(stage, "copied bytes");
            File.SetAttributes(stage, FileAttributes.ReadOnly);
            File.WriteAllText(target, "not CtxDrop's file");
        }));
        Assert.Equal("not CtxDrop's file", File.ReadAllText(target));
        Assert.Equal([target], Directory.GetFiles(d.Path));
    }

    [Fact]
    public void An_interrupted_copy_does_not_publish_or_leave_its_partial_file()
    {
        using var d = new TestDir();
        var target = Path.Combine(d.Path, "failed.txt");
        Assert.Throws<IOException>(() => BackupCopy.SaveToNewPath(target, stage =>
        {
            File.WriteAllText(stage, "partial bytes");
            throw new IOException("fixture interrupted");
        }));
        Assert.Empty(Directory.GetFiles(d.Path));
    }

    [Fact]
    public void Copy_preserves_the_Windows_download_mark()
    {
        using var d = new TestDir();
        var (batch, _, _) = MakeBatch(d, [17]);
        var source = batch.Inputs.Single().BackupFile!;
        var target = Path.Combine(d.Path, "marked-copy.txt");
        const string zone = ":Zone.Identifier";
        const string mark = "[ZoneTransfer]\r\nZoneId=3\r\n";
        File.WriteAllText(source + zone, mark);

        Assert.Equal(BackupCopy.Result.Saved, BackupCopy.Save(batch, target));
        Assert.Equal(mark, File.ReadAllText(target + zone));
        Assert.Equal(mark, File.ReadAllText(source + zone));
    }
}
