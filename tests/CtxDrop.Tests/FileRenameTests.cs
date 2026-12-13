using System.Text.Json.Nodes;
using CtxDrop.Core;

namespace CtxDrop.Tests;

/// <summary>
/// file.rename: the pure name transform (every skip rule), the planner's collision
/// naming, and full runs through the pipeline — a rename moves the file, a skip
/// leaves it alone, and undo brings the old name back.
/// </summary>
public class FileRenameTests
{
    static DropAction A(string id) => ActionRegistry.Create(Make.Settings()).Single(a => a.Id == id);

    static Task<JobResult> Run(Settings settings, IReadOnlyDictionary<string, string> p, params InputItem[] items) =>
        new JobRunner(2).RunAsync(A("file.rename"), items, p, settings, new Tools(null), new Recorder(), CancellationToken.None);

    static Dictionary<string, string> P(string find, string replace) => new() { ["find"] = find, ["replace"] = replace };

    // ── The transform ────────────────────────────────────────────────────────

    [Fact]
    public void Transform_replaces_every_match_in_the_stem()
    {
        var r = FileRename.Transform("img-img-final", "img", "pic");
        Assert.True(r.Ok);
        Assert.Equal("pic-pic-final", r.NewStem);
    }

    [Fact]
    public void Transform_can_delete_the_found_text()
    {
        var r = FileRename.Transform("report-draft", "-draft", "");
        Assert.True(r.Ok);
        Assert.Equal("report", r.NewStem);
    }

    [Fact]
    public void Transform_skips_an_empty_find()
    {
        var r = FileRename.Transform("report", "", "x");
        Assert.False(r.Ok);
        Assert.Equal("Enter the text to find.", r.SkipReason);
    }

    [Fact]
    public void Transform_skips_a_name_without_the_find_text()
    {
        var r = FileRename.Transform("report", "draft", "final");
        Assert.False(r.Ok);
        Assert.Equal("The name does not contain 'draft'.", r.SkipReason);
    }

    [Fact]
    public void Transform_skips_when_nothing_would_change()
    {
        var r = FileRename.Transform("report", "port", "port");
        Assert.False(r.Ok);
        Assert.Equal("The name would not change.", r.SkipReason);
    }

    [Fact]
    public void Transform_skips_a_name_that_would_become_empty()
    {
        var r = FileRename.Transform("draft", "draft", "");
        Assert.False(r.Ok);
        Assert.Equal("That would leave the file with no name.", r.SkipReason);
    }

    [Fact]
    public void Transform_skips_an_illegal_character()
    {
        var r = FileRename.Transform("report", "port", "po/rt");
        Assert.False(r.Ok);
        Assert.Equal("The new name has a character Windows does not allow: '/'.", r.SkipReason);
    }

    [Fact]
    public void Transform_skips_a_trailing_dot()
    {
        var r = FileRename.Transform("report", "t", "t.");
        Assert.False(r.Ok);
        Assert.Equal("The new name cannot end with a dot or a space.", r.SkipReason);
    }

    // ── The plan ─────────────────────────────────────────────────────────────

    [Fact]
    public void Plan_gives_a_taken_name_the_2_treatment()
    {
        using var d = new TestDir();
        var planner = new OutputPlanner(Make.Settings());
        var first = planner.Reserve(d.Path, "new-name", ".txt");
        var second = planner.Reserve(d.Path, "new-name", ".txt");
        Assert.Equal(Path.Combine(d.Path, "new-name.txt"), first.FinalPath);
        Assert.Equal(Path.Combine(d.Path, "new-name_2.txt"), second.FinalPath);
    }

    // ── Full runs ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Run_renames_the_file_and_keeps_its_content()
    {
        using var d = new TestDir();
        var settings = Make.Settings();
        var path = d.File("old-name.txt", "hello");
        var item = Make.Item(path, d.Path);

        var r = await Run(settings, P("old", "new"), item);

        Assert.Equal(JobStatus.Done, r.Status);
        var renamed = Path.Combine(d.Path, "new-name.txt");
        Assert.Equal(renamed, r.Outputs.Single());
        Assert.False(File.Exists(path));
        Assert.Equal("hello", File.ReadAllText(renamed));
        Assert.Empty(Directory.GetFiles(d.Path, "*.partial*"));
    }

    [Fact]
    public async Task Run_steps_aside_when_the_new_name_is_taken()
    {
        using var d = new TestDir();
        var settings = Make.Settings();
        var path = d.File("report-draft.txt", "draft body");
        d.File("report-final.txt", "final body");
        var item = Make.Item(path, d.Path);

        var r = await Run(settings, P("draft", "final"), item);

        Assert.Equal(JobStatus.Done, r.Status);
        Assert.Equal(Path.Combine(d.Path, "report-final_2.txt"), r.Outputs.Single());
        Assert.Equal("final body", File.ReadAllText(Path.Combine(d.Path, "report-final.txt")));
    }

    [Fact]
    public async Task Run_skips_and_leaves_the_file_alone_when_the_find_text_is_absent()
    {
        using var d = new TestDir();
        var settings = Make.Settings();
        var path = d.File("report.txt", "body");
        var item = Make.Item(path, d.Path);

        var r = await Run(settings, P("draft", "final"), item);

        Assert.Equal(JobStatus.Skipped, r.Status);
        Assert.Empty(r.Outputs);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task Undo_puts_the_old_name_back()
    {
        using var d = new TestDir();
        var settings = Make.Settings();
        var path = d.File("before.txt", "body");
        var item = Make.Item(path, d.Path);

        var r = await Run(settings, P("before", "after"), item);
        Assert.Equal(JobStatus.Done, r.Status);
        var renamed = Path.Combine(d.Path, "after.txt");
        Assert.True(File.Exists(renamed));

        var batch = BackupStore.Find(settings, r.BackupBatchId!);
        Assert.NotNull(batch);
        BackupStore.Restore(batch);

        Assert.True(File.Exists(path));
        Assert.False(File.Exists(renamed));
        Assert.Equal("body", File.ReadAllText(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Undo_preserves_renamed_files_when_a_required_backup_is_unavailable(bool lockCopy)
    {
        using var d = new TestDir();
        var settings = Make.Settings();
        settings.BackupDirectory = Path.Combine(d.Path, "backups");
        var original = d.File("before.txt", new byte[] { 2, 4, 6 });
        var result = await Run(settings, P("before", "after"), Make.Item(original, d.Path));
        Assert.Equal(JobStatus.Done, result.Status);
        var renamed = Assert.Single(result.Outputs);
        var batch = BackupStore.Find(settings, result.BackupBatchId!)!;
        var journal = Path.Combine(batch.Dir, "batch.json");
        var before = File.ReadAllBytes(journal);
        var unavailable = Assert.Single(batch.Inputs).BackupFile!;
        var saved = File.ReadAllBytes(unavailable);
        if (!lockCopy) File.Delete(unavailable);
        using (var held = lockCopy ? File.Open(unavailable, FileMode.Open, FileAccess.Read, FileShare.None) : null)
        {
            var failure = Record.Exception(() => BackupStore.Restore(batch));

            Assert.False(File.Exists(original));
            Assert.Equal(saved, File.ReadAllBytes(renamed));
            Assert.IsAssignableFrom<IOException>(failure);
            Assert.Equal("completed", batch.Status);
            Assert.Null(batch.UndoneUtc);
            Assert.Equal(before, File.ReadAllBytes(journal));
        }

        if (!lockCopy) File.WriteAllBytes(unavailable, saved);
        BackupStore.Restore(batch);
        Assert.Equal(saved, File.ReadAllBytes(original));
        Assert.False(File.Exists(renamed));
        Assert.Equal("undone", BackupStore.Find(settings, batch.Id)!.Status);
    }

    [Fact]
    public async Task Mcp_undo_reports_a_missing_copy_as_an_error_and_keeps_the_renamed_file()
    {
        using var d = new TestDir();
        var settings = Make.Settings();
        settings.BackupDirectory = Path.Combine(d.Path, "backups");
        var original = d.File("before.txt", "the only remaining bytes");
        var result = await Run(settings, P("before", "after"), Make.Item(original, d.Path));
        Assert.Equal(JobStatus.Done, result.Status);
        var renamed = Assert.Single(result.Outputs);
        var batch = BackupStore.Find(settings, result.BackupBatchId!)!;
        File.Delete(Assert.Single(batch.Inputs).BackupFile!);

        var reply = await McpServer.HandleAsync("tools/call", new JsonObject
        {
            ["name"] = "ctxdrop_undo_backup",
            ["arguments"] = new JsonObject { ["id"] = batch.Id },
        }, settings, CancellationToken.None);

        Assert.True((bool)reply["isError"]!);
        var details = reply["structuredContent"]!;
        Assert.False((bool)details["ok"]!);
        Assert.Equal("restore_blocked", (string?)details["error"]!["code"]);
        Assert.Equal("the only remaining bytes", File.ReadAllText(renamed));
        Assert.False(File.Exists(original));
        Assert.Equal("completed", BackupStore.Find(settings, batch.Id)!.Status);
    }
}
