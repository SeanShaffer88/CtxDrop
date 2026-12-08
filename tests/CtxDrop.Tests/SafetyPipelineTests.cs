namespace CtxDrop.Tests;

/// <summary>The safety foundation at the runner level: pre-flight refusals happen before any
/// file is touched, a bad output is quarantined instead of committed, and a finished run can
/// be undone from its backup batch.</summary>
public class SafetyPipelineTests
{
    static Settings SettingsFor(TestDir d)
    {
        var s = Make.Settings();
        s.BackupDirectory = Path.Combine(d.Path, "backups");
        return s;
    }

    static Task<JobResult> Run(DropAction action, Settings settings, params InputItem[] items) =>
        new JobRunner(2).RunAsync(action, items, Make.NoParams, settings, new Tools(null), new Recorder(), CancellationToken.None);

    static DropAction Action(string id, Func<JobContext, CancellationToken, Task> run, bool mayTouch = false) => new()
    {
        Id = id, Title = id, Section = Sections.File, Run = run, MayTouchInputs = mayTouch,
    };

    [Fact]
    public async Task Preflight_refuses_a_missing_tool_before_touching_anything()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        var item = Make.Item(d.File("clip.mp4", "fake"), d.Path);
        var ran = false;
        var action = new DropAction
        {
            Id = "test.needsffmpeg", Title = "Needs FFmpeg", Section = Sections.Video,
            NeedsFfmpeg = _ => true,
            Run = (c, ct) => { ran = true; return Task.CompletedTask; },
        };

        var r = await Run(action, settings, item);

        Assert.Equal(JobStatus.Failed, r.Status);
        Assert.Contains("FFmpeg", r.Message);
        Assert.False(ran);
        Assert.Empty(BackupStore.List(settings));
    }

    [Fact]
    public async Task Preflight_refuses_a_file_that_no_longer_exists()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        var path = d.File("gone.txt", "here a moment ago");
        var item = Make.Item(path, d.Path);
        File.Delete(path);

        var r = await Run(Action("test.noop", (c, ct) => Task.CompletedTask), settings, item);

        Assert.Equal(JobStatus.Failed, r.Status);
        Assert.Contains("no longer exists", r.Message);
    }

    [Fact]
    public async Task A_bad_output_is_quarantined_and_the_original_untouched()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        var source = d.File("report.txt", "the original words");
        var item = Make.Item(source, d.Path);
        var action = Action("test.badpdf", (c, ct) =>
        {
            var o = c.NewOutput(".pdf", "_made");
            File.WriteAllText(o.TempPath, "this is not a pdf at all");
            return Task.CompletedTask;
        });

        var r = await Run(action, settings, item);

        Assert.Equal(JobStatus.Failed, r.Status);
        Assert.Contains("didn't check out", r.Message);
        Assert.False(File.Exists(Path.Combine(d.Path, "report.pdf")));
        Assert.Equal("the original words", File.ReadAllText(source));
        var batch = Assert.Single(BackupStore.List(settings));
        Assert.Equal("failed", batch.Status);
        Assert.True(Directory.Exists(Path.Combine(batch.Dir, "quarantine")));
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(batch.Dir, "quarantine")));
    }

    [Fact]
    public async Task A_finished_run_is_undone_from_its_batch()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        var item = Make.Item(d.Png("pic.png", 40, 30), d.Path);
        var convert = ActionRegistry.Create(settings).Single(a => a.Id == "image.jpg");

        var r = await Run(convert, settings, item);

        Assert.Equal(JobStatus.Done, r.Status);
        var output = Assert.Single(r.Outputs);
        Assert.True(File.Exists(output));
        var batch = Assert.Single(BackupStore.List(settings));
        Assert.Equal("completed", batch.Status);

        var lines = BackupStore.Restore(batch);
        Assert.False(File.Exists(output));
        Assert.Contains(lines, l => l.Contains("removed"));
        Assert.True(File.Exists(item.Path)); // the original was never in danger
    }

    [Fact]
    public async Task A_custom_style_run_that_rewrites_its_input_can_be_undone()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        var path = d.File("data.txt", "original content");
        var item = Make.Item(path, d.Path);
        var action = Action("test.rewriter", (c, ct) =>
        {
            File.WriteAllText(c.Item.Path, "rewritten by the outside program");
            return Task.CompletedTask;
        }, mayTouch: true);

        var r = await Run(action, settings, item);

        Assert.Equal(JobStatus.Done, r.Status);
        Assert.Equal("rewritten by the outside program", File.ReadAllText(path));
        var batch = Assert.Single(BackupStore.List(settings));
        BackupStore.Restore(batch);
        Assert.Equal("original content", File.ReadAllText(path));
    }
}
