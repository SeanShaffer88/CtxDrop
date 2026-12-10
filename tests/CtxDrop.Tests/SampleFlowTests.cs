namespace CtxDrop.Tests;

/// <summary>
/// The sample step: resize, shrink to a set size, trim, and the GIF makers can
/// run one file first in the picker and show the result — a picture, a GIF in
/// motion, or a playing video — before the rest follow. The offer decision,
/// the preview-kind decision and the facts line are Core; the menu wiring is
/// pinned by a source contract, the same way the other menu features are pinned.
/// </summary>
public class SampleFlowTests
{
    static string SourceDir
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CtxDrop.slnx"))) dir = dir.Parent;
            return Path.Combine(dir!.FullName, "src", "CtxDrop");
        }
    }

    static DropAction Act(string id, bool sample = false) => new()
    {
        Id = id, Title = id, Section = Sections.File,
        Run = (c, ct) => Task.CompletedTask, SampleCapable = sample,
    };

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(9, true)]
    public void The_offer_needs_a_capable_action_and_a_rest(int targets, bool offered) =>
        Assert.Equal(offered, SampleFlow.ShouldOffer(Act("image.resize", sample: true), targets));

    [Fact]
    public void The_offer_never_fires_for_other_actions()
    {
        Assert.False(SampleFlow.ShouldOffer(Act("image.png"), 5));
        Assert.False(SampleFlow.ShouldOffer(Act("video.scale"), 2));
        Assert.False(SampleFlow.ShouldOffer(Act("file.rename"), 3));
    }

    [Fact]
    public void Exactly_the_six_actions_carry_the_flag()
    {
        var flagged = ActionRegistry.Create(new Settings())
            .Where(a => a.SampleCapable).Select(a => a.Id).OrderBy(id => id).ToList();
        Assert.Equal(
            ["image.fit", "image.resize", "video.gif", "video.gif.custom", "video.gif.small", "video.trim"],
            flagged);
    }

    [Theory]
    [InlineData(FileKind.Image, "photo_small.jpg", SampleFlow.Kind.Picture)]
    [InlineData(FileKind.Image, "photo.webp", SampleFlow.Kind.Picture)]
    [InlineData(FileKind.Image, "anim_small.gif", SampleFlow.Kind.Gif)]
    [InlineData(FileKind.Video, "clip.gif", SampleFlow.Kind.Gif)]
    [InlineData(FileKind.Video, "clip.GIF", SampleFlow.Kind.Gif)]
    [InlineData(FileKind.Video, "clip_trim.mp4", SampleFlow.Kind.Video)]
    [InlineData(FileKind.Video, "clip_trim.mkv", SampleFlow.Kind.Video)]
    public void The_output_decides_how_the_sample_shows(FileKind input, string output, SampleFlow.Kind kind) =>
        Assert.Equal(kind, SampleFlow.KindFor(input, output));

    [Fact]
    public void Image_facts_name_both_files_and_both_sizes()
    {
        var line = SampleFlow.ImageFacts("photo.jpg", "photo_small.jpg",
            (4000, 3000), 4_194_304, (1000, 750), 204_800);
        Assert.Equal("photo.jpg → photo_small.jpg · 4000×3000 · 4 MB → 1000×750 · 200 KB", line);
    }

    [Fact]
    public void Image_facts_leave_out_dims_the_probe_could_not_read()
    {
        var line = SampleFlow.ImageFacts("a.png", "b.png", null, 1024, null, 512);
        Assert.Equal("a.png → b.png · 1 KB → 512 B", line);
    }

    [Fact]
    public void Video_facts_show_duration_resolution_and_size()
    {
        var line = SampleFlow.VideoFacts("clip.mp4", "clip_trim.mp4",
            95, (1920, 1080), 10_485_760, 30, (1920, 1080), 3_145_728);
        Assert.Equal("clip.mp4 → clip_trim.mp4 · 1:35 · 1920×1080 · 10 MB → 0:30 · 1920×1080 · 3 MB", line);
    }

    [Fact]
    public void Video_facts_leave_out_facts_the_probe_could_not_give()
    {
        var line = SampleFlow.VideoFacts("clip.mp4", "clip_trim.mp4",
            null, null, 2048, 12, null, 1024);
        Assert.Equal("clip.mp4 → clip_trim.mp4 · 2 KB → 0:12 · 1 KB", line);
    }

    [Fact]
    public void Durations_read_as_clock_time()
    {
        Assert.Equal("0:05", SampleFlow.Duration(5));
        Assert.Equal("1:35", SampleFlow.Duration(95));
        Assert.Equal("59:59", SampleFlow.Duration(3599));
        Assert.Equal("1:01:01", SampleFlow.Duration(3661));
    }

    [Fact]
    public void The_menu_wires_the_sample_step()
    {
        var menu = File.ReadAllText(Path.Combine(SourceDir, "UI", "MenuForm.cs"));
        // The offer is asked after the params dialog, before the plain run.
        Assert.Contains("SampleFlow.ShouldOffer", menu);
        // The sample is a phase of the menu, with its two buttons and the
        // stopped line for the done notice.
        Assert.Contains("Phase.Sample", menu);
        Assert.Contains("sample.runRest", menu);
        Assert.Contains("sample.stop", menu);
        Assert.Contains("sample.stopped", menu);
        // The picture comes from the same GDI loader the handlers use.
        Assert.Contains("ImageOps.LoadGdi", menu);
        // A GIF result loads with its frames intact, so it shows in motion.
        Assert.Contains("ImageOps.LoadAnimated", menu);
        // A video result plays in the panel; the bar carries Play/Pause and Open.
        Assert.Contains("SamplePlayer", menu);
        Assert.Contains("sample.play", menu);
        Assert.Contains("sample.pause", menu);
        Assert.Contains("sample.open", menu);
        // Playback rides on the platform MCI, not on a package.
        var native = File.ReadAllText(Path.Combine(SourceDir, "Platform", "Native.cs"));
        Assert.Contains("winmm.dll", native);
    }
}
