using CtxDrop.Core;

namespace CtxDrop.Tests;

/// <summary>
/// The every-frame mode of video.frames: argument shape (no rate filter, frame sync
/// passthrough, first real track) and the cover-art probe. FFmpeg is not in CI, so
/// the run itself is proven at the plan level — the same level the video join and
/// the frame-rate mode are proven at.
/// </summary>
public class FramesEveryTests
{
    static DropAction A(string id) => ActionRegistry.Create(Make.Settings()).Single(a => a.Id == id);

    [Fact]
    public void Every_args_take_each_frame_as_png_without_a_rate_filter()
    {
        var args = FfArgs.FramesEvery("in.mp4", "out", jpg: false, videoIndex: 0);

        Assert.DoesNotContain(args, a => a.Contains("fps="));
        Assert.Contains("passthrough", args);
        var map = args.IndexOf("-map");
        Assert.True(map >= 0);
        Assert.Equal("0:v:0", args[map + 1]);
        Assert.Equal(Path.Combine("out", "frame_%09d.png"), args[^1]);
        Assert.DoesNotContain("-q:v", args);
    }

    [Fact]
    public void Every_args_write_jpg_at_high_quality()
    {
        var args = FfArgs.FramesEvery("in.mkv", "out", jpg: true, videoIndex: 1);

        var map = args.IndexOf("-map");
        Assert.Equal("0:v:1", args[map + 1]);
        var q = args.IndexOf("-q:v");
        Assert.True(q >= 0);
        Assert.Equal("2", args[q + 1]);
        Assert.Equal(Path.Combine("out", "frame_%09d.jpg"), args[^1]);
    }

    [Fact]
    public void Rate_args_keep_the_fps_filter()
    {
        var args = FfArgs.Frames("in.mp4", "out", 2.5);

        Assert.Contains("fps=2.5", args);
        Assert.Equal(Path.Combine("out", "frame_%05d.png"), args[^1]);
    }

    const string CoverFirst = """
        {"streams":[
          {"codec_type":"video","codec_name":"mjpeg","disposition":{"attached_pic":1}},
          {"codec_type":"audio","codec_name":"aac"},
          {"codec_type":"video","codec_name":"h264","disposition":{"attached_pic":0}}]}
        """;

    const string Plain = """
        {"streams":[
          {"codec_type":"audio","codec_name":"aac"},
          {"codec_type":"video","codec_name":"h264"}]}
        """;

    const string CoverOnly = """
        {"streams":[
          {"codec_type":"audio","codec_name":"aac"},
          {"codec_type":"video","codec_name":"png","disposition":{"attached_pic":1}}]}
        """;

    [Fact]
    public void Probe_skips_cover_art_and_takes_the_real_track()
    {
        Assert.Equal(1, FrameProbe.FirstRealVideoIndex(CoverFirst));
    }

    [Fact]
    public void Probe_takes_the_first_video_stream_when_no_cover_art_is_present()
    {
        Assert.Equal(0, FrameProbe.FirstRealVideoIndex(Plain));
    }

    [Fact]
    public void Probe_finds_no_track_when_only_cover_art_is_present()
    {
        Assert.Equal(-1, FrameProbe.FirstRealVideoIndex(CoverOnly));
        Assert.Equal(-1, FrameProbe.FirstRealVideoIndex("not json"));
    }

    [Fact]
    public void Frames_action_carries_its_params_with_sane_defaults()
    {
        var a = A("video.frames");

        var fps = Assert.Single(a.Params, p => p.Key == "fps");
        Assert.Equal(ParamKind.Number, fps.Kind);
        Assert.Equal("1", fps.Default);

        var mode = Assert.Single(a.Params, p => p.Key == "framesmode");
        Assert.Equal(ParamKind.Choice, mode.Kind);
        Assert.Equal("rate", mode.Default);
        Assert.Equal(["rate", "every"], mode.Choices!);

        var format = Assert.Single(a.Params, p => p.Key == "framesformat");
        Assert.Equal(ParamKind.Choice, format.Kind);
        Assert.Equal("png", format.Default);
        Assert.Equal(["png", "jpg"], format.Choices!);
    }
}
