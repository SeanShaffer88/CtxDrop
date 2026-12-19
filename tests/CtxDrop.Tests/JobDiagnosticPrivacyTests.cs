namespace CtxDrop.Tests;

public sealed class JobDiagnosticPrivacyTests
{
    const string FolderMarker = "PRIVATE-PATH-SENTINEL";
    const string Filename = "résumé.txt";
    const string EngineMarker = "PRIVATE-ENGINE-OUTPUT";

    static string Fixture(TestDir test)
    {
        string folder = Path.Combine(test.Path, FolderMarker);
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, Filename);
        File.WriteAllText(file, "synthetic fixture");
        return file;
    }

    static DropAction Action(string id, Func<JobContext, CancellationToken, Task> run) =>
        new() { Id = id, Title = "Synthetic private title", Section = Sections.File, Run = run };

    [Fact]
    public async Task Failed_job_logs_only_metadata_and_its_exact_input_still_resumes()
    {
        using var dir = new TestDir();
        Assert.True(AppPaths.Portable, "Keep the history fixture out of the installed profile.");
        string source = Fixture(dir), log = Path.Combine(dir.Path, "run.log");
        string runId = Guid.NewGuid().ToString("N");
        string? previous = Log.PathOverrideForTests.Value;
        Log.PathOverrideForTests.Value = log;
        try
        {
            var settings = Make.Settings();
            settings.BackupDirectory = Path.Combine(dir.Path, "backups");
            var action = Action("chain.sensitive-label", (_, _) =>
                throw new ToolException($"{EngineMarker} {source}\r\nfake next line"));
            var result = await new JobRunner(1).RunAsync(action, [Make.Item(source, dir.Path)], Make.NoParams,
                settings, new(null), new Recorder(), CancellationToken.None, runId: runId);
            Assert.Equal(JobStatus.Failed, result.Status);
            Assert.Equal("action_failed", result.Failure?.Code);
            string line = Assert.Single(File.ReadAllLines(log));
            Assert.Contains("job_failure action=chain phase=execute code=action_failed exception=ToolException", line);
            foreach (string forbidden in new[] { FolderMarker, Filename, EngineMarker, "sensitive-label", "fake next line", action.Title })
                Assert.DoesNotContain(forbidden, line);

            var record = RunHistory.Load().Single(r => r.Id == runId);
            var input = Assert.Single(record.Files);
            Assert.Equal(source, input.InputPath);
            Assert.Equal(RunFileState.Failed, input.State);
            Assert.Equal(source, Assert.Single(ResumePlanner.Plan([source], record).ToRun));
            Assert.Equal("synthetic fixture", File.ReadAllText(source));
        }
        finally { Log.PathOverrideForTests.Value = previous; }
    }

    [Fact]
    public async Task Rejection_keeps_quarantine_and_rotates_legacy_log_without_copying_its_content()
    {
        using var dir = new TestDir();
        Assert.True(AppPaths.Portable);
        string source = Fixture(dir), log = Path.Combine(dir.Path, "run.log");
        const string legacy = "LEGACY-PRIVATE-RECORD";
        File.WriteAllText(log, legacy + new string('x', 1_000_001));
        string? previous = Log.PathOverrideForTests.Value;
        Log.PathOverrideForTests.Value = log;
        try
        {
            var settings = Make.Settings();
            settings.BackupDirectory = Path.Combine(dir.Path, "PRIVATE-QUARANTINE");
            var action = Action("test.badpdf", (context, _) =>
            {
                var target = context.NewOutput(".pdf", "_made");
                File.WriteAllText(target.TempPath, "not a PDF");
                return Task.CompletedTask;
            });
            var result = await new JobRunner(1).RunAsync(action, [Make.Item(source, dir.Path)], Make.NoParams,
                settings, new(null), new Recorder(), CancellationToken.None);
            Assert.Equal(JobStatus.Failed, result.Status);
            Assert.Empty(result.Outputs);
            string line = Assert.Single(File.ReadAllLines(log));
            Assert.Contains("job_failure action=test.badpdf phase=verify code=output_rejected", line);
            foreach (string forbidden in new[] { FolderMarker, Filename, "PRIVATE-QUARANTINE", legacy })
                Assert.DoesNotContain(forbidden, line);
            Assert.StartsWith(legacy, File.ReadAllText(log + ".old"));
            var batch = Assert.Single(BackupStore.List(settings));
            Assert.NotEmpty(Directory.GetFiles(Path.Combine(batch.Dir, "quarantine")));
            Assert.Equal("synthetic fixture", File.ReadAllText(source));
        }
        finally { Log.PathOverrideForTests.Value = previous; }
    }
}
