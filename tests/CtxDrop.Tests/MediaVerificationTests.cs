namespace CtxDrop.Tests;

public sealed class MediaVerificationTests
{
    static string Fixture => Path.Combine(AppContext.BaseDirectory, "DeadlineFixture", "CtxDrop.ProcessDeadlineFixture.exe");

    [Theory]
    [InlineData("valid", null)]
    [InlineData("no-stream", "no stream found")]
    [InlineData("header-limit", "output limit")]
    [InlineData("decode-limit", "output limit")]
    [InlineData("decode-fail", "decoder stopped early")]
    public async Task Configured_media_verifier_requires_completed_checks(string mode, string? expected)
    {
        using var dir = new TestDir();
        Assert.True(File.Exists(Fixture));
        var path = dir.File(mode + "-clip.mp4", [1, 2, 3]);
        var target = new OutputTarget { FinalPath = path, TempPath = path };
        string? problem = await OutputVerifier.VerifyAsync(target, new Tools(Fixture), default);
        if (expected is null) Assert.Null(problem);
        else Assert.Contains(expected, problem);
    }

    [Fact]
    public async Task Metadata_probes_preserve_size_duration_and_refuse_excess_output()
    {
        using var dir = new TestDir();
        string normal = dir.File("valid-clip.mp4", [1, 2, 3]);
        Assert.Equal((160, 96), await Ffmpeg.ProbeSizeAsync(Fixture, normal, default));
        Assert.Equal(2d, await Ffmpeg.ProbeDurationAsync(Fixture, normal, default));
        string excessive = dir.File("header-limit-clip.mp4", [1, 2, 3]);
        await Assert.ThrowsAsync<ToolException>(() => Ffmpeg.ProbeSizeAsync(Fixture, excessive, default));
        await Assert.ThrowsAsync<ToolException>(() => Ffmpeg.ProbeDurationAsync(Fixture, excessive, default));
    }

    [Fact]
    public async Task Audiobook_output_also_requires_a_completed_media_check()
    {
        using var dir = new TestDir();
        var path = dir.File("decode-limit-book.m4b", [1, 2, 3]);
        var target = new OutputTarget { FinalPath = path, TempPath = path };
        Assert.Contains("output limit", await OutputVerifier.VerifyAsync(target, new Tools(Fixture), default));
    }

    [Fact]
    public async Task Failed_decode_does_not_publish_a_job_output()
    {
        using var dir = new TestDir();
        var settings = Make.Settings();
        settings.BackupDirectory = Path.Combine(dir.Path, "backups");
        string source = dir.File("decode-limit-source.txt", "Keep the original.");
        var action = new DropAction
        {
            Id = "test.media.verify", Title = "Test media check", Section = "Test",
            Accepts = _ => true,
            Run = (context, ct) =>
            {
                var target = context.NewSuffixed("_converted", ".mp4");
                return File.WriteAllBytesAsync(target.TempPath, [1, 2, 3], ct);
            }
        };
        var result = await new JobRunner(1).RunAsync(action, [Make.Item(source, dir.Path)], Make.NoParams,
            settings, new Tools(Fixture), new Recorder(), default);
        Assert.Equal(JobStatus.Failed, result.Status);
        Assert.Empty(result.Outputs);
        Assert.Contains("output limit", result.Message);
        Assert.Equal("Keep the original.", File.ReadAllText(source));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.mp4"));
    }
}
