using CtxDrop.Core;

namespace CtxDrop.Tests;

/// <summary>
/// Shrink to a set size: the pure quality/scale search (fake encodes with known sizes)
/// and the handler end to end on noisy pictures, whose encodes are too big to cheat.
/// </summary>
public class ImageFitTests
{
    static DropAction A(string id) => ActionRegistry.Create(Make.Settings()).Single(a => a.Id == id);

    // ── The pure search ─────────────────────────────────────────────────────

    [Fact]
    public void Scaled_size_steps_down_by_the_factor_and_never_below_one()
    {
        Assert.Equal((1000, 500), ImageFit.ScaledSize(1000, 500, 0));
        Assert.Equal((850, 425), ImageFit.ScaledSize(1000, 500, 1));
        Assert.Equal((722, 361), ImageFit.ScaledSize(1000, 500, 2));
        Assert.Equal((1, 1), ImageFit.ScaledSize(2, 2, ImageFit.MaxScaleSteps));
        var prev = (int.MaxValue, int.MaxValue);
        for (int step = 0; step <= ImageFit.MaxScaleSteps; step++)
        {
            var s = ImageFit.ScaledSize(4000, 3000, step);
            Assert.True(s.Item1 < prev.Item1 && s.Item2 < prev.Item2, "each step must shrink both dimensions");
            prev = s;
        }
    }

    [Fact]
    public async Task Search_picks_the_highest_quality_that_fits_at_full_size()
    {
        // Fake JPEG: 100 bytes per quality point at full size, less when scaled.
        static Task<long> Encode(int w, int h, int q) =>
            Task.FromResult((long)w * h / 10_000 * q);

        var fit = await ImageFit.FitAsync(1000, 1000, 5_000, lossy: true, Encode, CancellationToken.None);

        Assert.NotNull(fit);
        Assert.Equal((1000, 1000), (fit.Width, fit.Height));
        Assert.Equal(50, fit.Quality); // 100 × q ≤ 5000, and q = 51 would give 5100
        Assert.True(fit.Bytes <= 5_000);
        Assert.InRange(fit.Quality, ImageFit.MinQuality, ImageFit.MaxQuality);
    }

    [Fact]
    public async Task Search_scales_down_when_no_quality_fits()
    {
        // Fake JPEG: (w × h / 100) bytes per quality point. At 100×100 the floor
        // encode is 100 × 10 = 1000 bytes; at 85×85 it is 720; at 72×72 it is 510 —
        // all over the 500 limit. At 61×61 the floor is 370, and 37 × 13 = 481 fits
        // while 37 × 14 = 518 does not.
        static Task<long> Encode(int w, int h, int q) =>
            Task.FromResult((long)w * h / 100 * q);

        var fit = await ImageFit.FitAsync(100, 100, 500, lossy: true, Encode, CancellationToken.None);

        Assert.NotNull(fit);
        Assert.Equal((61, 61), (fit.Width, fit.Height));
        Assert.Equal(13, fit.Quality);
        Assert.True(fit.Bytes <= 500);
    }

    [Fact]
    public async Task Search_returns_null_when_nothing_fits_and_stays_bounded()
    {
        var calls = 0;
        Task<long> Encode(int w, int h, int q) { calls++; return Task.FromResult(1_000_000L); }

        var fit = await ImageFit.FitAsync(800, 600, 500, lossy: true, Encode, CancellationToken.None);

        Assert.Null(fit);
        // One floor probe per scale step, nothing more: the search cannot run away.
        Assert.Equal(ImageFit.MaxScaleSteps + 1, calls);
    }

    [Fact]
    public async Task Search_for_png_scales_only_until_it_fits()
    {
        // Fake PNG: size follows the pixel count alone; quality is not a dial.
        static Task<long> Encode(int w, int h, int q) => Task.FromResult((long)w * h);

        var fit = await ImageFit.FitAsync(1000, 1000, 600_000, lossy: false, Encode, CancellationToken.None);

        Assert.NotNull(fit);
        Assert.Equal((722, 722), (fit.Width, fit.Height)); // 1000² and 850² are over, 722² = 521,284 fits
        Assert.Equal(0, fit.Quality);
        Assert.True(fit.Bytes <= 600_000);
    }

    // ── The handler ─────────────────────────────────────────────────────────

    /// <summary>A noise picture: real encodes of it stay large, like a photo's do.</summary>
    static string NoisePng(TestDir d, string name, int w, int h)
    {
        var rnd = new Random(1234);
        using var bmp = new System.Drawing.Bitmap(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                bmp.SetPixel(x, y, System.Drawing.Color.FromArgb(rnd.Next(256), rnd.Next(256), rnd.Next(256)));
        var p = System.IO.Path.Combine(d.Path, name);
        bmp.Save(p, System.Drawing.Imaging.ImageFormat.Png);
        return p;
    }

    static async Task<JobResult> RunFit(InputItem item, IReadOnlyDictionary<string, string> ps) =>
        await new JobRunner(1).RunAsync(A("image.fit"), [item], ps,
            Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);

    [Fact]
    public async Task Fit_writes_a_png_copy_under_the_limit_and_keeps_the_original()
    {
        using var d = new TestDir();
        var png = NoisePng(d, "photo.png", 800, 600);
        var before = File.ReadAllBytes(png);
        Assert.True(before.Length > 300 * 1024, "the noise picture must start over the limit");

        // Noise barely compresses, so only the scale steps can bring the copy down:
        // the search must shrink the picture until the PNG fits under 300 KB.
        var r = await RunFit(Make.Item(png, d.Path),
            new Dictionary<string, string> { ["maxkb"] = "300", ["fitformat"] = "keep" });

        Assert.True(r.Status == JobStatus.Done, $"expected Done, got {r.Status}: {r.Message}");
        var output = Assert.Single(r.Outputs);
        Assert.EndsWith("_fitted.png", output);
        Assert.True(new FileInfo(output).Length <= 300 * 1024, "the copy must be under the limit");
        Assert.Equal(before, File.ReadAllBytes(png)); // the original is never written
    }

    [Fact]
    public async Task Fit_to_jpeg_searches_quality_and_lands_under_the_limit()
    {
        using var d = new TestDir();
        var png = NoisePng(d, "photo.png", 800, 600);

        var r = await RunFit(Make.Item(png, d.Path),
            new Dictionary<string, string> { ["maxkb"] = "100", ["fitformat"] = "jpeg" });

        Assert.True(r.Status == JobStatus.Done, $"expected Done, got {r.Status}: {r.Message}");
        var output = Assert.Single(r.Outputs);
        Assert.EndsWith("_fitted.jpg", output);
        Assert.True(new FileInfo(output).Length <= 100 * 1024);
    }

    [Fact]
    public async Task Fit_skips_when_even_the_smallest_copy_is_over_the_limit()
    {
        using var d = new TestDir();
        var png = NoisePng(d, "photo.png", 800, 600);

        var r = await RunFit(Make.Item(png, d.Path),
            new Dictionary<string, string> { ["maxkb"] = "5", ["fitformat"] = "keep" });

        Assert.True(r.Status == JobStatus.Skipped, $"expected Skipped, got {r.Status}: {r.Message}");
        Assert.Contains("over the limit", r.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(r.Outputs);
    }

    [Fact]
    public async Task Fit_of_a_small_picture_is_a_plain_copy()
    {
        using var d = new TestDir();
        var png = d.Png("small.png", 60, 40);
        var before = File.ReadAllBytes(png);

        var r = await RunFit(Make.Item(png, d.Path), Make.NoParams);

        Assert.Equal(JobStatus.Done, r.Status);
        var output = Assert.Single(r.Outputs);
        Assert.EndsWith("_fitted.png", output);
        Assert.Equal(before, File.ReadAllBytes(output)); // already under the limit: copied, not re-encoded
        Assert.Equal(FormattableString.Invariant($"Saved {before.Length:N0} bytes (limit 512,000 bytes)."), r.Message);
    }

    [Fact]
    public async Task Fit_never_commits_an_over_limit_copy_when_the_dropped_file_grows()
    {
        using var d = new TestDir();
        var png = d.Png("changed.png", 60, 40);
        var atDrop = Make.Item(png, d.Path);
        Assert.InRange(atDrop.Size, 1L, 5L * 1024);
        var current = File.ReadAllBytes(NoisePng(d, "larger.png", 160, 160));
        Assert.True(current.Length > 5 * 1024);
        File.WriteAllBytes(png, current);

        var r = await RunFit(atDrop, new Dictionary<string, string> { ["maxkb"] = "5", ["fitformat"] = "keep" });

        Assert.Equal(JobStatus.Skipped, r.Status);
        Assert.Contains("now over the limit", r.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(r.Outputs);
        Assert.False(File.Exists(Path.Combine(d.Path, "changed_fitted.png")));
        Assert.Equal(current, File.ReadAllBytes(png));
    }

    [Fact]
    public void Fit_action_carries_its_params_with_sane_defaults()
    {
        var a = A("image.fit");
        var maxkb = Assert.Single(a.Params, p => p.Key == "maxkb");
        Assert.Equal(ParamKind.Int, maxkb.Kind);
        Assert.Equal("500", maxkb.Default);
        Assert.Equal("Max size (KiB)", maxkb.Label);
        Assert.Contains("488 KiB", maxkb.Hint);
        var fmt = Assert.Single(a.Params, p => p.Key == "fitformat");
        Assert.Equal(ParamKind.Choice, fmt.Kind);
        Assert.Equal("keep", fmt.Default);
        Assert.Equal(["keep", "jpeg", "webp"], fmt.Choices!);
    }
}
