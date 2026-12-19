using System.Security.Cryptography;
using CtxDrop.Core;
using CtxDrop.Platform;

namespace CtxDrop.Tests;

/// <summary>
/// The per-tool excellence contract, proven rather than promised: every run shows moving
/// progress and can be canceled cleanly; hostile inputs (corrupt, huge, tool missing,
/// output blocked) fail plainly and never harm the original; every parameter carries a
/// working default; private inputs and local model identities are explicitly supplied.
/// </summary>
public class ExcellenceTests
{
    static readonly List<DropAction> Actions = ActionRegistry.Create(Make.Settings());
    static DropAction A(string id) => Actions.Single(a => a.Id == id);

    static Task<JobResult> Run(DropAction a, IProgress<double> progress, CancellationToken ct, params InputItem[] items) =>
        new JobRunner(2).RunAsync(a, items, Make.NoParams, Make.Settings(), new Tools(null), progress, ct);

    static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    static void AssertUntouched(string path, string hashBefore, TestDir d)
    {
        Assert.Equal(hashBefore, Hash(path));
        Assert.Empty(Directory.GetFiles(d.Path, "*.partial*", SearchOption.AllDirectories));
    }

    // ---------- progress + cancel everywhere ----------

    static DropAction SlowAction(Func<JobContext, CancellationToken, Task> run) => new()
    {
        Id = "test.slow", Title = "Slow", Section = Sections.File, Run = run,
    };

    [Fact]
    public async Task Progress_moves_even_when_the_handler_reports_nothing()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("a.txt", "hello"), d.Path);
        var recorder = new Recorder();
        // The handler reports nothing and runs until the creep timer has moved the bar (or 15 s pass).
        // A fixed delay was flaky: on a busy CI runner the 250 ms timer sometimes never fired in time.
        var slow = SlowAction(async (_, ct) =>
        {
            var until = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < until)
            {
                lock (recorder.Values) if (recorder.Values.Any(v => v is > 0 and < 1)) return;
                await Task.Delay(50, ct);
            }
        });

        var r = await Run(slow, recorder, CancellationToken.None, item);

        Assert.Equal(JobStatus.Done, r.Status);
        List<double> values;
        lock (recorder.Values) values = [.. recorder.Values];
        Assert.Contains(values, v => v is > 0 and < 1);          // the creep moved the bar
        Assert.Equal(values.OrderBy(v => v), values);            // never backwards
        Assert.Equal(1, values[^1]);                             // and it lands on done
    }

    [Fact]
    public async Task Progress_reports_never_go_backwards_under_concurrent_reports()
    {
        // The creep timer and a reporting handler call Report from different threads.
        // The tracker promises the delivered sequence never goes backwards; a report
        // decided under the lock but delivered after it would break that promise.
        var recorder = new Recorder();
        using var tracker = new ProgressTracker(recorder);
        var rng = new Random(42);
        var values = Enumerable.Range(0, 2000).Select(_ => rng.NextDouble()).ToArray();
        await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() =>
        {
            for (int j = i; j < values.Length; j += 8) tracker.Report(values[j]);
        })));
        tracker.Complete();

        List<double> seen;
        lock (recorder.Values) seen = [.. recorder.Values];
        Assert.NotEmpty(seen);
        Assert.Equal(seen.OrderBy(v => v), seen);
        Assert.Equal(1, seen[^1]);
    }

    [Fact]
    public async Task Cancel_mid_run_commits_nothing_and_leaves_no_temp()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("a.txt", "hello"), d.Path);
        var hash = Hash(item.Path);
        var slow = SlowAction(async (ctx, ct) =>
        {
            var t = ctx.NewOutput(".bin", " (copy)");
            await File.WriteAllBytesAsync(t.TempPath, [1, 2, 3], ct);
            while (true) await Task.Delay(50, ct); // until canceled
        });
        using var cts = new CancellationTokenSource(300);

        var r = await Run(slow, new Recorder(), cts.Token, item);

        Assert.Equal(JobStatus.Canceled, r.Status);
        Assert.Empty(r.Outputs);
        AssertUntouched(item.Path, hash, d);
        Assert.False(File.Exists(Path.Combine(d.Path, "a.bin")));
    }

    // ---------- torture: hostile inputs ----------

    [Fact]
    public async Task Corrupt_image_fails_plainly_and_touches_nothing()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("pic.png", [0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4, 5, 6, 7, 8]), d.Path);
        var hash = Hash(item.Path);

        var r = await Run(A("image.jpg"), new Recorder(), CancellationToken.None, item);

        Assert.Equal(JobStatus.Failed, r.Status);
        Assert.False(string.IsNullOrWhiteSpace(r.Message));
        AssertUntouched(item.Path, hash, d);
        Assert.False(File.Exists(Path.Combine(d.Path, "pic.jpg")));
    }

    [Fact]
    public async Task Corrupt_archive_fails_plainly_and_touches_nothing()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("pack.zip", "this is not a zip at all, just text in a costume"), d.Path);
        var hash = Hash(item.Path);

        var r = await Run(A("archive.extract"), new Recorder(), CancellationToken.None, item);

        Assert.Equal(JobStatus.Failed, r.Status);
        AssertUntouched(item.Path, hash, d);
    }

    [Fact]
    public async Task Corrupt_text_never_crashes_the_run()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("notes.txt", [0xFF, 0xFE, 0x00, 0x9F, 0x13, 0x37, 0xC3, 0x28]), d.Path);
        var hash = Hash(item.Path);

        var r = await Run(A("text.case"), new Recorder(), CancellationToken.None, item);

        Assert.True(r.Status is JobStatus.Done or JobStatus.Failed or JobStatus.Skipped);
        Assert.Equal(hash, Hash(item.Path));
    }

    [Fact]
    public async Task Huge_sparse_text_streams_through_checksum()
    {
        using var d = new TestDir();
        var path = Path.Combine(d.Path, "big.txt");
        using (var fs = new FileStream(path, FileMode.Create)) fs.SetLength(256L * 1024 * 1024);
        var item = Make.Item(path, d.Path);

        var r = await Run(A("file.checksum"), new Recorder(), CancellationToken.None, item);

        Assert.Equal(JobStatus.Done, r.Status);
        Assert.Equal(256L * 1024 * 1024, new FileInfo(path).Length);
    }

    [Fact]
    public async Task Huge_fake_image_fails_instead_of_being_swallowed_whole()
    {
        using var d = new TestDir();
        var path = Path.Combine(d.Path, "big.png");
        using (var fs = new FileStream(path, FileMode.Create)) fs.SetLength(64L * 1024 * 1024);
        var item = Make.Item(path, d.Path);

        var r = await Run(A("image.jpg"), new Recorder(), CancellationToken.None, item);

        Assert.Equal(JobStatus.Failed, r.Status);
        Assert.False(File.Exists(Path.Combine(d.Path, "big.jpg")));
    }

    [Fact]
    public async Task Missing_tool_is_a_plain_refusal_before_anything_is_touched()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("movie.mp4", [0, 0, 0, 24, 0x66, 0x74, 0x79, 0x70]), d.Path);
        var hash = Hash(item.Path);
        var action = Actions.First(a => a.Run is not null && a.Targets([item]).Count == 1 && a.NeedsFfmpeg(item));

        var r = await Run(action, new Recorder(), CancellationToken.None, item);

        Assert.Equal(JobStatus.Failed, r.Status);
        Assert.Contains("FFmpeg", r.Message ?? "");
        AssertUntouched(item.Path, hash, d);
    }

    [Fact]
    public async Task Blocked_output_path_never_harms_the_input_or_the_blocker()
    {
        using var d = new TestDir();
        var item = Make.Item(d.Png("pic.png", 40, 30), d.Path);
        var hash = Hash(item.Path);
        var blocker = Path.Combine(d.Path, "pic.jpg");
        Directory.CreateDirectory(blocker); // a folder sitting exactly where the output would go

        var r = await Run(A("image.jpg"), new Recorder(), CancellationToken.None, item);

        // Either the planner steps aside to the next free name, or the run fails plainly —
        // what it may never do is overwrite, crash out, or damage anything.
        Assert.True(r.Status is JobStatus.Done or JobStatus.Failed);
        Assert.True(Directory.Exists(blocker));
        Assert.Equal(hash, Hash(item.Path));
        if (r.Status == JobStatus.Done)
            Assert.Equal(Path.Combine(d.Path, "pic_2.jpg"), r.Outputs.Single());
    }

    // ---------- consistency + zero-choice defaults ----------

    [Fact]
    public void Every_parameter_has_a_valid_default_or_an_explicit_required_input()
    {
        var problems = new List<string>();
        // Model paths and identities, search queries, and an OCR frame time require an explicit choice.
        var explicitInputs = new HashSet<(string Action, string Parameter)>
        {
            ("context.bundle.search", "query"), ("video.frame.ocr", "frame_ocr_seconds"),
            ("media.speech.subtitles", "model"), ("media.speech.transcript", "model"), ("image.upscale.local", "esrgan_models"),
            ("image.background.local", "onnx_model"), ("image.background.local", "onnx_sha256"),
            ("doc.layout.local", "mineru_models"), ("audio.stems.local", "demucs_repo"),
            ("audio.stems.local", "demucs_model"), ("audio.stems.local", "demucs_sha256"),
        };
        foreach (var a in Actions)
        {
            foreach (var group in a.Params.GroupBy(p => p.Key).Where(g => g.Count() > 1))
                problems.Add($"{a.Id}: duplicate parameter '{group.Key}'");
            foreach (var p in a.Params)
            {
                if (explicitInputs.Remove((a.Id, p.Key)))
                {
                    if (p.Optional || p.Kind != ParamKind.Text || !string.IsNullOrEmpty(p.Default))
                        problems.Add($"{a.Id}: explicit input '{p.Key}' must be required text without an inferred default");
                    continue;
                }
                if (p.Sensitive)
                {
                    if (!string.IsNullOrEmpty(p.Default) || p.Kind != ParamKind.Text)
                        problems.Add($"{a.Id}: private parameter '{p.Key}' must be text with no saved default");
                    continue;
                }
                if (string.IsNullOrEmpty(p.Default) && !p.Optional && p.Kind != ParamKind.Bool)
                    problems.Add($"{a.Id}: parameter '{p.Key}' has no default");
                switch (p.Kind)
                {
                    case ParamKind.Choice:
                        if (p.Choices is null || p.Choices.Length == 0)
                            problems.Add($"{a.Id}: choice parameter '{p.Key}' lists no choices");
                        else if (!p.Choices.Contains(p.Default))
                            problems.Add($"{a.Id}: choice parameter '{p.Key}' defaults to '{p.Default}', which is not one of its choices");
                        break;
                    case ParamKind.Int:
                        if (!int.TryParse(p.Default, out var iv))
                            problems.Add($"{a.Id}: int parameter '{p.Key}' default '{p.Default}' does not parse");
                        else if (p.Max > p.Min && (iv < p.Min || iv > p.Max))
                            problems.Add($"{a.Id}: int parameter '{p.Key}' default {iv} is outside {p.Min}..{p.Max}");
                        break;
                    case ParamKind.Number:
                        if (!double.TryParse(p.Default, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out var dv))
                            problems.Add($"{a.Id}: number parameter '{p.Key}' default '{p.Default}' does not parse");
                        else if (p.Max > p.Min && (dv < p.Min || dv > p.Max))
                            problems.Add($"{a.Id}: number parameter '{p.Key}' default {dv} is outside {p.Min}..{p.Max}");
                        break;
                }
            }
        }
        foreach (var input in explicitInputs) problems.Add($"Missing explicit input contract: {input.Action}:{input.Parameter}");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>Stands in for the OS so the sweep never prints a page or replaces the clipboard.</summary>
    sealed class QuietPlatform : IPlatformServices
    {
        readonly IPlatformServices _real = new WindowsPlatformServices();
        public void PrintFile(string path) { }
        public void CopyText(string text) { }
        public void RevealInFileManager(string path) { }
        public string GetUserDataDirectory() => _real.GetUserDataDirectory();
        public char PathSeparator => _real.PathSeparator;
    }

    [Fact]
    public async Task Every_builtin_tool_runs_with_zero_choices_made()
    {
        PlatformServices.SetForTests(new QuietPlatform()); // this test's flow only
        using var d = new TestDir();
        var inputs = new[]
        {
            Make.Item(d.Png("sweep.png", 50, 40), d.Path),
            Make.Item(d.File("sweep.txt", "hello world\nsecond line\n"), d.Path),
        };
        var failures = new List<string>();
        foreach (var a in Actions)
        {
            if (a.Run is null || a.Instant is not null || a.NeedsOffice || a.RequiredCapability != Capability.None)
                continue;
            foreach (var item in inputs)
            {
                if (!a.Accepts(item) || a.NeedsFfmpeg(item) || a.Targets([item]).Count != 1) continue;
                var r = await Run(a, new Recorder(), CancellationToken.None, item);
                if (r.Status == JobStatus.Failed)
                    failures.Add($"{a.Id} on {Path.GetExtension(item.Path)}: {r.Message}");
            }
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }
}
