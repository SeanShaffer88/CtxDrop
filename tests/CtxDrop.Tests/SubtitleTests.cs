namespace CtxDrop.Tests;

/// <summary>
/// Subtitle support: the pure SRT/WebVTT timing shift (clamp at zero, drop cues that
/// end at or before zero, renumber), the FFmpeg argument shapes for convert, extract
/// and embed, the ffprobe subtitle-stream parse and extract plan, and the registry
/// surface. FFmpeg and ffprobe are not in CI, so runs are proven at the plan level —
/// the same level the video join and every-frame mode are proven at.
/// </summary>
public class SubtitleTests
{
    static DropAction A(string id) => ActionRegistry.Create(Make.Settings()).Single(a => a.Id == id);

    // ── Shift math ───────────────────────────────────────────────────────────

    [Fact]
    public void Shift_srt_moves_every_cue_later()
    {
        var srt = "1\n00:00:01,000 --> 00:00:02,500\nHello\n\n2\n00:00:03,000 --> 00:00:04,000\nWorld\n";
        var r = Subtitles.ShiftSrt(srt, 1.5);

        Assert.Equal(2, r.Kept);
        Assert.Equal(0, r.Dropped);
        Assert.Equal(
            "1\n00:00:02,500 --> 00:00:04,000\nHello\n\n2\n00:00:04,500 --> 00:00:05,500\nWorld\n\n",
            r.Text);
    }

    [Fact]
    public void Shift_srt_negative_clamps_the_start_and_drops_early_cues()
    {
        var srt = "1\n00:00:00,500 --> 00:00:01,000\nEarly\n\n2\n00:00:01,500 --> 00:00:03,000\nLate\n";
        var r = Subtitles.ShiftSrt(srt, -2);

        Assert.Equal(1, r.Kept);
        Assert.Equal(1, r.Dropped);
        // The surviving cue is renumbered to 1 and its start clamps to zero.
        Assert.Equal("1\n00:00:00,000 --> 00:00:01,000\nLate\n\n", r.Text);
    }

    [Fact]
    public void Shift_srt_drops_a_cue_that_ends_exactly_at_zero()
    {
        var srt = "1\n00:00:00,500 --> 00:00:02,000\nGone\n\n2\n00:00:05,000 --> 00:00:06,000\nKept\n";
        var r = Subtitles.ShiftSrt(srt, -2);

        Assert.Equal(1, r.Kept);
        Assert.Equal(1, r.Dropped);
        Assert.Contains("Kept", r.Text);
        Assert.DoesNotContain("Gone", r.Text);
    }

    [Fact]
    public void Shift_vtt_keeps_the_header_identifiers_and_cue_settings()
    {
        var vtt = "WEBVTT\n\nintro\n00:00:01.000 --> 00:00:02.000 align:start\nHello\n";
        var r = Subtitles.ShiftVtt(vtt, 1);

        Assert.Equal(1, r.Kept);
        Assert.Equal(
            "WEBVTT\n\nintro\n00:00:02.000 --> 00:00:03.000 align:start\nHello\n\n",
            r.Text);
    }

    [Fact]
    public void Shift_vtt_drops_early_cues_and_keeps_later_ones()
    {
        var vtt = "WEBVTT\n\n00:00:00.200 --> 00:00:00.800\nEarly\n\n00:00:02.000 --> 00:00:03.000\nLate\n";
        var r = Subtitles.ShiftVtt(vtt, -1);

        Assert.Equal(1, r.Kept);
        Assert.Equal(1, r.Dropped);
        Assert.Equal("WEBVTT\n\n00:00:01.000 --> 00:00:02.000\nLate\n\n", r.Text);
    }

    // ── Argument shapes ──────────────────────────────────────────────────────

    [Fact]
    public void Convert_args_map_the_file_and_let_the_extension_pick_the_encoder()
    {
        var args = FfArgs.SubConvert("in.srt", "out.ass");

        Assert.Equal(["-i", "in.srt", "-map", "0", "out.ass"], args);
    }

    [Fact]
    public void Extract_args_map_each_subtitle_stream_to_its_own_file()
    {
        var args = FfArgs.ExtractSubs("in.mkv", [(0, "movie.eng.srt"), (2, "movie.fre.ass")]);

        Assert.Equal(
            ["-i", "in.mkv", "-map", "0:s:0", "movie.eng.srt", "-map", "0:s:2", "movie.fre.ass"],
            args);
    }

    [Fact]
    public void Embed_args_copy_picture_and_sound_and_make_the_subtitle_mov_text()
    {
        var args = FfArgs.EmbedSubs("in.mkv", "subs.srt", "out.mp4");

        Assert.Equal(
            ["-i", "in.mkv", "-i", "subs.srt", "-map", "0", "-map", "1",
             "-c:v", "copy", "-c:a", "copy", "-c:s", "mov_text", "out.mp4"],
            args);
    }

    // ── Probe parse and extract plan ─────────────────────────────────────────

    const string ProbeJson = """
        {"streams":[
          {"codec_type":"video","codec_name":"h264"},
          {"codec_type":"audio","codec_name":"aac"},
          {"codec_type":"subtitle","codec_name":"subrip","tags":{"language":"eng"}},
          {"codec_type":"subtitle","codec_name":"dvd_subtitle"}
        ]}
        """;

    [Fact]
    public void Probe_parse_reads_subtitle_streams_in_subtitle_order()
    {
        var streams = SubtitleProbe.ParseStreams(ProbeJson, "movie.mkv");

        Assert.Equal(2, streams.Count);
        Assert.Equal(new SubStream(0, "subrip", "eng"), streams[0]);
        Assert.Equal(new SubStream(1, "dvd_subtitle", null), streams[1]);
    }

    [Fact]
    public void Probe_parse_refuses_bad_json()
    {
        Assert.Throws<ToolException>(() => SubtitleProbe.ParseStreams("not json", "movie.mkv"));
    }

    [Fact]
    public void Plan_names_files_by_language_and_reports_bitmap_codecs()
    {
        var streams = new List<SubStream>
        {
            new(0, "subrip", "eng"),
            new(1, "subrip", "eng"),
            new(2, "webvtt", null),
            new(3, "hdmv_pgs_subtitle", "eng"),
        };

        var (files, skipped) = SubtitleProbe.Plan(streams, "movie");

        Assert.Equal(["movie.eng.srt", "movie.eng_2.srt", "movie.vtt"], files.Select(f => f.FileName));
        Assert.Equal([0, 1, 2], files.Select(f => f.Stream.SubIndex));
        Assert.Equal(["hdmv_pgs_subtitle"], skipped);
    }

    [Theory]
    [InlineData("subrip", ".srt")]
    [InlineData("mov_text", ".srt")]
    [InlineData("webvtt", ".vtt")]
    [InlineData("ass", ".ass")]
    [InlineData("ssa", ".ass")]
    [InlineData("dvd_subtitle", null)]
    [InlineData("hdmv_pgs_subtitle", null)]
    public void Codec_file_forms(string codec, string? ext) =>
        Assert.Equal(ext, SubtitleProbe.ExtForCodec(codec));

    // ── Registry surface ─────────────────────────────────────────────────────

    [Fact]
    public void Subtitle_actions_accept_the_three_subtitle_types_only()
    {
        using var d = new TestDir();
        var srt = Make.Item(d.File("a.srt", "x"), d.Path);
        var vtt = Make.Item(d.File("a.vtt", "x"), d.Path);
        var ass = Make.Item(d.File("a.ass", "x"), d.Path);
        var txt = Make.Item(d.File("a.txt", "x"), d.Path);
        var mp4 = Make.Item(d.File("a.mp4", "x"), d.Path);

        foreach (var id in new[] { "sub.convert", "sub.shift" })
        {
            var a = A(id);
            Assert.True(a.Accepts(srt), id);
            Assert.True(a.Accepts(vtt), id);
            Assert.True(a.Accepts(ass), id);
            Assert.False(a.Accepts(txt), id);
            Assert.False(a.Accepts(mp4), id);
        }
    }

    [Fact]
    public void Embed_needs_exactly_one_video_and_one_subtitle()
    {
        using var d = new TestDir();
        var video = Make.Item(d.File("a.mp4", "x"), d.Path);
        var video2 = Make.Item(d.File("b.mp4", "x"), d.Path);
        var srt = Make.Item(d.File("a.srt", "x"), d.Path);
        var vtt = Make.Item(d.File("a.vtt", "x"), d.Path);
        var a = A("video.subs.embed");

        Assert.Equal(2, a.Targets([video, srt]).Count);
        Assert.Equal(2, a.Targets([srt, video]).Count);
        Assert.Empty(a.Targets([video]));
        Assert.Empty(a.Targets([video, video2, srt]));
        Assert.Empty(a.Targets([srt, vtt]));
    }

    [Fact]
    public void Subtitle_params_carry_their_defaults()
    {
        var convert = A("sub.convert");
        var format = convert.Params.Single(p => p.Key == "subformat");
        Assert.Equal("srt", format.Default);
        Assert.Equal(["srt", "vtt", "ass"], format.Choices!);

        var shift = A("sub.shift");
        var offset = shift.Params.Single(p => p.Key == "offset");
        Assert.Equal("1", offset.Default);
        Assert.Equal(-3600, offset.Min);
        Assert.Equal(3600, offset.Max);
    }
}
