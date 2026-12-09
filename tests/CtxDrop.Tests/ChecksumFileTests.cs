using System.Security.Cryptography;

namespace CtxDrop.Tests;

/// <summary>
/// The checksum-file parse and verdict rules, plus the two registry facts this batch
/// adds: checksum.verify accepts the three checksum extensions, and an ISO file
/// classifies as an archive the 7-Zip extract row takes.
/// </summary>
public class ChecksumFileTests
{
    static readonly string H1 = new('a', 64);
    static readonly string H2 = new('B', 64); // uppercase on purpose: hashes compare loosely

    [Fact]
    public void Parse_ReadsBothLineShapes()
    {
        var entries = ChecksumFile.Parse($"{H1}  plain.txt\n{H2} *binary.bin\n{H1} one-space.txt\n{H1}\ttab.txt", "sha256");
        Assert.Equal(4, entries.Count);
        Assert.Equal("plain.txt", entries[0].Name);
        Assert.Equal("binary.bin", entries[1].Name);
        Assert.Equal("one-space.txt", entries[2].Name);
        Assert.Equal("tab.txt", entries[3].Name);
        Assert.Equal(H1, entries[0].Hash);
        Assert.Equal(new string('b', 64), entries[1].Hash); // normalized to lowercase
    }

    [Fact]
    public void Parse_BareHashHasNoName()
    {
        var entries = ChecksumFile.Parse(H1, "sha256");
        Assert.Single(entries);
        Assert.Null(entries[0].Name);
    }

    [Fact]
    public void Parse_SkipsGarbageCommentsAndBlanks()
    {
        var text = string.Join("\n",
            "",
            "# a comment",
            "not a checksum line",
            "zzzz  too-short-and-not-hex.txt",
            $"{new string('c', 63)}  short-hash.txt",   // right shape, wrong length
            $"{new string('g', 64)}  not-hex.txt",      // right length, not hex
            $"{H1}  good.txt");
        var entries = ChecksumFile.Parse(text, "sha256");
        Assert.Single(entries);
        Assert.Equal("good.txt", entries[0].Name);
    }

    [Fact]
    public void Parse_UsesTheAlgorithmsHashLength()
    {
        var md5 = new string('d', 32);
        Assert.Single(ChecksumFile.Parse($"{md5}  file.bin", "md5"));
        Assert.Empty(ChecksumFile.Parse($"{H1}  file.bin", "md5")); // a sha256 line is not an md5 entry
        Assert.Single(ChecksumFile.Parse($"{new string('e', 128)}  file.bin", "sha512"));
    }

    [Fact]
    public void TargetPath_NamedFileSitsBesideTheChecksumFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sums");
        var sum = Path.Combine(dir, "SHA256SUMS.sha256");
        Assert.Equal(Path.Combine(dir, "sub", "file.bin"),
            ChecksumFile.TargetPath(new ChecksumEntry(H1, "sub/file.bin"), sum));
    }

    [Fact]
    public void TargetPath_BareHashNamesTheStemSibling()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sums");
        var sum = Path.Combine(dir, "movie.iso.sha256");
        var bare = new ChecksumEntry(H1, null);
        Assert.Equal(Path.Combine(dir, "movie.iso"), ChecksumFile.TargetPath(bare, sum));
        Assert.Equal("movie.iso", ChecksumFile.DisplayName(bare, sum));
    }

    [Fact]
    public void Judge_CoversOkMismatchAndMissing()
    {
        Assert.Equal(ChecksumStatus.Ok, ChecksumFile.Judge("a", H1, new string('A', 64)).Status);
        Assert.Equal(ChecksumStatus.Mismatch, ChecksumFile.Judge("a", H1, H2).Status);
        Assert.Equal(ChecksumStatus.Missing, ChecksumFile.Judge("a", H1, null).Status);
    }

    [Fact]
    public void Report_ListsEveryFileWithItsVerdict()
    {
        var lines = new[]
        {
            ChecksumFile.Judge("good.bin", H1, H1),
            ChecksumFile.Judge("bad.bin", H1, H2),
            ChecksumFile.Judge("gone.bin", H1, null),
        };
        Assert.False(ChecksumFile.AllOk(lines));
        var report = ChecksumFile.Report(lines);
        Assert.Contains("good.bin: OK", report);
        Assert.Contains("bad.bin: FAILED", report);
        Assert.Contains("gone.bin: MISSING", report);
        Assert.True(ChecksumFile.AllOk([ChecksumFile.Judge("good.bin", H1, H1)]));
    }

    static readonly List<DropAction> Actions = ActionRegistry.Create(Make.Settings());
    static DropAction A(string id) => Actions.Single(a => a.Id == id);

    [Theory]
    [InlineData("sums.sha256", true)]
    [InlineData("sums.sha512", true)]
    [InlineData("sums.md5", true)]
    [InlineData("notes.txt", false)]
    [InlineData("data.bin", false)]
    public void Verify_AcceptsOnlyChecksumFiles(string name, bool expected)
    {
        using var d = new TestDir();
        var item = Make.Item(d.File(name, "x"), d.Path);
        Assert.Equal(expected, A("checksum.verify").Accepts(item));
    }

    [Fact]
    public void Iso_ClassifiesAsArchiveAndTheSevenZipRowTakesIt()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("disc.iso", new byte[] { 1, 2, 3, 4 }), d.Path);
        Assert.Equal(FileKind.Archive, item.Kind);
        Assert.Equal("iso", item.Format);
        Assert.True(A("archive.extract7z").Accepts(item));
    }

    static string Sha256Of(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    static Task<JobResult> RunVerify(InputItem item) =>
        new JobRunner(1).RunAsync(A("checksum.verify"), [item], Make.NoParams, Make.Settings(),
            new Tools(null), new Recorder(), CancellationToken.None);

    [Fact]
    public async Task Verify_AllMatchEndsDoneWithTheReport()
    {
        using var d = new TestDir();
        var data = d.File("data.bin", "payload");
        var sums = d.File("data.bin.sha256", $"{Sha256Of(data)} *data.bin\n");
        var result = await RunVerify(Make.Item(sums, d.Path));
        Assert.Equal(JobStatus.Done, result.Status);
        Assert.Empty(result.Outputs);
        Assert.Contains("data.bin: OK", result.Message);
        Assert.Equal(result.Message, result.ClipboardText);
    }

    [Fact]
    public async Task Verify_MismatchEndsFailedAndNamesTheFile()
    {
        using var d = new TestDir();
        d.File("data.bin", "payload");
        var sums = d.File("data.bin.sha256", $"{new string('0', 64)} *data.bin\n");
        var result = await RunVerify(Make.Item(sums, d.Path));
        Assert.Equal(JobStatus.Failed, result.Status);
        Assert.Contains("data.bin: FAILED", result.Message);
    }

    [Fact]
    public async Task Verify_MissingFileEndsFailedAndNamesIt()
    {
        using var d = new TestDir();
        var sums = d.File("gone.bin.sha256", $"{new string('0', 64)} *gone.bin\n");
        var result = await RunVerify(Make.Item(sums, d.Path));
        Assert.Equal(JobStatus.Failed, result.Status);
        Assert.Contains("gone.bin: MISSING", result.Message);
    }

    [Fact]
    public async Task Verify_BareHashChecksTheStemSibling()
    {
        using var d = new TestDir();
        var data = d.File("movie.iso", "disc");
        var sums = d.File("movie.iso.sha256", $"{Sha256Of(data)}\n");
        var result = await RunVerify(Make.Item(sums, d.Path));
        Assert.Equal(JobStatus.Done, result.Status);
        Assert.Contains("movie.iso: OK", result.Message);
    }
}
