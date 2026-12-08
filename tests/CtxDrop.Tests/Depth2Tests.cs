using CtxDrop.Core;

namespace CtxDrop.Tests;

/// <summary>
/// Depth round 2: loudness for video, joined audio, the watermark, and PDF page
/// extraction. The native watermark runs end to end; the tool-backed actions are
/// proven at the argument and refusal level (their tools are not in CI).
/// </summary>
public class Depth2Tests
{
    static DropAction A(string id) => ActionRegistry.Create(Make.Settings()).Single(a => a.Id == id);

    [Fact]
    public async Task Watermark_draws_the_text_and_keeps_the_original()
    {
        using var d = new TestDir();
        var png = d.Png("photo.png", 400, 200);
        var before = File.ReadAllBytes(png);
        var item = Make.Item(png, d.Path);

        var r = await new JobRunner(1).RunAsync(A("image.watermark"), [item],
            new Dictionary<string, string> { ["text"] = "© 2026 Alex" },
            Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);

        Assert.Equal(JobStatus.Done, r.Status);
        var output = Assert.Single(r.Outputs);
        Assert.True(File.Exists(output));
        Assert.Equal(before, File.ReadAllBytes(png)); // the original is never written

        // The mark lives in the bottom-right corner: pixels there changed.
        using var src = System.Drawing.Image.FromFile(png);
        using var dst = System.Drawing.Image.FromFile(output);
        Assert.Equal((400, 200), (dst.Width, dst.Height));
        var changed = 0;
        using var sb = new System.Drawing.Bitmap(src);
        using var db = new System.Drawing.Bitmap(dst);
        for (var x = 240; x < 400; x++)
            for (var y = 160; y < 200; y++)
                if (sb.GetPixel(x, y) != db.GetPixel(x, y)) changed++;
        Assert.True(changed > 20, $"expected the watermark to change the corner, got {changed} changed pixels");
    }

    [Fact]
    public async Task Watermark_without_text_skips_with_the_reason()
    {
        using var d = new TestDir();
        var item = Make.Item(d.Png("photo.png", 120, 80), d.Path);

        var r = await new JobRunner(1).RunAsync(A("image.watermark"), [item],
            Make.NoParams, Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);

        Assert.Equal(JobStatus.Skipped, r.Status);
        Assert.Contains("watermark", r.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Normalize_video_args_carry_the_loudness_target()
    {
        var args = FfArgs.NormalizeVideo("in.mkv", "out.mp4");

        Assert.Contains("loudnorm=I=-16:TP=-1.5:LRA=11", args);
        Assert.Contains("0:v:0", args);
        Assert.Contains("0:a:0", args);
        Assert.Equal("out.mp4", args[^1]);
    }

    [Fact]
    public void Join_audio_args_concat_every_input_in_order()
    {
        var args = FfArgs.JoinAudio(["a.wav", "b.mp3", "c.flac"], "out.mp3");

        Assert.Equal(["-i", "a.wav", "-i", "b.mp3", "-i", "c.flac"], args.Take(6).ToArray());
        Assert.Contains("[0:a:0][1:a:0][2:a:0]concat=n=3:v=0:a=1[a]", args);
        Assert.Contains("libmp3lame", args);
    }

    [Fact]
    public async Task Extract_pages_refuses_plainly_and_writes_nothing()
    {
        // Without Ghostscript the run refuses for the missing tool; with it, for the
        // backwards range. Either way the refusal is plain and nothing is written.
        using var d = new TestDir();
        var pdf = d.File("doc.pdf", "%PDF-1.4 fake");
        var item = Make.Item(pdf, d.Path);

        var r = await new JobRunner(1).RunAsync(A("doc.pdf.pages"), [item],
            new Dictionary<string, string> { ["first"] = "5", ["last"] = "2" },
            Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);

        Assert.Equal(JobStatus.Failed, r.Status);
        Assert.False(string.IsNullOrWhiteSpace(r.Message));
        Assert.Empty(r.Outputs);
    }

    [Fact]
    public void The_catalog_holds_the_four_new_actions()
    {
        var ids = ActionRegistry.Create(Make.Settings()).Select(a => a.Id).ToHashSet();
        Assert.Contains("video.normalize", ids);
        Assert.Contains("audio.join", ids);
        Assert.Contains("image.watermark", ids);
        Assert.Contains("doc.pdf.pages", ids);
    }
}
