using System.Text;

namespace CtxDrop.Tests;

/// <summary>
/// The streaming text paths (files over the 64 MB in-memory cap): equivalence with the in-memory
/// transforms on small inputs, and real generated files above the cap through the actions themselves.
/// </summary>
public class TextStreamTests
{
    static readonly List<DropAction> Actions = ActionRegistry.Create(Make.Settings());

    static Task<JobResult> Run(string id, InputItem item, IReadOnlyDictionary<string, string>? p = null) =>
        new JobRunner(1).RunAsync(Actions.Single(a => a.Id == id), [item], p ?? Make.NoParams,
            Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);

    static string Out(string path) => path + ".out";

    // ── Equivalence with the in-memory transforms ────────────────────────────────

    public static IEnumerable<object[]> Samples =>
    [
        ["one\ntwo\nthree\n"],
        ["one\r\ntwo\r\nthree\r\n"],
        ["mixed\nline\r\nendings\rlone"],
        ["no trailing newline\nlast"],
        [""],
        ["\n"],
        ["a\n\n\nb\n"],
        ["dup\ndup\nother\ndup\n"],
        ["  spaced  \n\ttabs\t\nplain\n"],
        ["zebra\napple\n10\n2\nApple\n"],
        ["café ☕ é\nnaïve\n"],
    ];

    [Theory]
    [MemberData(nameof(Samples))]
    public async Task Describe_and_count_match_the_in_memory_versions(string text)
    {
        using var d = new TestDir();
        var path = d.File("s.txt", text);
        Assert.Equal(TextOps.Describe(text), await TextStream.DescribeAsync(path, CancellationToken.None));
        Assert.Equal(TextTools.Count(text), await TextStream.CountAsync(path, CancellationToken.None));
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public async Task Line_endings_match(string text)
    {
        using var d = new TestDir();
        var path = d.File("s.txt", text);
        foreach (var nl in new[] { "\n", "\r\n" })
        {
            var outPath = Out(path);
            await TextStream.ConvertLineEndingsAsync(path, outPath, nl, CancellationToken.None);
            var (converted, _) = TextOps.Decode(File.ReadAllBytes(outPath));
            Assert.Equal(TextOps.LineEndings(text, nl), converted);
            File.Delete(outPath);
        }
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public async Task Line_operations_match(string text)
    {
        using var d = new TestDir();
        var path = d.File("s.txt", text);
        foreach (var op in TextTools.LineOps)
        {
            var outPath = Out(path);
            await TextStream.TransformLinesAsync(path, outPath, op, CancellationToken.None, new Random(7));
            var (converted, _) = TextOps.Decode(File.ReadAllBytes(outPath));
            if (op == "shuffle")
            {
                // Same lines, some order: the permutation algorithm differs from the in-memory shuffle.
                Assert.Equal(TextTools.Lines(text, "sort"), TextTools.Lines(converted, "sort"));
            }
            else Assert.Equal(TextTools.Lines(text, op, new Random(7)), converted, ignoreLineEndingDifferences: false);
            File.Delete(outPath);
        }
    }

    [Fact]
    public async Task Utf16_transcodes_to_utf8()
    {
        using var d = new TestDir();
        var path = Path.Combine(d.Path, "u.txt");
        File.WriteAllText(path, "café\nsecond line\n", new UnicodeEncoding(false, true));
        var outPath = Out(path);
        var name = await TextStream.TranscodeToUtf8Async(path, outPath, CancellationToken.None);
        Assert.Equal("UTF-16 LE", name);
        var (text, enc) = TextOps.Decode(File.ReadAllBytes(outPath));
        Assert.Equal("UTF-8", enc);
        Assert.Equal("café\nsecond line\n", text);
    }

    // ── Files above the cap, through the actions ─────────────────────────────────

    /// <summary>Writes <paramref name="lines"/> numbered lines ("line 0000001 word") with the given ending, in chunks.</summary>
    static string BigFile(TestDir d, string name, int lines, string ending)
    {
        var path = Path.Combine(d.Path, name);
        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        using var w = new StreamWriter(fs, new UTF8Encoding(false));
        var block = new StringBuilder();
        for (int i = 1; i <= lines; i++)
        {
            block.Append("line ").Append(i.ToString("D7")).Append(" word").Append(ending);
            if (block.Length > 1 << 20) { w.Write(block); block.Clear(); }
        }
        w.Write(block);
        w.Flush();
        Assert.True(new FileInfo(path).Length > TextOps.MaxFileBytes, "the fixture must exceed the in-memory cap");
        return path;
    }

    static async Task<long> CountLines(string path)
    {
        using var r = new StreamReader(path);
        long n = 0;
        while (await r.ReadLineAsync() is not null) n++;
        return n;
    }

    [Fact]
    public async Task Big_crlf_file_converts_to_lf()
    {
        using var d = new TestDir();
        var path = BigFile(d, "big.txt", 4_200_000, "\r\n");
        var res = await Run("text.lf", Make.Item(path, d.Path));
        Assert.Equal(JobStatus.Done, res.Status);
        var outPath = res.Outputs.Single();
        Assert.Equal(4_200_000, await CountLines(outPath));
        await using var fs = new FileStream(outPath, FileMode.Open, FileAccess.Read);
        var buf = new byte[1 << 20];
        int n;
        while ((n = await fs.ReadAsync(buf)) > 0)
            Assert.DoesNotContain((byte)'\r', buf.AsSpan(0, n).ToArray());
        using var head = new StreamReader(outPath);
        Assert.Equal("line 0000001 word", await head.ReadLineAsync());
    }

    [Fact]
    public async Task Big_utf16_file_converts_to_utf8()
    {
        using var d = new TestDir();
        var path = Path.Combine(d.Path, "big16.txt");
        using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
        using (var w = new StreamWriter(fs, new UnicodeEncoding(false, true)))
        {
            var block = new StringBuilder();
            for (int i = 1; i <= 2_200_000; i++)
            {
                block.Append("line ").Append(i.ToString("D7")).Append(" word\n");
                if (block.Length > 1 << 20) { w.Write(block); block.Clear(); }
            }
            w.Write(block);
        }
        Assert.True(new FileInfo(path).Length > TextOps.MaxFileBytes);
        var res = await Run("text.utf8", Make.Item(path, d.Path));
        Assert.Equal(JobStatus.Done, res.Status);
        Assert.Equal("Was UTF-16 LE", res.Message);
        Assert.Equal(2_200_000, await CountLines(res.Outputs.Single()));
    }

    [Fact]
    public async Task Big_file_stats_are_counted()
    {
        using var d = new TestDir();
        var path = BigFile(d, "big.txt", 4_200_000, "\n");
        var res = await Run("text.stats", Make.Item(path, d.Path));
        Assert.Equal(JobStatus.Done, res.Status);
        Assert.StartsWith("big.txt: 4,200,000 lines, 12,600,000 words", res.ClipboardText);
    }

    [Fact]
    public async Task Big_file_sorts_and_reverses()
    {
        using var d = new TestDir();
        // Blocks of descending lines: sorting has real work to do across run boundaries.
        var path = Path.Combine(d.Path, "big.txt");
        using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
        using (var w = new StreamWriter(fs, new UTF8Encoding(false)))
        {
            var block = new StringBuilder();
            for (int b = 0; b < 70; b++)
            {
                for (int i = 60_000; i >= 1; i--) block.Append("line ").Append(i.ToString("D7")).Append('\n');
                w.Write(block);
                block.Clear();
            }
        }
        Assert.True(new FileInfo(path).Length > TextOps.MaxFileBytes);
        var item = Make.Item(path, d.Path);

        var sorted = await Run("text.lines", item, new Dictionary<string, string> { ["lines"] = "sort" });
        Assert.Equal(JobStatus.Done, sorted.Status);
        using (var r = new StreamReader(sorted.Outputs.Single()))
        {
            string? prev = null, line;
            long n = 0;
            while ((line = await r.ReadLineAsync()) is not null)
            {
                if (prev is not null) Assert.True(string.CompareOrdinal(prev, line) <= 0, "output is not sorted");
                prev = line;
                n++;
            }
            Assert.Equal(70L * 60_000, n);
            Assert.Equal("line 0060000", prev);
        }

        var reversed = await Run("text.lines", item, new Dictionary<string, string> { ["lines"] = "reverse" });
        Assert.Equal(JobStatus.Done, reversed.Status);
        using var rr = new StreamReader(reversed.Outputs.Single());
        Assert.Equal("line 0000001", await rr.ReadLineAsync()); // the input's last line, first
    }
}
