using CtxDrop.Core;

namespace CtxDrop.Tests;

/// <summary>
/// The video join plan: probe parsing, target choice, and the per-clip normalize
/// arguments. FFmpeg is not in CI, so the run itself is proven at the plan level —
/// the same level the audio join and the loudness tools are proven at.
/// </summary>
public class VideoJoinTests
{
    const string WithAudio = """
        {"streams":[
          {"codec_type":"video","width":1920,"height":1080,"avg_frame_rate":"30000/1001"},
          {"codec_type":"audio","sample_rate":"44100"}],
         "format":{"duration":"12.5"}}
        """;

    const string Silent = """
        {"streams":[
          {"codec_type":"video","width":1919,"height":1079,"avg_frame_rate":"24/1"}],
         "format":{"duration":"3"}}
        """;

    [Fact]
    public void Probe_reads_the_video_and_audio_streams()
    {
        var p = VideoJoin.ParseProbe(WithAudio, "clip.mp4");

        Assert.Equal((1920, 1080), (p.Width, p.Height));
        Assert.Equal(29.97, p.Fps, precision: 2);
        Assert.True(p.HasAudio);
        Assert.Equal(12.5, p.Duration);
    }

    [Fact]
    public void Probe_marks_a_silent_clip()
    {
        var p = VideoJoin.ParseProbe(Silent, "quiet.mkv");

        Assert.False(p.HasAudio);
        Assert.Equal(24, p.Fps);
    }

    [Fact]
    public void Probe_refuses_a_file_with_no_video_stream()
    {
        var ex = Assert.Throws<ToolException>(() =>
            VideoJoin.ParseProbe("""{"streams":[{"codec_type":"audio"}]}""", "song.mp3"));
        Assert.Contains("no video stream", ex.Message);
    }

    [Fact]
    public void Probe_refuses_garbage_plainly()
    {
        var ex = Assert.Throws<ToolException>(() => VideoJoin.ParseProbe("not json", "clip.mp4"));
        Assert.Contains("CtxDrop cannot read", ex.Message);
    }

    [Fact]
    public void The_target_rounds_down_to_even_and_clamps_the_rate()
    {
        var target = VideoJoin.TargetFrom(VideoJoin.ParseProbe(Silent, "quiet.mkv"));

        Assert.Equal((1918, 1078), (target.Width, target.Height));
        Assert.Equal(24, target.Fps);
        Assert.Equal(60, VideoJoin.TargetFrom(new ProbeInfo(640, 480, 120, true, 1)).Fps);
        Assert.Equal(30, VideoJoin.TargetFrom(new ProbeInfo(640, 480, 0, true, 1)).Fps);
    }

    [Fact]
    public void Normalize_args_fit_the_clip_to_the_target()
    {
        var target = new JoinTarget(1280, 720, 30);
        var args = FfArgs.NormalizeForJoin("in.mkv", "part.mp4", target, hasAudio: true);

        var vf = args[args.IndexOf("-vf") + 1];
        Assert.Contains("scale=1280:720", vf);
        Assert.Contains("pad=1280:720", vf);
        Assert.Contains("fps=30", vf);
        Assert.Contains("aresample=48000", args);
        Assert.DoesNotContain("anullsrc=channel_layout=stereo:sample_rate=48000", args);
    }

    [Fact]
    public void Normalize_args_give_a_silent_clip_a_silent_track()
    {
        var target = new JoinTarget(1280, 720, 30);
        var args = FfArgs.NormalizeForJoin("quiet.mkv", "part.mp4", target, hasAudio: false);

        Assert.Contains("anullsrc=channel_layout=stereo:sample_rate=48000", args);
        Assert.Contains("-shortest", args);
        Assert.Contains("1:v:0", args);
        Assert.Contains("0:a:0", args);
    }

    [Fact]
    public void Concat_args_stream_copy_from_the_list()
    {
        var args = FfArgs.ConcatCopies("list.txt", "out.mp4");

        Assert.Equal(["-f", "concat", "-safe", "0", "-i", "list.txt", "-c", "copy"], args.Take(8).ToArray());
        Assert.Equal("out.mp4", args[^1]);
    }

    [Fact]
    public void The_join_is_a_batch_video_action_that_needs_two_files()
    {
        using var d = new TestDir();
        var join = ActionRegistry.Create(Make.Settings()).Single(a => a.Id == "video.join");
        var one = Make.Item(d.File("a.mp4", "x"), d.Path);
        var two = Make.Item(d.File("b.mp4", "x"), d.Path);

        Assert.Equal(ActionMode.Batch, join.Mode);
        Assert.Equal(Sections.Video, join.Section);
        Assert.NotNull(join.Selection);
        Assert.NotNull(join.Selection!([]));
        Assert.NotNull(join.Selection([one]));
        Assert.Null(join.Selection([one, two]));
    }
}
