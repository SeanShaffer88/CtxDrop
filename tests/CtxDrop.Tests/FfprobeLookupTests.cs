using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

/// <summary>ffprobe lookup: an FFmpeg install with no ffprobe is incomplete, and the status says so.</summary>
public class FfprobeLookupTests
{
    [Fact]
    public void Ffprobe_beside_the_ffmpeg_in_use_is_found_first()
    {
        using var dir = new TestDir();
        var ff = Path.Combine(dir.Path, "ffmpeg.exe");
        var probe = Path.Combine(dir.Path, "ffprobe.exe");
        File.WriteAllBytes(ff, [0]);
        File.WriteAllBytes(probe, [0]);
        var s = new Settings { FfmpegPath = ff };

        Assert.Equal(ff, FfmpegLocator.Find(s));
        Assert.Equal(probe, FfmpegLocator.FindProbe(s));

        var r = Automation.FfmpegStatus(s);
        Assert.True((bool)r["found"]!);
        Assert.Equal(probe, (string?)r["ffprobe"]);
        Assert.True((bool)r["complete"]!);
    }

    [Fact]
    public void Status_is_not_complete_when_ffprobe_cannot_be_found()
    {
        using var dir = new TestDir();
        var ff = Path.Combine(dir.Path, "ffmpeg.exe");
        File.WriteAllBytes(ff, [0]);
        var s = new Settings { FfmpegPath = ff };
        // Another ffprobe can be in the tools folder or on PATH of the machine that runs the tests.
        var probe = FfmpegLocator.FindProbe(s);
        Assert.NotEqual(Path.Combine(dir.Path, "ffprobe.exe"), probe);

        var r = Automation.FfmpegStatus(s);
        Assert.Equal(probe is not null, (bool)r["complete"]!);
        Assert.Equal(probe, (string?)r["ffprobe"]);
    }
}
