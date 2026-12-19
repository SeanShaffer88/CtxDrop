using CtxDrop.Core;

namespace CtxDrop.Tests;

public sealed class VideoFrameTextTests
{
    [Theory]
    [InlineData("0", true)]
    [InlineData("1.001", true)]
    [InlineData("3600.000", true)]
    [InlineData("3600.001", false)]
    [InlineData("NaN", false)]
    [InlineData("1e2", false)]
    [InlineData("0,5", false)]
    [InlineData("1:03", false)]
    [InlineData("-1", false)]
    [InlineData("", false)]
    [InlineData("1.0001", false)]
    [InlineData("1\0", false)]
    public void TimestampRequiresExplicitBoundedSeconds(string value, bool valid) =>
        Assert.Equal(valid, VideoFrameText.TryTimestamp(value, out _));

    [Fact]
    public void HeaderRejectsRenamedPlaylistsAndOtherContainers()
    {
        byte[] mp4 = [0, 0, 0, 32, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'i', (byte)'s', (byte)'o', (byte)'m', 0, 0, 2, 0];
        Assert.True(VideoFrameText.IsMp4Header(mp4, 32));
        Assert.False(VideoFrameText.IsMp4Header(mp4, 31));
        Assert.False(VideoFrameText.IsMp4Header("#EXTM3U\n#EXT-X-VERSION:3"u8, 500));
        Assert.False(VideoFrameText.IsMp4Header("RIFF    AVI LIST"u8, 500));
        "qt  "u8.CopyTo(mp4.AsSpan(8));
        Assert.False(VideoFrameText.IsMp4Header(mp4, 32));
    }

    [Fact]
    public async Task WindowsRealToolsUseOnlyTheRequestedFrameWhenExplicitlyConfigured()
    {
        string? ffmpeg = Environment.GetEnvironmentVariable("CTXDROP_FRAME_TEST_FFMPEG");
        string? tesseract = Environment.GetEnvironmentVariable("CTXDROP_FRAME_TEST_TESSERACT");
        if (!OperatingSystem.IsWindows() || string.IsNullOrEmpty(ffmpeg) || string.IsNullOrEmpty(tesseract))
            return;
        string dir = Path.Combine(Path.GetTempPath(), "ctxdrop-test-frame-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.Copy(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf"),
                Path.Combine(dir, "fixture-font.ttf"));
            string mp4 = Path.Combine(dir, "synthetic.mp4");
            var fixture = await ProcessRunner.RunAsync(ffmpeg, ["-hide_banner", "-loglevel", "error",
                "-f", "lavfi", "-i", "color=white:s=640x320:r=5:d=2",
                "-vf", "drawtext=fontfile=fixture-font.ttf:text=FRAME ZERO:fontsize=60:fontcolor=black:x=50:y=105:enable='lt(t,1)',drawtext=fontfile=fixture-font.ttf:text=FRAME ONE:fontsize=60:fontcolor=black:x=50:y=105:enable='gte(t,1)'",
                mp4], null, null, null, CancellationToken.None, dir, new(TimeSpan.FromSeconds(60)));
            Assert.Equal(0, fixture.ExitCode);
            Assert.Equal("FRAME ZERO", (await VideoFrameText.ReadAsync(mp4, "0", ffmpeg, tesseract, CancellationToken.None)).Trim());
            Assert.Equal("FRAME ONE", (await VideoFrameText.ReadAsync(mp4, "1.001", ffmpeg, tesseract, CancellationToken.None)).Trim());
            await Assert.ThrowsAsync<ToolException>(() => VideoFrameText.ReadAsync(mp4, "5", ffmpeg, tesseract, CancellationToken.None));

            string fake = Path.Combine(dir, "playlist.mp4");
            File.WriteAllText(fake, "#EXTM3U\n#EXTINF:2,\nhttps://example.invalid/clip.mp4\n");
            await Assert.ThrowsAsync<ToolException>(() => VideoFrameText.ReadAsync(fake, "0", ffmpeg, tesseract, CancellationToken.None));
        }
        finally
        {
            foreach (var name in new[] { "synthetic.mp4", "playlist.mp4", "fixture-font.ttf" }) File.Delete(Path.Combine(dir, name));
            Directory.Delete(dir);
        }
    }
}
