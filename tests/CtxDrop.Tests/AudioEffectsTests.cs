using CtxDrop.Core;

namespace CtxDrop.Tests;

/// <summary>
/// The audio effect actions (fade, remove silence, reduce noise): the pure fade
/// plan, the probe duration parse, and the FFmpeg argument shapes. FFmpeg is not
/// in CI, so the runs are proven at the plan level — the same level the video
/// join and the frame modes are proven at.
/// </summary>
public class AudioEffectsTests
{
    static DropAction A(string id) => ActionRegistry.Create(Make.Settings()).Single(a => a.Id == id);

    static string FilterOf(List<string> args) => args[args.IndexOf("-af") + 1];

    // ── The fade plan ────────────────────────────────────────────────────────

    [Fact]
    public void Fade_plan_places_the_out_fade_to_end_at_the_clip_end()
    {
        var span = FadePlan.Plan(duration: 10, fadeIn: 2, fadeOut: 3);

        Assert.NotNull(span);
        Assert.Equal(2, span.In);
        Assert.Equal(3, span.Out);
        Assert.Equal(7, span.OutStart);
    }

    [Fact]
    public void Fade_plan_clamps_a_fade_longer_than_the_clip()
    {
        var span = FadePlan.Plan(duration: 2, fadeIn: 5, fadeOut: 0);

        Assert.NotNull(span);
        Assert.Equal(2, span.In);
        Assert.Equal(0, span.Out);
    }

    [Fact]
    public void Fade_plan_gives_the_overlap_to_the_in_fade()
    {
        var span = FadePlan.Plan(duration: 4, fadeIn: 3, fadeOut: 3);

        Assert.NotNull(span);
        Assert.Equal(3, span.In);
        Assert.Equal(1, span.Out);
        Assert.Equal(3, span.OutStart);
    }

    [Fact]
    public void Fade_plan_is_empty_with_no_fades_or_no_length()
    {
        Assert.Null(FadePlan.Plan(duration: 10, fadeIn: 0, fadeOut: 0));
        Assert.Null(FadePlan.Plan(duration: 0, fadeIn: 2, fadeOut: 2));
    }

    // ── Argument shapes ──────────────────────────────────────────────────────

    [Fact]
    public void Fade_args_carry_both_fades_and_keep_the_tags()
    {
        var args = FfArgs.Fade("in.mp3", "out.mp3", FadePlan.Plan(10, 2, 3)!);

        Assert.Equal("afade=t=in:st=0:d=2,afade=t=out:st=7:d=3", FilterOf(args));
        Assert.Contains("-map_metadata", args);
        Assert.Equal("out.mp3", args[^1]);
    }

    [Fact]
    public void Fade_args_omit_a_zero_fade()
    {
        var args = FfArgs.Fade("in.wav", "out.wav", FadePlan.Plan(10, 0, 4)!);

        Assert.Equal("afade=t=out:st=6:d=4", FilterOf(args));
    }

    [Fact]
    public void Silence_args_trim_both_ends_by_reversing()
    {
        var args = FfArgs.RemoveSilence("in.mp3", "out.mp3", all: false, thresholdDb: -45);

        Assert.Equal(
            "silenceremove=start_periods=1:start_threshold=-45dB,areverse," +
            "silenceremove=start_periods=1:start_threshold=-45dB,areverse",
            FilterOf(args));
    }

    [Fact]
    public void Silence_args_remove_throughout_in_the_all_mode()
    {
        var args = FfArgs.RemoveSilence("in.flac", "out.flac", all: true, thresholdDb: -50);

        var filter = FilterOf(args);
        Assert.Contains("stop_periods=-1", filter);
        Assert.Contains("stop_threshold=-50dB", filter);
        Assert.DoesNotContain("areverse", filter);
    }

    [Fact]
    public void Denoise_args_set_the_strength()
    {
        var args = FfArgs.Denoise("in.wav", "out.wav", 20);

        Assert.Equal("afftdn=nr=20", FilterOf(args));
        Assert.Equal("out.wav", args[^1]);
    }

    // ── The duration probe parse ─────────────────────────────────────────────

    [Fact]
    public void Probe_reads_the_format_duration()
    {
        Assert.Equal(12.5, AudioProbe.ParseDuration("""{"format":{"duration":"12.5"}}"""));
    }

    [Fact]
    public void Probe_reads_no_duration_from_bad_text()
    {
        Assert.Equal(0, AudioProbe.ParseDuration("not json"));
        Assert.Equal(0, AudioProbe.ParseDuration("""{"streams":[]}"""));
        Assert.Equal(0, AudioProbe.ParseDuration("""{"format":{"duration":"N/A"}}"""));
    }

    // ── The registry surface ─────────────────────────────────────────────────

    [Fact]
    public void Fade_action_carries_its_params_with_sane_defaults()
    {
        var a = A("audio.fade");

        var fadeIn = Assert.Single(a.Params, p => p.Key == "fadein");
        Assert.Equal(ParamKind.Number, fadeIn.Kind);
        Assert.Equal("2", fadeIn.Default);

        var fadeOut = Assert.Single(a.Params, p => p.Key == "fadeout");
        Assert.Equal(ParamKind.Number, fadeOut.Kind);
        Assert.Equal("2", fadeOut.Default);
    }

    [Fact]
    public void Silence_action_carries_its_params_with_sane_defaults()
    {
        var a = A("audio.silence");

        var mode = Assert.Single(a.Params, p => p.Key == "silencemode");
        Assert.Equal(ParamKind.Choice, mode.Kind);
        Assert.Equal("ends", mode.Default);
        Assert.Equal(["ends", "all"], mode.Choices!);

        var threshold = Assert.Single(a.Params, p => p.Key == "threshold");
        Assert.Equal(ParamKind.Number, threshold.Kind);
        Assert.Equal("-50", threshold.Default);
    }

    [Fact]
    public void Denoise_action_carries_its_param_with_a_sane_default()
    {
        var a = A("audio.denoise");

        var strength = Assert.Single(a.Params, p => p.Key == "strength");
        Assert.Equal(ParamKind.Number, strength.Kind);
        Assert.Equal("12", strength.Default);
        Assert.NotNull(strength.Hint);
    }
}
