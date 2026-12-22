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

    [Theory]
    [InlineData("unchanged")]
    [InlineData("edited")]
    [InlineData("replaced")]
    [InlineData("deleted")]
    [InlineData("legacy")]
    [InlineData("locked")]
    [InlineData("changed-both")]
    [InlineData("changed-input")]
    [InlineData("mismatched-path")]
    [InlineData("incomplete-stamp")]
    [InlineData("duplicate-path")]
    [InlineData("remote-path")]
    [InlineData("folder-path")]
    public async Task Resume_checks_the_committed_output_stamp(string mode)
    {
        using var d = new TestDir();
        var settings = Make.Settings();
        settings.BackupDirectory = Path.Combine(d.Path, "backups");
        var item = Make.Item(d.File("a.txt", "hello\nremove\n"), d.Path);
        var action = ActionRegistry.Create(settings).Single(a => a.Id == "text.filterlines");
        string id = Guid.NewGuid().ToString("N");
        var result = await new JobRunner(1).RunAsync(action, [item], new Dictionary<string,string> { ["find"] = "hello" },
            settings, new Tools(null), new Recorder(), default, runId: id);
        Assert.Equal(JobStatus.Done, result.Status);
        string output = Assert.Single(result.Outputs);
        var record = Assert.Single(RunHistory.Load(), r => r.Id == id);
        var entry = Entry(record, item.Path);
        Assert.Single(entry.OutputStamps!);
        if (mode is "edited" or "changed-both")
        {
            var last = File.GetLastWriteTimeUtc(output);
            string contents = File.ReadAllText(output);
            File.WriteAllText(output, new string('x', contents.Length));
            File.SetLastWriteTimeUtc(output, last);
        }
        if (mode == "replaced")
        {
            string replacement = d.File("replacement.txt", File.ReadAllText(output));
            File.SetLastWriteTimeUtc(replacement, File.GetLastWriteTimeUtc(output));
            File.Move(replacement, output, true);
        }
        if (mode == "deleted") File.Delete(output);
        if (mode == "legacy") entry.OutputStamps = null;
        if (mode is "changed-both" or "changed-input") File.AppendAllText(item.Path, "changed");
        if (mode == "mismatched-path") entry.OutputStamps![0] = entry.OutputStamps[0] with { Path = Path.Combine(d.Path, "different.txt") };
        if (mode == "incomplete-stamp") entry.OutputStamps![0] = entry.OutputStamps[0] with { Fingerprint = entry.OutputStamps[0].Fingerprint with { ChangeTime = null } };
        if (mode == "duplicate-path") { entry.Outputs.Add(output); entry.OutputStamps!.Add(entry.OutputStamps[0]); }
        if (mode == "remote-path")
        {
            entry.Outputs[0] = @"\\synthetic.invalid\share\file.txt";
            entry.OutputStamps![0] = entry.OutputStamps[0] with { Path = entry.Outputs[0] };
        }
        if (mode == "folder-path")
        {
            entry.Outputs[0] = Directory.CreateDirectory(Path.Combine(d.Path, "not-a-file")).FullName;
            entry.OutputStamps![0] = entry.OutputStamps[0] with { Path = entry.Outputs[0] };
        }
        using var lockOutput = mode == "locked" ? new FileStream(output, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null;
        var plan = ResumePlanner.Plan([item.Path], record);
        if (mode == "changed-input")
        {
            Assert.Equal([item.Path], plan.ToRun);
            Assert.Empty(plan.Uncertain);
        }
        else
        {
            Assert.Empty(plan.ToRun);
            if (mode == "unchanged") Assert.Equal([item.Path], plan.Skipped);
            else Assert.Equal([item.Path], plan.Uncertain);
        }
        Assert.Equal(mode is "changed-both" or "changed-input" ? "hello\nremove\nchanged" : "hello\nremove\n", File.ReadAllText(item.Path));
    }

    [Fact]
    public void A_locked_history_cannot_invalidate_an_old_verdict()
    {
        using var d = new TestDir();
        var selected = Make.Item(d.File("selected.txt", "selected"), d.Path);
        var held = Make.Item(d.File("held.txt", "held"), d.Path);
        string path = Journal(d);
        var settings = Make.Settings();
        var route = RunOutputRoute.FromSettings(settings);
        Assert.True(RunHistory.JobStarted("run", Action, Params, null, [selected, held], route, path));
        RunHistory.JobFinished("run", [selected, held], new JobResult(JobStatus.Done, [], null, null), path);
        byte[] prior = File.ReadAllBytes(path);
        using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.False(RunHistory.JobStarted("run", Action, Params, null, [selected], route, path));
            Assert.Equal(prior, File.ReadAllBytes(path));
            Assert.Empty(Directory.GetFiles(d.Path, "runs.json.*.tmp"));
        }
        Assert.True(RunHistory.JobStarted("run", Action, Params, null, [selected], route, path));
        var restored = OnlyRun(d);
        Assert.Equal(RunFileState.Uncertain, Entry(restored, selected.Path).State);
        Assert.Equal(RunFileState.Done, Entry(restored, held.Path).State);
    }

    [Fact]
    public void Malformed_history_is_preserved_when_recovery_cannot_record_its_start()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("input.txt", "original"), d.Path);
        string path = Journal(d);
        File.WriteAllText(path, "{");
        byte[] prior = File.ReadAllBytes(path);
        Assert.False(RunHistory.JobStarted("run", Action, Params, null, [item], outputRoute: null, path: path));
        Assert.Equal(prior, File.ReadAllBytes(path));
        Assert.Empty(Directory.GetFiles(d.Path, "runs.json.*.tmp"));
        Assert.Equal("original", File.ReadAllText(item.Path));
    }

    [Fact]
    public void Resume_stops_at_the_output_evidence_budget()
    {
        using var d = new TestDir();
        string output = d.File("shared-output.txt", "committed");
        RunOutputStamp stamp;
        using (var handle = WindowsRestoreHandle.Open(output, forRemoval: false, requireLocalContent: true))
            stamp = new(output, handle.Identity(), handle.Fingerprint());
        var fp = new InputFingerprint(4, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var paths = Enumerable.Range(0, 513).Select(i => Path.Combine(d.Path, $"input-{i}.txt")).ToArray();
        var record = new RunRecord
        {
            Files = paths.Select(path => new RunFileRecord
            {
                InputPath = path, InputSize = fp.Size, InputWriteUtc = fp.WriteUtc, State = RunFileState.Done,
                Outputs = [output], OutputStamps = [stamp],
            }).ToList(),
        };
        // One real NTFS output referenced by 513 distinct completed inputs exercises the bounded planner.
        var plan = ResumePlanner.Plan(paths, record, _ => fp);
        Assert.Equal(paths.Take(512), plan.Skipped);
        Assert.Equal([paths[512]], plan.Uncertain);
        Assert.Empty(plan.ToRun);
        // No filesystem probes are needed for a recorded list larger than the per-job cap.
        record.Files[0].Outputs = Enumerable.Repeat(output, 33).ToList();
        record.Files[0].OutputStamps = Enumerable.Repeat(stamp, 33).ToList();
        Assert.Equal([paths[0]], ResumePlanner.Plan([paths[0]], record, _ => fp).Uncertain);
    }

    [Fact]
    public async Task A_failed_job_with_a_committed_output_is_not_a_known_retry()
    {
        using var d = new TestDir();
        var settings = Make.Settings();
        settings.BackupDirectory = Path.Combine(d.Path, "backups");
        var item = Make.Item(d.File("a.txt", "hello"), d.Path);
        string id = Guid.NewGuid().ToString("N");
        var action = new DropAction
        {
            Id = "test.partial.commit", Title = "Test partial commit", Section = "Test", Accepts = _ => true,
            Run = (context, _) =>
            {
                var first = context.NewSuffixed("_first", ".txt");
                File.WriteAllText(first.TempPath, "committed");
                var second = context.NewSuffixed("_second", ".txt");
                File.WriteAllText(second.TempPath, "second");
                File.WriteAllText(second.FinalPath, "collision");
                return Task.CompletedTask;
            }
        };
        var result = await new JobRunner(1).RunAsync(action, [item], Make.NoParams,
            settings, new Tools(null), new Recorder(), default, runId: id);
        Assert.Equal(JobStatus.Failed, result.Status);
        Assert.Contains("already created", result.Message);
        Assert.Equal("committed", File.ReadAllText(Path.Combine(d.Path, "a_first.txt")));
        Assert.Equal("collision", File.ReadAllText(Path.Combine(d.Path, "a_second.txt")));
        var record = Assert.Single(RunHistory.Load(), r => r.Id == id);
        Assert.Equal(RunFileState.Uncertain, Entry(record, item.Path).State);
        Assert.Equal([item.Path], ResumePlanner.Plan([item.Path], record).Uncertain);
        Assert.Null(FailedRunRetry.Seed(record, action, settings));
        Assert.Equal("hello", File.ReadAllText(item.Path));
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
    public void Resume_runs_failed_files_but_holds_files_with_no_record()
    {
        using var d = new TestDir();
        var failed = Make.Item(d.File("a.txt", "a"), d.Path);
        var other = Make.Item(d.File("b.txt", "b"), d.Path);
        RunHistory.JobStarted("run-1", Action, Params, null, [failed], Journal(d));
        RunHistory.JobFinished("run-1", [failed], new JobResult(JobStatus.Failed, [], "no", null), Journal(d));

        var plan = ResumePlanner.Plan([failed.Path, other.Path], OnlyRun(d));
        Assert.Equal([failed.Path], plan.ToRun);
        Assert.Empty(plan.Skipped);
        Assert.Equal([other.Path], plan.Uncertain);

        // Missing or lost history cannot prove that any file is safe to repeat.
        var bare = ResumePlanner.Plan([failed.Path], null);
        Assert.Empty(bare.ToRun);
        Assert.Equal([failed.Path], bare.Uncertain);
    }

    [Fact]
    public void An_uncertain_file_that_changed_is_held_and_flagged()
    {
        using var d = new TestDir();
        var file = d.File("a.txt", "a");
        var item = Make.Item(file, d.Path);
        RunHistory.JobStarted("run-1", Action, Params, null, [item], Journal(d));

        File.WriteAllText(file, "changed while the app was closed");
        File.SetLastWriteTimeUtc(file, Entry(OnlyRun(d), file).InputWriteUtc.AddHours(2));

        // The job never finished, so a plain resume never re-runs the file,
        // changed or not. The change is still flagged, and the file waits in
        // the uncertain list for the explicit retry choice.
        var plan = ResumePlanner.Plan([file], OnlyRun(d));
        Assert.Equal([file], plan.Uncertain);
        Assert.Equal([file], plan.Changed);
        Assert.Empty(plan.ToRun);
        Assert.Empty(plan.Skipped);
    }

    /// <summary>A run whose three jobs ended three ways: one done, one failed,
    /// one started and never settled.</summary>
    static (RunRecord Record, string Done, string Failed, string Uncertain) MixedRecord(TestDir d)
    {
        var doneItem = Make.Item(d.File("done.txt", "d"), d.Path);
        var failedItem = Make.Item(d.File("failed.txt", "f"), d.Path);
        var uncertainItem = Make.Item(d.File("uncertain.txt", "u"), d.Path);
        RunHistory.JobStarted("run-1", Action, Params, null, [doneItem], Journal(d));
        RunHistory.JobFinished("run-1", [doneItem], new JobResult(JobStatus.Done, [], null, null), Journal(d));
        RunHistory.JobStarted("run-1", Action, Params, null, [failedItem], Journal(d));
        RunHistory.JobFinished("run-1", [failedItem], new JobResult(JobStatus.Failed, [], "no", null), Journal(d));
        RunHistory.JobStarted("run-1", Action, Params, null, [uncertainItem], Journal(d));
        return (OnlyRun(d), doneItem.Path, failedItem.Path, uncertainItem.Path);
    }

    [Fact]
    public void Remainder_after_a_plain_resume_holds_the_uncertain_and_untargeted_files()
    {
        using var d = new TestDir();
        var (record, done, failed, uncertain) = MixedRecord(d);
        // In the saved run but never among the resume's targets: the action
        // no longer takes it, and it stays pending all the same.
        var extra = Path.Combine(d.Path, "extra.txt");
        var pending = new[] { done, failed, uncertain, extra };

        var plan = ResumePlanner.Plan([done, failed, uncertain], record);
        var remainder = ResumePlanner.Remainder(pending, plan, plan.ToRun);

        Assert.Equal([uncertain, extra], remainder);
    }

    [Fact]
    public void Remainder_after_resume_and_retry_leaves_out_the_uncertain_files()
    {
        using var d = new TestDir();
        var (record, done, failed, uncertain) = MixedRecord(d);
        var extra = Path.Combine(d.Path, "extra.txt");
        var pending = new[] { done, failed, uncertain, extra };

        var plan = ResumePlanner.Plan([done, failed, uncertain], record);
        var chosen = plan.ToRun.Concat(plan.Uncertain).ToList();
        var remainder = ResumePlanner.Remainder(pending, plan, chosen);

        Assert.Equal([extra], remainder);
    }

    [Fact]
    public void Remainder_is_empty_when_every_file_runs_or_skips()
    {
        using var d = new TestDir();
        var (record, done, failed, _) = MixedRecord(d);
        var pending = new[] { done, failed };

        var plan = ResumePlanner.Plan(pending, record);
        var remainder = ResumePlanner.Remainder(pending, plan, plan.ToRun);

        Assert.Empty(remainder);
    }

    [Fact]
    public void KeepOnly_narrows_a_saved_run_and_removes_it_when_nothing_is_kept()
    {
        using var d = new TestDir();
        var file = Path.Combine(d.Path, "queue.json");
        var run = new PendingRun
        {
            Id = "run-1", ActionId = "file.hash",
            Paths = [@"C:\photos\a.jpg", @"C:\photos\b.jpg", @"C:\photos\c.jpg"],
        };
        Assert.True(PendingRuns.Save(run, file));

        Assert.True(PendingRuns.KeepOnly("run-1", [@"C:\photos\b.jpg"], file));
        var saved = Assert.Single(PendingRuns.Load(file));
        Assert.Equal([@"C:\photos\b.jpg"], saved.Paths);

        Assert.True(PendingRuns.KeepOnly("run-1", [], file));
        Assert.Empty(PendingRuns.Load(file));

        // A run that is not there is already in the state KeepOnly asks for.
        Assert.True(PendingRuns.KeepOnly("run-1", [@"C:\photos\b.jpg"], file));
        Assert.Empty(PendingRuns.Load(file));
    }

    [Fact]
    public void Damaged_journal_with_null_entry_is_not_treated_as_proof()
    {
        using var d = new TestDir();
        var input = d.File("a.txt", "original");
        File.WriteAllText(Journal(d), """[{"id":"run","actionId":"file.hash","files":[null]}]""");
        Assert.Empty(RunHistory.Load(Journal(d)));
        var plan = ResumePlanner.Plan([input], RunHistory.Load(Journal(d)).SingleOrDefault());
        Assert.Empty(plan.ToRun);
        Assert.Equal([input], plan.Uncertain);
    }

    [Fact]
    public void A_missing_journal_reads_as_no_history()
    {
        using var d = new TestDir();
        Assert.Empty(RunHistory.Load(Journal(d)));
    }
}
