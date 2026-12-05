namespace CtxDrop.Tests;

/// <summary>Reading a video's size from FFmpeg's stream lines (used so "Resize" never re-encodes a video it wouldn't shrink).</summary>
public class VideoSizeTests
{
    [Theory]
    [InlineData("  Stream #0:0[0x1](und): Video: h264 (High) (avc1 / 0x31637661), yuv420p(progressive), 1920x1080 [SAR 1:1 DAR 16:9], 6409 kb/s, 30 fps", 1920, 1080)]
    [InlineData("  Stream #0:0: Video: vp9 (Profile 0), yuv420p(tv, bt709), 3840x2160, SAR 1:1 DAR 16:9, 60 fps", 3840, 2160)]
    [InlineData("  Stream #0:1: Video: mjpeg (Baseline), yuvj420p(pc, bt470bg/unknown/unknown), 600x600 [SAR 1:1 DAR 1:1], 90k tbr (attached pic)", 600, 600)]
    [InlineData("  Stream #0:0(eng): Video: hevc (Main 10) (hvc1 / 0x31637668), yuv420p10le(tv, bt2020nc/bt2020/arib-std-b67), 1080x1920", 1080, 1920)]
    public void Parses_stream_size(string line, int w, int h)
    {
        Assert.True(Ffmpeg.TryParseVideoSize(line, out var pw, out var ph));
        Assert.Equal((w, h), (pw, ph));
    }

    [Theory]
    [InlineData("  Stream #0:1[0x2](und): Audio: aac (LC) (mp4a / 0x6134706D), 44100 Hz, stereo, fltp, 122 kb/s")]
    [InlineData("  Duration: 00:00:04.00, start: 0.000000, bitrate: 6538 kb/s")]
    [InlineData("    title           : 1920x1080 holiday")]
    public void Ignores_other_lines(string line) => Assert.False(Ffmpeg.TryParseVideoSize(line, out _, out _));
}
