using CtxDrop.Core;

namespace CtxDrop.Tests;

/// <summary>
/// The audio.split plans (the mp3splt idea): silencedetect line parsing, the
/// silence cut plan (midpoints, the 30-second floor for a part), the length
/// plan, and the argument shapes. FFmpeg is not in CI, so the run itself is
/// proven at the plan level — the same level the video join and the
/// every-frame mode are proven at.
/// </summary>
public class AudioSplitTests
{
    static DropAction A(string id) => ActionRegistry.Create(Make.Settings()).Single(a => a.Id == id);

    static readonly string[] DetectLines =
    [
        "Input #0, mp3, from 'talk.mp3':",
        "  Duration: 00:05:00.00, start: 0.025056, bitrate: 128 kb/s",
        "[silencedetect @ 0x7f8a1c00] silence_start: 100",
        "[silencedetect @ 0x7f8a1c00] silence_end: 110 | silence_duration: 10",
        "size=N/A time=00:03:20.00 bitrate=N/A speed= 400x",
        "[silencedetect @ 0x7f8a1c00] silence_start: 200.5",
        "[silencedetect @ 0x7f8a1c00] silence_end: 210.5 | silence_duration: 10",
    ];

    [Fact]
    public void Parse_reads_start_end_pairs()
    {
        var spans = AudioSplit.ParseSilences(DetectLines);

        Assert.Equal(2, spans.Count);
        Assert.Equal(100.0, spans[0].Start);
        Assert.Equal(110.0, spans[0].End);
        Assert.Equal(200.5, spans[1].Start);
        Assert.Equal(210.5, spans[1].End);
    }

    [Fact]
    public void Parse_opens_at_zero_when_the_first_line_is_an_end()
    {
        var spans = AudioSplit.ParseSilences(
            ["[silencedetect @ 0x1] silence_end: 12 | silence_duration: 12"]);

        var span = Assert.Single(spans);
        Assert.Equal(0.0, span.Start);
        Assert.Equal(12.0, span.End);
    }

    [Fact]
    public void Parse_leaves_a_trailing_start_open_ended()
    {
        var spans = AudioSplit.ParseSilences(
        [
            "[silencedetect @ 0x1] silence_start: 40",
            "[silencedetect @ 0x1] silence_end: 50 | silence_duration: 10",
            "[silencedetect @ 0x1] silence_start: 290",
        ]);

        Assert.Equal(2, spans.Count);
        Assert.Equal(290.0, spans[1].Start);
        Assert.Null(spans[1].End);
    }

    [Fact]
    public void Parse_ignores_lines_without_a_stamp()
    {
        var spans = AudioSplit.ParseSilences(
        [
            "Duration: 00:05:00.00, start: 0.000000, bitrate: 96 kb/s",
            "silence is golden",
            "[silencedetect @ 0x1] silence_start: soon",
            "",
        ]);

        Assert.Empty(spans);
    }

    [Fact]
    public void Silence_plan_cuts_at_silence_midpoints()
    {
        var spans = AudioSplit.SilencePlan(300, [new SilenceSpan(100, 110), new SilenceSpan(200, 210)]);

        Assert.Equal([(0.0, 105.0), (105.0, 100.0), (205.0, 95.0)], spans);
    }

    [Fact]
    public void Silence_plan_passes_over_a_cut_that_would_make_a_short_first_part()
    {
        var spans = AudioSplit.SilencePlan(300, [new SilenceSpan(10, 20)]);

        Assert.Equal([(0.0, 300.0)], spans);
    }

    [Fact]
    public void Silence_plan_passes_over_a_cut_that_would_make_a_short_last_part()
    {
        var spans = AudioSplit.SilencePlan(300, [new SilenceSpan(280, 290)]);

        Assert.Equal([(0.0, 300.0)], spans);
    }

    [Fact]
    public void Silence_plan_passes_over_a_cut_too_close_to_the_last_one()
    {
        var spans = AudioSplit.SilencePlan(400,
            [new SilenceSpan(100, 110), new SilenceSpan(120, 130), new SilenceSpan(300, 310)]);

        Assert.Equal([(0.0, 105.0), (105.0, 200.0), (305.0, 95.0)], spans);
    }

    [Fact]
    public void Silence_plan_with_no_silence_is_one_part()
    {
        Assert.Equal([(0.0, 300.0)], AudioSplit.SilencePlan(300, []));
    }

    [Fact]
    public void Silence_plan_closes_an_open_ended_silence_at_the_file_end()
    {
        var spans = AudioSplit.SilencePlan(300, [new SilenceSpan(190, null)]);

        Assert.Equal([(0.0, 245.0), (245.0, 55.0)], spans);
    }

    [Fact]
    public void Length_plan_covers_the_file_in_order()
    {
        Assert.Equal([(0.0, 600.0), (600.0, 600.0), (1200.0, 300.0)], AudioSplit.LengthPlan(1500, 600));
        Assert.Equal([(0.0, 600.0), (600.0, 600.0)], AudioSplit.LengthPlan(1200, 600));
    }

    [Fact]
    public void Length_plan_for_a_short_file_is_one_part()
    {
        Assert.Equal([(0.0, 300.0)], AudioSplit.LengthPlan(300, 600));
    }

    [Fact]
    public void Slice_copy_args_seek_take_the_span_and_copy_the_stream()
    {
        var args = FfArgs.AudioSliceCopy("in.mp3", "01.mp3", 60, 120);

        var ss = args.IndexOf("-ss");
        Assert.True(ss >= 0);
        Assert.Equal("60", args[ss + 1]);
        var t = args.IndexOf("-t");
        Assert.True(t >= 0);
        Assert.Equal("120", args[t + 1]);
        var map = args.IndexOf("-map");
        Assert.Equal("0:a:0", args[map + 1]);
        var codec = args.IndexOf("-c:a");
        Assert.Equal("copy", args[codec + 1]);
        Assert.Equal("01.mp3", args[^1]);
        Assert.DoesNotContain("libmp3lame", args);
    }

    [Fact]
    public void Silence_detect_args_set_the_threshold_and_write_to_null()
    {
        var args = FfArgs.SilenceDetect("in.mp3", -50);

        Assert.Contains("silencedetect=noise=-50dB:d=1", args);
        var f = args.IndexOf("-f");
        Assert.Equal("null", args[f + 1]);
        Assert.Equal("-", args[^1]);
    }

    [Fact]
    public void House_formats_stream_copy_and_the_rest_re_encode()
    {
        Assert.True(AudioSplit.StreamCopies(".mp3"));
        Assert.True(AudioSplit.StreamCopies(".ogg"));
        Assert.True(AudioSplit.StreamCopies(".FLAC"));
        Assert.True(AudioSplit.StreamCopies(".m4a"));
        Assert.True(AudioSplit.StreamCopies(".m4b"));
        Assert.False(AudioSplit.StreamCopies(".wav"));
        Assert.False(AudioSplit.StreamCopies(".opus"));
    }

    [Fact]
    public void Split_action_carries_its_params_with_sane_defaults()
    {
        var a = A("audio.split");
        Assert.Equal(Sections.Audio, a.Section);

        var mode = Assert.Single(a.Params, p => p.Key == "splitmode");
        Assert.Equal(ParamKind.Choice, mode.Kind);
        Assert.Equal("length", mode.Default);
        Assert.Equal(["length", "silence"], mode.Choices!);

        var minutes = Assert.Single(a.Params, p => p.Key == "splitminutes");
        Assert.Equal(ParamKind.Number, minutes.Kind);
        Assert.Equal("10", minutes.Default);
        Assert.Equal(1.0, minutes.Min);
        Assert.Equal(240.0, minutes.Max);

        var db = Assert.Single(a.Params, p => p.Key == "splitdb");
        Assert.Equal(ParamKind.Number, db.Kind);
        Assert.Equal("-50", db.Default);
        Assert.Equal(-80.0, db.Min);
        Assert.Equal(-20.0, db.Max);
    }
}
