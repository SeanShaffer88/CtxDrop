using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

public class FailedRunRetryTests
{
    static Settings Beside { get; } = new();
    static RunOutputRoute Route { get; } = new("beside", null);

    static DropAction Action(bool mutates = false, bool batch = false, string id = "image.test") => new()
    {
        Id = id, Title = "Test action", Section = Sections.Image,
        Mode = batch ? ActionMode.Batch : ActionMode.PerFile,
        MayTouchInputs = mutates,
        Run = (_, _) => Task.CompletedTask,
    };

    static RunFileRecord Record(string path, RunFileState state)
    {
        var fp = InputFingerprint.Take(path);
        return new() { InputPath = path, InputSize = fp.Size, InputWriteUtc = fp.WriteUtc, State = state };
    }

    [Fact]
    public void A_mixed_run_seeds_only_exact_failed_unchanged_files_with_saved_values()
    {
        using var files = new TestDir();
        var made = files.File("made.jpg", "already done");
        var bad = files.File("bad.jpg", "failed");
        var edited = files.File("edited.jpg", "old");
        var unknown = files.File("stopped.jpg", "not settled");
        var missing = files.File("missing.jpg", "gone");
        var ambiguous = files.File("ambiguous.jpg", "contradictory history");
        var run = new RunRecord
        {
            Id = "original",
            ActionId = "image.test",
            OutputRoute = Route,
            Files =
            [
                Record(made, RunFileState.Done),
                Record(bad, RunFileState.Failed),
                Record(unknown, RunFileState.Uncertain),
                Record(edited, RunFileState.Failed),
                Record(missing, RunFileState.Failed),
                Record(ambiguous, RunFileState.Failed),
                Record(ambiguous, RunFileState.Done),
            ],
            Parameters = new() { ["quality"] = "92" },
        };
        files.File("edited.jpg", "new, longer content");
        File.Delete(missing);

        var seed = Assert.IsType<PendingRun>(FailedRunRetry.Seed(run, Action(), Beside));
        Assert.NotEqual(run.Id, seed.Id);
        Assert.Equal([bad], seed.Paths);
        Assert.Equal("92", seed.Parameters["quality"]);
        Assert.NotSame(run.Parameters, seed.Parameters);
        Assert.Equal([bad], FailedRunRetry.Revalidate(seed, Action(), Beside,
            [Make.Item(made, files.Path), Make.Item(bad, files.Path), Make.Item(unknown, files.Path)]).Select(item => item.Path));
        Assert.Equal("already done", File.ReadAllText(made));
        Assert.Equal("failed", File.ReadAllText(bad));
    }

    [Fact]
    public void No_retry_can_use_private_or_unavailable_actions_or_replay_whole_batch()
    {
        using var files = new TestDir();
        var bad = files.File("a.txt", "a");
        var run = new RunRecord { ActionId = "image.test", OutputRoute = Route, Files = [Record(bad, RunFileState.Failed)] };

        Assert.Null(FailedRunRetry.Seed(run, null, Beside));
        Assert.Null(FailedRunRetry.Seed(run, Action(id: "other"), Beside));
        Assert.Null(FailedRunRetry.Seed(run, Action(mutates: true), Beside));
        Assert.Null(FailedRunRetry.Seed(run, Action(batch: true), Beside));

        run.RequiresPrivateInput = true;
        Assert.Null(FailedRunRetry.Seed(run, Action(), Beside));
    }

    [Fact]
    public void A_retry_never_expands_a_failed_path_that_became_a_folder()
    {
        using var files = new TestDir();
        var failed = files.File("failed.txt", "some old data");
        var run = new RunRecord { ActionId = "image.test", OutputRoute = Route, Files = [Record(failed, RunFileState.Failed)] };
        var seed = Assert.IsType<PendingRun>(FailedRunRetry.Seed(run, Action(), Beside));

        File.Delete(failed);
        var unrelated = files.File("failed.txt/was-not-in-the-run.txt", "new file");
        Assert.Empty(PathIngest.Ingest(seed.Paths, 100, expandFolders: false).Items);
        Assert.Empty(FailedRunRetry.Revalidate(seed, Action(), Beside, [Make.Item(unrelated, files.Path)]));
        Assert.Equal("new file", File.ReadAllText(unrelated));
    }

    [Fact]
    public void A_change_after_the_button_was_offered_blocks_the_retry()
    {
        using var files = new TestDir();
        var bad = files.File("not-done.txt", "failed");
        var run = new RunRecord { ActionId = "image.test", OutputRoute = Route, Files = [Record(bad, RunFileState.Failed)] };
        var seed = Assert.IsType<PendingRun>(FailedRunRetry.Seed(run, Action(), Beside));
        files.File("not-done.txt", "replaced content");

        Assert.Empty(FailedRunRetry.Revalidate(seed, Action(), Beside, [Make.Item(bad, files.Path)]));
        Assert.Null(FailedRunRetry.Seed(run, Action(), Beside));
    }

    [Fact]
    public void A_retry_refuses_unknown_or_different_output_policies()
    {
        using var files = new TestDir();
        var bad = files.File("input.txt", "old");
        var run = new RunRecord { ActionId = "image.test", Files = [Record(bad, RunFileState.Failed)] };
        var fixedFolder = new Settings { OutputLocation = "folder", OutputFolder = files.Path };
        var chosenSubfolder = new Settings { OutputLocation = "subfolder", SubfolderName = "Exports" };

        // Legacy null OutputDir cannot distinguish beside from a named subfolder.
        Assert.Null(FailedRunRetry.Seed(run, Action(), Beside));
        run.OutputDir = files.Path;
        Assert.Null(FailedRunRetry.Seed(run, Action(), Beside));
        Assert.NotNull(FailedRunRetry.Seed(run, Action(), fixedFolder)); // Legacy fixed route is explicit.
        run.MixedOutputRoute = true;
        Assert.Null(FailedRunRetry.Seed(run, Action(), fixedFolder));
        run.MixedOutputRoute = false;

        run.OutputRoute = new("subfolder", "Exports");
        var seed = Assert.IsType<PendingRun>(FailedRunRetry.Seed(run, Action(), chosenSubfolder));
        Assert.Empty(FailedRunRetry.Revalidate(seed, Action(), fixedFolder, [Make.Item(bad, files.Path)]));
    }

    [Fact]
    public void The_retry_output_planner_refuses_unwritable_destination_without_a_fallback()
    {
        using var files = new TestDir();
        var path = files.File("not-a-folder.txt", "not a folder");
        var settings = new Settings { OutputLocation = "folder", OutputFolder = path };
        Assert.Throws<ToolException>(() => new OutputPlanner(settings, allowFallback: false).ResolveDir(files.Path));
        Assert.Equal("not a folder", File.ReadAllText(path));
    }

    [Fact]
    public async Task A_retry_in_an_unwritable_folder_returns_a_result_without_running_the_handler()
    {
        using var files = new TestDir();
        var destination = files.File("not-a-folder.txt", "not a folder");
        var input = files.File("input.txt", "unchanged");
        var settings = Make.Settings();
        settings.OutputLocation = "folder";
        settings.OutputFolder = destination;
        bool started = false;
        var action = new DropAction
        {
            Id = "test.retry.refusal", Title = "Retry test", Section = Sections.File,
            Run = (_, _) => { started = true; return Task.CompletedTask; },
        };

        var result = await new JobRunner(1).RunAsync(action, [Make.Item(input, files.Path)],
            Make.NoParams, settings, new Tools(null, null), new Recorder(), CancellationToken.None,
            batchProgress: null, runId: null, allowOutputFallback: false);

        Assert.Equal(JobStatus.Failed, result.Status);
        Assert.Contains("original output folder", result.Message);
        Assert.False(started);
        Assert.Empty(result.Outputs);
        Assert.Equal("unchanged", File.ReadAllText(input));
        Assert.Equal("not a folder", File.ReadAllText(destination));
    }

    [Fact]
    public void The_run_journal_records_its_route_and_disables_retry_if_that_route_changes()
    {
        using var files = new TestDir();
        var bad = Make.Item(files.File("input.txt", "old"), files.Path);
        var history = Path.Combine(files.Path, "history.json");
        var action = Action();
        RunHistory.JobStarted("run", action, Make.NoParams, files.Path, [bad],
            new RunOutputRoute("folder", files.Path), history);
        RunHistory.JobFinished("run", [bad], new(JobStatus.Failed, [], null, null), history);
        var settings = new Settings { OutputLocation = "folder", OutputFolder = files.Path };
        var known = Assert.Single(RunHistory.Load(history));
        Assert.NotNull(FailedRunRetry.Seed(known, action, settings));

        RunHistory.JobStarted("run", action, Make.NoParams, null, [bad], new RunOutputRoute("beside", null), history);
        RunHistory.JobFinished("run", [bad], new(JobStatus.Failed, [], null, null), history);
        var mixed = Assert.Single(RunHistory.Load(history));
        Assert.True(mixed.MixedOutputRoute);
        Assert.Null(FailedRunRetry.Seed(mixed, action, settings));
    }

    [Fact]
    public void The_immediate_result_does_not_retry_an_older_failure_from_a_resumed_journal()
    {
        using var files = new TestDir();
        var old = files.File("old.txt", "old failure");
        var shown = files.File("shown.txt", "failure in the result");
        var run = new RunRecord
        {
            ActionId = "image.test", OutputRoute = Route,
            Files = [Record(old, RunFileState.Failed), Record(shown, RunFileState.Failed)],
        };
        var seed = Assert.IsType<PendingRun>(FailedRunRetry.Seed(run, Action(), Beside,
            shownFailures: new HashSet<string>(PathIdentity.Comparer) { shown }));
        Assert.Equal([shown], seed.Paths);
    }
}
