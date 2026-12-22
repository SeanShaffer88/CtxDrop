namespace CtxDrop.Tests;

public sealed class MediaInputPreservationTests
{
    [Theory]
    [InlineData("png", "89504E470D0A1A0A0000000000000000", "png_pipe")]
    [InlineData("jpg", "FFD8FF00000000000000000000000000", "jpeg_pipe")]
    [InlineData("bmp", "424D0000000000000000000000000000", "bmp_pipe")]
    [InlineData("tiff", "49492A00000000000000000000000000", "tiff_pipe")]
    [InlineData("webp", "52494646000000005745425000000000", "webp_pipe")]
    [InlineData("gif", "47494638396100000000000000000000", "gif")]
    public async Task Avif_stages_a_distinct_owned_input_without_modifying_source(string extension, string signature, string demuxer)
    {
        using var dir = new TestDir();
        var bytes = Convert.FromHexString(signature);
        var source = dir.File("source." + extension, bytes);
        var row = ExternalActions.DepthRows.Single(d => d.Id == "image.avif");
        string copy;
        using (var input = await ExternalActionInput.CreateAsync(row, source, CancellationToken.None))
        {
            copy = input.Path;
            Assert.NotEqual(source, copy);
            Assert.Equal("input.bin", Path.GetFileName(copy));
            Assert.Equal(demuxer, input.ImageDemuxer);
            Assert.Equal(bytes, File.ReadAllBytes(copy));
        }
        Assert.False(File.Exists(copy));
        Assert.Equal(bytes, File.ReadAllBytes(source));
    }

    [Fact]
    public void Extra_items_do_not_disappear_from_subtitle_selection_checks()
    {
        using var dir = new TestDir();
        byte[] header = new byte[16];
        header[3] = 16;
        "ftypisom"u8.CopyTo(header.AsSpan(4));
        var video = Make.Item(dir.File("video.mp4", header), dir.Path);
        var subtitle = Make.Item(dir.File("subtitle.srt", "1\n00:00:00,100 --> 00:00:01,000\nHello\n"), dir.Path);
        var extra = Make.Item(dir.File("extra.txt", "Extra selected file"), dir.Path);
        var action = ActionRegistry.Create(Make.Settings()).Single(a => a.Id == SubtitleEmbedding.ActionId);
        Assert.Equal(2, action.Targets([video, subtitle]).Count);
        Assert.Empty(action.Targets([video, subtitle, extra]));
        var facts = MenuContentEvidence.Inspect([video, subtitle, extra]);
        Assert.Empty(MenuContentEvidence.Targets(action, [video, subtitle, extra], facts));
        Assert.Equal(new[] { ".mp4", ".srt", ".vtt" }, ActionCatalog.Describe(action).InputExtensions);
    }
}
