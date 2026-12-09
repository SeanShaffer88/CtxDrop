using System.Text.Json;
using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

/// <summary>
/// The Undo button on the menu's done notice: it shows only for the last run, only
/// when that run recorded a completed backup batch with its journal on disk, and it
/// goes away once the batch is undone. The rule is UndoNotice over the real store,
/// so these tests run it end to end without a window; the wiring and the button's
/// mnemonic are pinned the way KeyboardAccessTests pins the other menus.
/// </summary>
public class UndoNoticeTests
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

    /// <summary>A saved batch for a run that made one output file.</summary>
    static BackupBatch CompletedBatch(TestDir d, Settings settings)
    {
        var batch = BackupStore.Begin(settings, FakeAction());
        var made = d.File("made.txt", "as the run left it");
        batch.Outputs.Add(new BackupOutput { Path = made, Fingerprint = FileFingerprint.Of(made) });
        BackupStore.Save(batch);
        return batch;
    }

    static JobResult Result(JobStatus status, BackupBatch? batch) =>
        new(status, [], null, null, BackupBatchId: batch?.Id);

    [Fact]
    public void A_completed_run_with_a_saved_batch_offers_undo()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        var batch = CompletedBatch(d, settings);

        Assert.True(UndoNotice.CanUndo(batch));
        var offered = UndoNotice.BatchesForRun(settings, [Result(JobStatus.Done, batch)]);
        Assert.Equal([batch.Id], offered.Select(b => b.Id).ToArray());
    }

    [Fact]
    public void A_run_that_recorded_no_batch_offers_no_undo()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);

        Assert.Empty(UndoNotice.BatchesForRun(settings, [Result(JobStatus.Done, null)]));
        Assert.Empty(UndoNotice.BatchesForRun(settings,
            [new JobResult(JobStatus.Done, [], null, null, BackupBatchId: "no-such-batch")]));
        Assert.False(UndoNotice.CanUndo(null));
    }

    [Fact]
    public void A_failed_or_canceled_run_offers_no_undo()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        var batch = CompletedBatch(d, settings);

        Assert.Empty(UndoNotice.BatchesForRun(settings, [Result(JobStatus.Failed, batch)]));
        Assert.Empty(UndoNotice.BatchesForRun(settings, [Result(JobStatus.Canceled, batch)]));
        Assert.Empty(UndoNotice.BatchesForRun(settings, [Result(JobStatus.Skipped, batch)]));
    }

    [Fact]
    public void A_batch_that_is_not_completed_or_not_saved_offers_no_undo()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);

        var failed = CompletedBatch(d, settings);
        failed.Status = "failed";
        BackupStore.Save(failed);
        Assert.False(UndoNotice.CanUndo(BackupStore.Find(settings, failed.Id)));

        var unsaved = BackupStore.Begin(settings, FakeAction()); // never Saved: no journal on disk
        Assert.False(UndoNotice.CanUndo(unsaved));
    }

    [Fact]
    public void After_the_restore_the_offer_is_gone()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        var batch = CompletedBatch(d, settings);
        var results = new[] { Result(JobStatus.Done, batch) };
        Assert.Single(UndoNotice.BatchesForRun(settings, results));

        BackupStore.Restore(BackupStore.Find(settings, batch.Id)!);

        Assert.False(UndoNotice.CanUndo(BackupStore.Find(settings, batch.Id)));
        Assert.Empty(UndoNotice.BatchesForRun(settings, results));
    }

    // ── Wiring and keyboard access, read from source like KeyboardAccessTests ────

    static string SourceDir
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CtxDrop.slnx"))) dir = dir.Parent;
            return Path.Combine(dir!.FullName, "src", "CtxDrop");
        }
    }

    [Fact]
    public void The_done_notice_wires_the_button_to_the_shared_restore()
    {
        var menu = File.ReadAllText(Path.Combine(SourceDir, "UI", "MenuForm.cs"));
        Assert.Contains("UndoNotice.BatchesForRun", menu);
        Assert.Contains("Loc.T(\"button.undo\"", menu);
        Assert.Contains("BackupStore.Restore", menu); // the one restore path, no second copy
        var jobs = File.ReadAllText(Path.Combine(SourceDir, "Core", "Jobs.cs"));
        Assert.Contains("BackupBatchId: batch.Id", jobs); // the runner names the batch it saved
    }

    public static IEnumerable<object[]> Languages()
    {
        yield return ["en"];
        foreach (var l in Loc.Languages.Where(l => l.Code != "en")) yield return [l.Code];
    }

    static Dictionary<string, string> Table(string code) =>
        code == "en" ? LocalizationTests.EnglishKeys().Simple
        : JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(Path.Combine(SourceDir, "Localization", code + ".json")))!;

    static char? Mnemonic(string text)
    {
        for (int i = 0; i + 1 < text.Length; i++)
            if (text[i] == '&' && text[i + 1] != '&') return char.ToLowerInvariant(text[i + 1]);
        return null;
    }

    [Theory, MemberData(nameof(Languages))]
    public void Undo_button_mnemonic_exists_and_never_clashes_on_the_done_surface(string code)
    {
        var table = Table(code);
        var text = table["button.undo"];
        Assert.True(text.Count(c => c == '&') == 1, $"{code}:button.undo needs exactly one mnemonic marker: \"{text}\"");
        var letter = Mnemonic(text);
        Assert.True(letter != null, $"{code}:button.undo has no mnemonic letter: \"{text}\"");
        // The other buttons on the done surface: none may take the same letter.
        foreach (var key in new[] { "button.close", "button.copyPath", "button.copyPaths", "button.openOutputs" })
            Assert.NotEqual(letter, Mnemonic(table[key]));
    }
}
