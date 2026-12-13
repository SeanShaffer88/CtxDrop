using CtxDrop.Core;

namespace CtxDrop.Tests;

/// <summary>
/// Shrink a video to a set size: the pure bitrate plan and the two-pass encode
/// arguments. FFmpeg is not in CI, so the run itself is proven at the plan level —
/// the same level the video join is proven at.
/// </summary>
public class VideoFitTests
{
    const long Mb = 1024L * 1024;

    // ── The pure plan ───────────────────────────────────────────────────────

    [Fact]
    public void Plan_fits_a_minute_clip_with_sound_under_25_MB()
    {
        var plan = VideoFit.Plan(60, hasAudio: true, 25 * Mb);

        Assert.NotNull(plan);
        Assert.Equal(VideoFit.AudioBitrate, plan.AudioBitrate);
        Assert.Equal(128_000, plan.AudioBitrate);
        // 25 MB × 8 × 0.97, less the 1% container share, less 128 kbps of sound
        // for 60 s, leaves ≈ 3,228 kbps for the picture.
        Assert.InRange(plan.VideoBitrate, 3_228_000, 3_229_000);
        Assert.Equal(25 * Mb, plan.LimitBytes);
    }

    [Fact]
    public void Plan_gives_a_silent_clip_the_whole_budget()
    {
        var withSound = VideoFit.Plan(60, hasAudio: true, 25 * Mb)!;
        var silent = VideoFit.Plan(60, hasAudio: false, 25 * Mb)!;

        Assert.Equal(0, silent.AudioBitrate);
        Assert.InRange(silent.VideoBitrate, 3_356_000, 3_357_000);
        // The only difference is the sound track's 128 kbps, now spent on picture.
        Assert.InRange(silent.VideoBitrate - withSound.VideoBitrate, 127_998, 128_002);
    }

    [Fact]
    public void Plan_never_budgets_past_the_limit()
    {
        foreach (var (seconds, audio, limit) in new[] { (60.0, true, 25 * Mb), (600.0, false, 100 * Mb), (5.0, true, 2 * Mb) })
        {
            var plan = VideoFit.Plan(seconds, audio, limit)!;
            var spent = (plan.VideoBitrate + plan.AudioBitrate) * seconds;
            Assert.True(spent <= limit * 8.0, $"the plan spends {spent} bits against a {limit * 8} bit limit");
        }
    }

    [Fact]
    public void Plan_skips_when_even_the_floor_rate_is_over_the_limit()
    {
        // An hour of video in 1 MB leaves ~2 kbps for the picture — under the floor.
        Assert.Null(VideoFit.Plan(3600, hasAudio: true, 1 * Mb));
        Assert.Null(VideoFit.Plan(3600, hasAudio: false, 1 * Mb));
        // A clip at exactly the floor still plans; one just under it does not.
        Assert.NotNull(VideoFit.Plan(60, hasAudio: false, 1 * Mb));
        Assert.Null(VideoFit.Plan(600, hasAudio: false, 1 * Mb));
    }

    [Fact]
    public void Plan_refuses_what_it_cannot_measure()
    {
        Assert.Null(VideoFit.Plan(0, hasAudio: true, 25 * Mb));
        Assert.Null(VideoFit.Plan(-3, hasAudio: false, 25 * Mb));
        Assert.Null(VideoFit.Plan(60, hasAudio: true, 0));
    }

    // ── The two-pass arguments ──────────────────────────────────────────────

    [Fact]
    public void Pass_1_gathers_statistics_at_the_planned_rate()
    {
        var args = FfArgs.FitPass1("in.mkv", "dir/pass", 3_228_491);

        Assert.Equal("3228k", args[args.IndexOf("-b:v") + 1]);
        Assert.Equal("1", args[args.IndexOf("-pass") + 1]);
        Assert.Equal("dir/pass", args[args.IndexOf("-passlogfile") + 1]);
        Assert.Contains("-an", args);
        Assert.DoesNotContain("0:a?", args); // the sound is not encoded in pass 1
        Assert.Equal("null", args[args.IndexOf("-f") + 1]);
        Assert.Equal("NUL", args[^1]);
        Assert.DoesNotContain("-crf", args); // a set size means a set bitrate, not a quality
    }

    [Fact]
    public void Pass_2_writes_the_mp4_with_the_planned_sound_rate()
    {
        var args = FfArgs.FitPass2("in.mkv", "out.mp4", "dir/pass", 3_228_491, 128_000);

        Assert.Equal("3228k", args[args.IndexOf("-b:v") + 1]);
        Assert.Equal("2", args[args.IndexOf("-pass") + 1]);
        Assert.Equal("dir/pass", args[args.IndexOf("-passlogfile") + 1]);
        Assert.Equal("aac", args[args.IndexOf("-c:a") + 1]);
        Assert.Equal("128k", args[args.IndexOf("-b:a") + 1]);
        Assert.Contains("0:a?", args);
        Assert.Equal("+faststart", args[args.IndexOf("-movflags") + 1]);
        Assert.Equal("out.mp4", args[^1]);
    }

    [Fact]
    public void Pass_2_keeps_a_silent_clip_silent()
    {
        var args = FfArgs.FitPass2("quiet.mkv", "out.mp4", "dir/pass", 3_356_491, 0);

        Assert.Contains("-an", args);
        Assert.DoesNotContain("-b:a", args);
        Assert.DoesNotContain("-c:a", args);
        Assert.Equal("out.mp4", args[^1]);
    }

    // ── The action surface ──────────────────────────────────────────────────

    [Fact]
    public void Fit_is_a_video_action_with_a_sane_size_param()
    {
        var a = ActionRegistry.Create(Make.Settings()).Single(x => x.Id == "video.fit");

        Assert.Equal(Sections.Video, a.Section);
        Assert.Equal("Writes an MP4 copy under the size limit", a.Detail);
        var maxmb = Assert.Single(a.Params, p => p.Key == "maxmb");
        Assert.Equal(ParamKind.Number, maxmb.Kind);
        Assert.Equal("25", maxmb.Default);
        Assert.Equal("Max size (MiB)", maxmb.Label);
        Assert.Contains("28.61 MiB", maxmb.Hint);
        Assert.Equal(1, maxmb.Min);
        Assert.Equal(10240, maxmb.Max);
        Assert.NotNull(maxmb.Hint);
    }
}
