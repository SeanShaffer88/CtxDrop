namespace CtxDrop.Tests;

/// <summary>
/// The run journal: jobs record their results as they finish, a crash leaves the
/// unfinished files uncertain, and a resume decides from the record — done files
/// skip, changed files are flagged, uncertain files wait for a yes.
/// </summary>
public class RunHistoryTests
{
    static readonly DropAction Action = new() { Id = "file.hash", Title = "Hash a file", Section = "File" };
    static readonly IReadOnlyDictionary<string, string> Params =
        new Dictionary<string, string> { ["algo"] = "sha256" };

    static string Journal(TestDir d) => Path.Combine(d.Path, "runs.json");

    static RunRecord OnlyRun(TestDir d) => Assert.Single(RunHistory.Load(Journal(d)));

    static RunFileRecord Entry(RunRecord run, string path) =>
        Assert.Single(run.Files, f => f.InputPath == path);

    [Fact]
    public void A_finished_job_settles_its_file_as_done_with_its_outputs()
    {
        using var d = new TestDir();
        var file = d.File("a.txt", "hello");
        var item = Make.Item(file, d.Path);
        var output = Path.Combine(d.Path, "a.hash.txt");

        RunHistory.JobStarted("run-1", Action, Params, d.Path, [item], Journal(d));
        RunHistory.JobFinished("run-1", [item], new JobResult(JobStatus.Done, [output], null, null), Journal(d));

        var run = OnlyRun(d);
        Assert.Equal("file.hash", run.ActionId);
        Assert.Equal("sha256", run.Parameters["algo"]);
        Assert.Equal(d.Path, run.OutputDir);
        Assert.NotNull(run.FinishedUtc);
        var entry = Entry(run, file);
        Assert.Equal(RunFileState.Done, entry.State);
        Assert.Equal([output], entry.Outputs);
        // The fingerprint is the file as the job found it.
        Assert.Equal(new FileInfo(file).Length, entry.InputSize);
    }

    [Fact]
    public void Results_land_as_each_job_finishes_not_at_the_end()
    {
        using var d = new TestDir();
        var a = Make.Item(d.File("a.txt", "a"), d.Path);
        var b = Make.Item(d.File("b.txt", "b"), d.Path);

        RunHistory.JobStarted("run-1", Action, Params, null, [a], Journal(d));
        RunHistory.JobFinished("run-1", [a], new JobResult(JobStatus.Done, [], null, null), Journal(d));
        RunHistory.JobStarted("run-1", Action, Params, null, [b], Journal(d));

        // The first job's result is already saved; the second is still open.
        var run = OnlyRun(d);
        Assert.Equal(RunFileState.Done, Entry(run, a.Path).State);
        Assert.Equal(RunFileState.Uncertain, Entry(run, b.Path).State);

        RunHistory.JobFinished("run-1", [b], new JobResult(JobStatus.Failed, [], "no", null), Journal(d));
        run = OnlyRun(d);
        Assert.Equal(RunFileState.Failed, Entry(run, b.Path).State);
        Assert.Empty(Entry(run, b.Path).Outputs);
    }

    [Fact]
    public void A_canceled_job_leaves_its_files_uncertain()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("a.txt", "a"), d.Path);

        RunHistory.JobStarted("run-1", Action, Params, null, [item], Journal(d));
        RunHistory.JobFinished("run-1", [item], JobResult.Canceled, Journal(d));

        Assert.Equal(RunFileState.Uncertain, Entry(OnlyRun(d), item.Path).State);
    }

    [Fact]
    public void A_skipped_job_settles_as_done()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("a.txt", "a"), d.Path);

        RunHistory.JobStarted("run-1", Action, Params, null, [item], Journal(d));
        RunHistory.JobFinished("run-1", [item], new JobResult(JobStatus.Skipped, [], "already done", null), Journal(d));

        Assert.Equal(RunFileState.Done, Entry(OnlyRun(d), item.Path).State);
    }

    [Fact]
    public void A_rerun_resets_the_earlier_verdict_until_the_new_result_lands()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("a.txt", "a"), d.Path);

        RunHistory.JobStarted("run-1", Action, Params, null, [item], Journal(d));
        RunHistory.JobFinished("run-1", [item], new JobResult(JobStatus.Failed, [], "no", null), Journal(d));
        RunHistory.JobStarted("run-1", Action, Params, null, [item], Journal(d));

        Assert.Equal(RunFileState.Uncertain, Entry(OnlyRun(d), item.Path).State);
    }

    [Fact]
    public void The_journal_keeps_only_the_newest_twenty_runs()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("a.txt", "a"), d.Path);
        for (int i = 0; i < RunHistory.MaxRuns + 1; i++)
            RunHistory.JobStarted($"run-{i}", Action, Params, null, [item], Journal(d));

        var runs = RunHistory.Load(Journal(d));
        Assert.Equal(RunHistory.MaxRuns, runs.Count);
        Assert.DoesNotContain(runs, r => r.Id == "run-0");
        Assert.Contains(runs, r => r.Id == $"run-{RunHistory.MaxRuns}");
        // Newest first, the order the Recent runs page shows.
        Assert.Equal($"run-{RunHistory.MaxRuns}", runs[0].Id);
    }

    [Fact]
    public void Resume_skips_done_files_that_still_match()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("a.txt", "a"), d.Path);
        RunHistory.JobStarted("run-1", Action, Params, null, [item], Journal(d));
        RunHistory.JobFinished("run-1", [item], new JobResult(JobStatus.Done, [], null, null), Journal(d));

        var plan = ResumePlanner.Plan([item.Path], OnlyRun(d));
        Assert.Equal([item.Path], plan.Skipped);
        Assert.Empty(plan.ToRun);
        Assert.Empty(plan.Changed);
        Assert.Empty(plan.Uncertain);
    }

    [Fact]
    public void Resume_flags_a_done_file_that_changed_and_runs_it_again()
    {
        using var d = new TestDir();
        var file = d.File("a.txt", "a");
        var item = Make.Item(file, d.Path);
        RunHistory.JobStarted("run-1", Action, Params, null, [item], Journal(d));
        RunHistory.JobFinished("run-1", [item], new JobResult(JobStatus.Done, [], null, null), Journal(d));

        // The file changes after the run: new content, a clearly later write time.
        File.WriteAllText(file, "a changed file, longer than before");
        File.SetLastWriteTimeUtc(file, Entry(OnlyRun(d), file).InputWriteUtc.AddHours(2));

        var plan = ResumePlanner.Plan([file], OnlyRun(d));
        Assert.Equal([file], plan.Changed);
        Assert.Equal([file], plan.ToRun);
        Assert.Empty(plan.Skipped);
    }

    [Fact]
    public void Resume_holds_uncertain_files_back_for_the_user_to_decide()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("a.txt", "a"), d.Path);
        RunHistory.JobStarted("run-1", Action, Params, null, [item], Journal(d));

        var plan = ResumePlanner.Plan([item.Path], OnlyRun(d));
        Assert.Equal([item.Path], plan.Uncertain);
        Assert.Empty(plan.ToRun);
        Assert.Empty(plan.Skipped);
    }

    [Fact]
    public void Resume_runs_failed_files_and_files_with_no_record()
    {
        using var d = new TestDir();
        var failed = Make.Item(d.File("a.txt", "a"), d.Path);
        var other = Make.Item(d.File("b.txt", "b"), d.Path);
        RunHistory.JobStarted("run-1", Action, Params, null, [failed], Journal(d));
        RunHistory.JobFinished("run-1", [failed], new JobResult(JobStatus.Failed, [], "no", null), Journal(d));

        var plan = ResumePlanner.Plan([failed.Path, other.Path], OnlyRun(d));
        Assert.Equal([failed.Path, other.Path], plan.ToRun);
        Assert.Empty(plan.Skipped);
        Assert.Empty(plan.Uncertain);

        // No record at all (a run saved before the journal existed): all run.
        var bare = ResumePlanner.Plan([failed.Path], null);
        Assert.Equal([failed.Path], bare.ToRun);
    }

    [Fact]
    public void An_uncertain_file_that_changed_runs_and_is_flagged()
    {
        using var d = new TestDir();
        var file = d.File("a.txt", "a");
        var item = Make.Item(file, d.Path);
        RunHistory.JobStarted("run-1", Action, Params, null, [item], Journal(d));

        File.WriteAllText(file, "changed while the app was closed");
        File.SetLastWriteTimeUtc(file, Entry(OnlyRun(d), file).InputWriteUtc.AddHours(2));

        var plan = ResumePlanner.Plan([file], OnlyRun(d));
        Assert.Equal([file], plan.ToRun);
        Assert.Equal([file], plan.Changed);
        Assert.Empty(plan.Uncertain);
    }

    [Fact]
    public void A_missing_journal_reads_as_no_history()
    {
        using var d = new TestDir();
        Assert.Empty(RunHistory.Load(Journal(d)));
    }
}
