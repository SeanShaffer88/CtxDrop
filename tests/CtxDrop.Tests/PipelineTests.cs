using System.IO.Compression;

namespace CtxDrop.Tests;

/// <summary>End-to-end: detection → action registry → runner → committed output.</summary>
public class PipelineTests
{
    static readonly List<DropAction> Actions = ActionRegistry.Create(Make.Settings());
    static DropAction A(string id) => Actions.Single(a => a.Id == id);

    static Task<JobResult> Run(string id, params InputItem[] items) => Run(id, Make.NoParams, items);

    static Task<JobResult> Run(string id, IReadOnlyDictionary<string, string> p, params InputItem[] items) =>
        new JobRunner(2).RunAsync(A(id), items, p, Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);

    [Fact]
    public async Task PngToJpg_WritesBesideSource()
    {
        using var d = new TestDir();
        var item = Make.Item(d.Png("pic.png", 50, 40), d.Path);
        var r = await Run("image.jpg", item);
        Assert.Equal(JobStatus.Done, r.Status);
        Assert.Equal(Path.Combine(d.Path, "pic.jpg"), r.Outputs.Single());
        using var img = Image.FromFile(r.Outputs[0]);
        Assert.Equal(new Size(50, 40), img.Size);
        Assert.Empty(Directory.GetFiles(d.Path, "*.partial*"));
    }

    [Fact]
    public async Task Resize_NamesBySize_AndSkipsWhenAlreadySmall()
    {
        using var d = new TestDir();
        var big = Make.Item(d.Png("big.png", 400, 200), d.Path);
        var half = await Run("image.half", big);
        Assert.Equal(Path.Combine(d.Path, "big_200x100.png"), half.Outputs.Single());

        var fit = await Run("image.fit1920", big);
        Assert.Equal(JobStatus.Skipped, fit.Status);
        Assert.Empty(fit.Outputs);
    }

    [Fact]
    public async Task RunningTwice_NeverOverwrites()
    {
        using var d = new TestDir();
        var item = Make.Item(d.Png("p.png", 10, 10), d.Path);
        var first = await Run("image.rotcw", item);
        var second = await Run("image.rotcw", item);
        Assert.Equal(Path.Combine(d.Path, "p_rotated.png"), first.Outputs.Single());
        Assert.Equal(Path.Combine(d.Path, "p_rotated_2.png"), second.Outputs.Single());
    }

    [Fact]
    public async Task Ico_And_Thumbnail()
    {
        using var d = new TestDir();
        var item = Make.Item(d.Png("logo.png", 300, 300), d.Path);
        Assert.Equal(".ico", Path.GetExtension((await Run("image.ico", item)).Outputs.Single()));
        var thumb = (await Run("image.thumb", item)).Outputs.Single();
        using var img = Image.FromFile(thumb);
        Assert.Equal(256, img.Width);
    }

    [Fact]
    public async Task CorruptImage_FailsCleanly()
    {
        using var d = new TestDir();
        var p = d.File("broken.png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4]);
        var r = await Run("image.jpg", Make.Item(p, d.Path));
        Assert.Equal(JobStatus.Failed, r.Status);
        Assert.Contains("decode", r.Message);
        Assert.Single(Directory.GetFiles(d.Path)); // no leftovers
    }

    [Fact]
    public async Task WebpInput_WithoutFfmpeg_ExplainsWhy()
    {
        using var d = new TestDir();
        var p = d.File("a.webp", [.. "RIFF"u8.ToArray(), 0, 0, 0, 0, .. "WEBPVP8 "u8.ToArray()]);
        var item = Make.Item(p, d.Path);
        Assert.True(A("image.png").NeedsFfmpeg(item));
        var r = await Run("image.png", item);
        Assert.Equal(JobStatus.Failed, r.Status);
        Assert.Contains("FFmpeg", r.Message);
    }

    [Fact]
    public async Task Hash_IsCopiedText()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("a.txt", "abc"), d.Path);
        var r = await Run("file.hash", item);
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", r.ClipboardText);
        Assert.Empty(r.Outputs);
    }

    [Fact]
    public async Task ZipFolder_ThenExtract_RoundTrips()
    {
        using var d = new TestDir();
        d.File(@"Album\one.txt", "1");
        d.File(@"Album\deep\two.txt", "2");
        var items = PathIngest.Ingest([Path.Combine(d.Path, "Album")], 100).Items;
        items.ForEach(Detector.Classify);

        var zipped = await Run("file.zip", [.. items]);
        var zip = zipped.Outputs.Single();
        Assert.Equal(Path.Combine(d.Path, "Album.zip"), zip);
        using (var archive = ZipFile.OpenRead(zip))
            Assert.Equal(["Album/deep/two.txt", "Album/one.txt"], archive.Entries.Select(e => e.FullName).Order());

        var extracted = await Run("archive.extract", Make.Item(zip, d.Path));
        var folder = extracted.Outputs.Single();
        Assert.Equal(Path.Combine(d.Path, "Album_2"), folder); // "Album" exists, so _2
        Assert.Equal("2", File.ReadAllText(Path.Combine(folder, "Album", "deep", "two.txt")));
    }

    [Fact]
    public async Task ZipSlip_IsBlocked()
    {
        using var d = new TestDir();
        var zipPath = Path.Combine(d.Path, "evil.zip");
        using (var z = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            using (var w = new StreamWriter(z.CreateEntry("../../escaped.txt").Open())) w.Write("x");
        var r = await Run("archive.extract", Make.Item(zipPath, d.Path));
        Assert.Equal(JobStatus.Failed, r.Status);
        Assert.Contains("unsafe", r.Message);
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(d.Path)!, "escaped.txt")));
        Assert.Empty(Directory.GetDirectories(d.Path));
    }

    [Fact]
    public async Task CustomCommand_RunsWithArgvAndCommits()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("in file.txt", "payload"), d.Path);
        var def = new CustomActionDef
        {
            Title = "Copy via cmd", Exe = "cmd.exe", AppliesTo = ["text"],
            Args = ["/c", "copy", "/y", "{input}", "{output}"], OutputSuffix = "_copy",
        };
        var action = CustomActions.Create(new Settings { CustomActions = [def] }).Single();
        Assert.True(action.Accepts(item));
        var r = await new JobRunner(1).RunAsync(action, [item], Make.NoParams, Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);
        Assert.Equal(JobStatus.Done, r.Status);
        Assert.Equal("payload", File.ReadAllText(r.Outputs.Single()));
        Assert.EndsWith("in file_copy.txt", r.Outputs[0]);
    }

    [Fact]
    public async Task Cancel_LeavesNoPartialFiles()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("x.txt", "x"), d.Path);
        var def = new CustomActionDef
        {
            Title = "Slow", Exe = "powershell.exe", OutputExt = ".out",
            Args = ["-NoProfile", "-Command", "Set-Content -LiteralPath '{output}' -Value partial; Start-Sleep 30"],
        };
        var action = CustomActions.Create(new Settings { CustomActions = [def] }).Single();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var r = await new JobRunner(1).RunAsync(action, [item], Make.NoParams, Make.Settings(), new Tools(null), new Recorder(), cts.Token);
        Assert.Equal(JobStatus.Canceled, r.Status);
        Assert.Equal(["x.txt"], Directory.GetFiles(d.Path).Select(Path.GetFileName));
    }

    [Fact]
    public void MixedBatch_ShowsSectionsPerKind_InCountOrder()
    {
        using var d = new TestDir();
        InputItem[] items =
        [
            Make.Item(d.Png("1.png", 2, 2), d.Path),
            Make.Item(d.Png("2.png", 2, 2), d.Path),
            Make.Item(d.File("v.mp4", [0, 0, 0, 0x20, .. "ftypisom"u8.ToArray(), 0, 0, 0, 0]), d.Path),
        ];
        Assert.Equal([Sections.Image, Sections.Video], Sections.Ordered(items).Take(2));

        var gif = A("video.gif");
        Assert.Equal(1, items.Count(gif.Accepts));                  // only the video
        Assert.Equal(2, items.Count(A("image.jpg").Accepts));       // only the images
        Assert.Equal(3, items.Count(A("file.zip").Accepts));        // everything
        Assert.Equal("Compress 3 files to one .zip", A("file.zip").TitleFor(3));
    }

    [Fact]
    public void AnimatedGif_GetsVideoConversion_NotStillImageOps()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("anim.gif", DetectorTests.Gif(3)), d.Path);
        Assert.True(item.Animated);
        Assert.True(A("image.gif2mp4").Accepts(item));
        Assert.False(A("image.half").Accepts(item));
    }

    [Fact]
    public async Task Batch_actions_report_file_count_and_current_file()
    {
        using var d = new TestDir();
        var items = new[]
        {
            Make.Item(d.File("a.txt", "one"), d.Path),
            Make.Item(d.File("b.txt", "two"), d.Path),
            Make.Item(d.File("c.txt", "three"), d.Path),
        };
        var progress = new BatchRecorder();
        var result = await new JobRunner(1).RunAsync(
            A("file.hash"), items, Make.NoParams, Make.Settings(), new Tools(null),
            new Recorder(), CancellationToken.None, progress);

        Assert.Equal(JobStatus.Done, result.Status);
        Assert.Equal((3, 3, "c.txt"), progress.Values[^1]);
        Assert.Contains(progress.Values, x => x.Completed == 1 && x.Current == "a.txt");
    }

    [Fact]
    public async Task ChecksumAndManifest_ReportCompletedFiles()
    {
        using var d = new TestDir();
        var items = new[]
        {
            Make.Item(d.File("a.txt", "one"), d.Path),
            Make.Item(d.File("b.txt", "two"), d.Path),
        };
        foreach (var id in new[] { "file.checksum", "file.manifest" })
        {
            var progress = new BatchRecorder();
            var result = await new JobRunner(1).RunAsync(
                A(id), items, Make.NoParams, Make.Settings(), new Tools(null),
                new Recorder(), CancellationToken.None, progress);

            Assert.Equal(JobStatus.Done, result.Status);
            Assert.Equal((2, 2, "b.txt"), progress.Values[^1]);
        }
    }

    sealed class BatchRecorder : IProgress<(int Completed, int Total, string? Current)>
    {
        public List<(int Completed, int Total, string? Current)> Values { get; } = [];
        public void Report((int Completed, int Total, string? Current) value) => Values.Add(value);
    }
}
