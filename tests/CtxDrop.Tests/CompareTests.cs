using System.Drawing;

namespace CtxDrop.Tests;

/// <summary>Text diff, HTML/unified output, image comparison and the "exactly two files" rule.</summary>
public class CompareTests
{
    static readonly List<DropAction> Actions = ActionRegistry.Create(Make.Settings());
    static DropAction A(string id) => Actions.Single(a => a.Id == id);

    static Task<JobResult> Run(string id, IReadOnlyDictionary<string, string> ps, params InputItem[] items) =>
        new JobRunner(2).RunAsync(A(id), items, ps, Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);

    /// <summary>Rebuilds both sides from an edit script; checks each line index is used once, in order.</summary>
    static (List<string> A, List<string> B) Apply(string[] a, string[] b, List<TextDiff.Edit> edits)
    {
        var ra = new List<string>(); var rb = new List<string>();
        int ia = 0, ib = 0;
        foreach (var e in edits)
        {
            if (e.Op != TextDiff.Op.Added) { Assert.Equal(ia++, e.A); ra.Add(a[e.A]); }
            if (e.Op != TextDiff.Op.Removed) { Assert.Equal(ib++, e.B); rb.Add(b[e.B]); }
            if (e.Op == TextDiff.Op.Same) Assert.Equal(a[e.A], b[e.B]);
        }
        return (ra, rb);
    }

    [Fact]
    public void Diff_is_a_valid_minimal_script()
    {
        string[] a = ["a", "b", "c", "d", "e", "f"];
        string[] b = ["a", "x", "c", "d", "f", "g"];
        var edits = TextDiff.Lines(a, b);
        var (ra, rb) = Apply(a, b, edits);
        Assert.Equal(a, ra);
        Assert.Equal(b, rb);
        var s = TextDiff.Summarize(edits);
        Assert.Equal((2, 2, 4), (s.Added, s.Removed, s.Same)); // b→x, e removed, g added
    }

    [Fact]
    public void Random_diffs_rebuild_both_sides()
    {
        var rng = new Random(7);
        for (int round = 0; round < 300; round++)
        {
            var a = Enumerable.Range(0, rng.Next(0, 40)).Select(_ => ((char)('a' + rng.Next(5))).ToString()).ToArray();
            var b = a.Where(_ => rng.Next(4) > 0).Concat(Enumerable.Range(0, rng.Next(0, 5)).Select(_ => "z")).OrderBy(_ => rng.Next(10) == 0 ? 1 : 0).ToArray();
            var edits = TextDiff.Lines(a, b);
            var (ra, rb) = Apply(a, b, edits);
            Assert.Equal(a, ra);
            Assert.Equal(b, rb);
            // Never worse than "remove everything, add everything".
            var s = TextDiff.Summarize(edits);
            Assert.True(s.Added + s.Removed <= a.Length + b.Length);
        }
    }

    [Fact]
    public void Identical_and_empty_inputs()
    {
        Assert.True(TextDiff.Summarize(TextDiff.Lines(["x", "y"], ["x", "y"])).Identical);
        Assert.Equal(2, TextDiff.Summarize(TextDiff.Lines([], ["x", "y"])).Added);
        Assert.Equal(["a", "b"], TextDiff.SplitLines("a\r\nb\r\n"));
        Assert.Empty(TextDiff.SplitLines(""));
    }

    [Fact]
    public void Past_the_edit_limit_the_middle_becomes_one_replaced_block()
    {
        // 6,001 removals + 6,001 additions minimum, well past MaxEditDistance (4,000).
        string[] U(string p, int n) => [.. Enumerable.Range(0, n).Select(i => p + i)];
        string[] a = ["head", .. U("a", 3000), "shared", .. U("b", 3000), "tail"];
        string[] b = ["head", .. U("c", 3000), "shared", .. U("d", 3000), "tail"];
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var edits = TextDiff.Lines(a, b);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"took {sw.Elapsed}");
        var (ra, rb) = Apply(a, b, edits);
        Assert.Equal(a, ra);
        Assert.Equal(b, rb);
        // Head and tail are trimmed first; the middle (including "shared") is reported as replaced.
        var s = TextDiff.Summarize(edits);
        Assert.Equal((6001, 6001, 2), (s.Added, s.Removed, s.Same));
        Assert.Equal(TextDiff.Op.Same, edits[0].Op);
        Assert.Equal(TextDiff.Op.Same, edits[^1].Op);
        Assert.All(edits.Skip(1).Take(6001), e => Assert.Equal(TextDiff.Op.Removed, e.Op));

        // Just under the limit the result is still exact.
        string[] c = [.. U("x", 1000), "keep", .. U("y", 900)];
        string[] d = [.. U("z", 1000), "keep", .. U("w", 900)];
        var exact = TextDiff.Summarize(TextDiff.Lines(c, d));
        Assert.Equal((1900, 1900, 1), (exact.Added, exact.Removed, exact.Same));
    }

    [Fact]
    public void Diff_stops_when_canceled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => TextDiff.Diff([1, 2, 3], [1, 4, 3], cts.Token));
        Assert.Equal(3, TextDiff.Diff([1, 2, 3], [1, 2, 3], cts.Token).Count); // nothing to search: no wait, no throw
    }

    [Fact]
    public async Task Oversized_text_is_refused_with_a_reason()
    {
        using var d = new TestDir();
        var small = Make.Item(d.File("small.txt", "a\n"), d.Path);
        var big = Path.Combine(d.Path, "big.txt");
        using (var f = File.Create(big)) f.SetLength(CompareHandlers.MaxTextBytes + 1);
        var r = await Run("text.compare", Make.NoParams, small, Make.Item(big, d.Path));
        Assert.Equal(JobStatus.Failed, r.Status);
        Assert.Equal("big.txt is too large to compare (64.0 MB; the limit is 64 MB).", r.Message);

        var many = d.File("many.txt", string.Concat(Enumerable.Repeat("x\n", CompareHandlers.MaxLines + 1)));
        var r2 = await Run("text.compare", Make.NoParams, small, Make.Item(many, d.Path));
        Assert.Equal(JobStatus.Failed, r2.Status);
        Assert.Equal("many.txt is too large to compare (2,000,001 lines; the limit is 2,000,000 lines).", r2.Message);
    }

    [Fact]
    public void Ignore_space_option()
    {
        var edits = TextDiff.Lines(["a  b", "c"], [" a b ", "c"], ignoreSpace: true);
        Assert.True(TextDiff.Summarize(edits).Identical);
    }

    [Fact]
    public void Unified_output_has_headers_and_hunks()
    {
        string[] a = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "10"];
        string[] b = ["1", "2", "3", "4", "five", "6", "7", "8", "9", "10"];
        var u = TextDiff.Unified(a, b, TextDiff.Lines(a, b), "old.txt", "new.txt");
        Assert.Equal("--- old.txt\n+++ new.txt\n@@ -2,7 +2,7 @@\n 2\n 3\n 4\n-5\n+five\n 6\n 7\n 8\n", u);
    }

    [Fact]
    public void Html_escapes_file_content_and_marks_words()
    {
        string[] a = ["<script>alert(1)</script>", "same"];
        string[] b = ["<b>bold</b> & more", "same"];
        var html = TextDiff.Html(a, b, TextDiff.Lines(a, b), "a<x>.txt", "b.txt");
        Assert.DoesNotContain("<script>alert", html);
        Assert.DoesNotContain("<script", html);
        Assert.Contains("&lt;", html);
        Assert.DoesNotContain("<b>", html);
        Assert.Contains("a&lt;x&gt;.txt", html);
        Assert.Contains("default-src 'none'", html);
        var (wa, wb) = TextDiff.Words("the quick fox", "the slow fox");
        Assert.Equal("the <i>quick</i> fox", wa);
        Assert.Equal("the <i>slow</i> fox", wb);
    }

    [Fact]
    public void Exactly_two_files_rule_hides_and_refuses()
    {
        using var d = new TestDir();
        var one = Make.Item(d.File("1.txt", "a\n"), d.Path);
        var two = Make.Item(d.File("2.txt", "b\n"), d.Path);
        var three = Make.Item(d.File("3.txt", "c\n"), d.Path);
        Assert.Empty(A("text.compare").Targets([one]));
        Assert.Equal(2, A("text.compare").Targets([one, two]).Count);
        Assert.Empty(A("text.compare").Targets([one, two, three]));
        Assert.Empty(A("doc.compare").Targets([one, two])); // no document among them
        var ex = Assert.Throws<AggregateException>(() =>
            Automation.RunAsync(new Automation.RunRequest("text.compare", [one.Path, two.Path, three.Path], new Dictionary<string, string>(), null),
                Make.Settings(), null, CancellationToken.None).Wait());
        var ae = Assert.IsType<AutomationException>(ex.InnerException);
        Assert.Equal("not_applicable", ae.Code);
        Assert.Contains("exactly 2", ae.Message);
    }

    [Fact]
    public async Task Text_compare_writes_html_or_diff()
    {
        using var d = new TestDir();
        var a = Make.Item(d.File("old.txt", "one\ntwo\nthree\n"), d.Path);
        var b = Make.Item(d.File("new.txt", "one\n2\nthree\nfour\n"), d.Path);
        var r = await Run("text.compare", new Dictionary<string, string> { ["format"] = "html" }, a, b);
        Assert.Equal(JobStatus.Done, r.Status);
        Assert.Equal(Path.Combine(d.Path, "old vs new.html"), r.Outputs.Single());
        Assert.Equal("+2 −1 lines", r.Message);
        Assert.Contains("old.txt vs new.txt: +2 −1 lines", r.ClipboardText);

        var u = await Run("text.compare", new Dictionary<string, string> { ["format"] = "diff" }, a, b);
        Assert.EndsWith(".diff", u.Outputs.Single());
        Assert.Contains("-two\n+2\n", File.ReadAllText(u.Outputs[0]));

        var same = await Run("text.compare", Make.NoParams, a, Make.Item(d.File("copy.txt", "one\ntwo\nthree\n"), d.Path));
        Assert.Equal(JobStatus.Skipped, same.Status);
    }

    [Fact]
    public void Image_diff_finds_changed_region()
    {
        using var a = new Bitmap(40, 30);
        using var b = new Bitmap(40, 30);
        using (var g = Graphics.FromImage(a)) g.Clear(Color.SkyBlue);
        using (var g = Graphics.FromImage(b)) { g.Clear(Color.SkyBlue); g.FillRectangle(Brushes.Black, 10, 5, 6, 4); }
        b.SetPixel(0, 0, Color.FromArgb(255, Color.SkyBlue.R + 3, Color.SkyBlue.G, Color.SkyBlue.B)); // below tolerance
        var (r, diff) = ImageDiff.Compare(a, b, 16);
        using (diff)
        {
            Assert.Equal(24, r.Differing);
            Assert.Equal(1, r.Slight);
            Assert.Equal(new Rectangle(10, 5, 6, 4), r.Box);
            Assert.Equal(Color.FromArgb(255, 0xE5, 0x26, 0x2B), diff.GetPixel(12, 6));
            using var sheet = ImageDiff.Sheet(a, diff, b, r.Box, "a", "diff", "b");
            Assert.Equal(40 * 3 + 12 * 4, sheet.Width);
        }
        var (same, d2) = ImageDiff.Compare(a, a, 0);
        d2.Dispose();
        Assert.True(same.Identical);
    }

    [Fact]
    public void Transparent_pixels_match_whatever_color_they_store()
    {
        using var a = new Bitmap(10, 10, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var b = new Bitmap(10, 10, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        for (int y = 0; y < 10; y++)
            for (int x = 0; x < 10; x++)
            {
                a.SetPixel(x, y, Color.FromArgb(0, 0, 0, 0));
                b.SetPixel(x, y, Color.FromArgb(0, 255, 255, 255));
            }
        a.SetPixel(5, 5, Color.FromArgb(255, 255, 0, 0)); // visible in one only: still a difference
        var (r, diff) = ImageDiff.Compare(a, b, 0);
        diff.Dispose();
        Assert.Equal(1, r.Differing);
        Assert.Equal(new Rectangle(5, 5, 1, 1), r.Box);
    }

    [Fact]
    public async Task Image_compare_action()
    {
        using var d = new TestDir();
        var a = Make.Item(d.Png("a.png", 20, 20, Color.White), d.Path);
        var b = Make.Item(d.Png("b.png", 24, 20, Color.Black), d.Path);
        var r = await Run("image.compare", Make.NoParams, a, b);
        Assert.Equal(JobStatus.Done, r.Status);
        Assert.Equal(Path.Combine(d.Path, "a vs b.png"), r.Outputs.Single());
        Assert.Contains("100% of pixels differ", r.Message);
        Assert.Contains("sizes differ: 20×20 vs 24×20", r.Message);

        var same = await Run("image.compare", Make.NoParams, a, Make.Item(d.Png("c.png", 20, 20, Color.White), d.Path));
        Assert.Equal(JobStatus.Skipped, same.Status);
        Assert.Equal("Identical", same.Message);

        var near = Make.Item(d.Png("near.png", 20, 20, Color.FromArgb(250, 250, 250)), d.Path);
        var slight = await Run("image.compare", Make.NoParams, a, near);
        Assert.Equal(JobStatus.Skipped, slight.Status);
        Assert.Equal("No differences above tolerance 16 (400 pixels differ slightly)", slight.Message);
        var strict = await Run("image.compare", new Dictionary<string, string> { ["tolerance"] = "0" }, a, near);
        Assert.Equal(JobStatus.Done, strict.Status);
    }

    [Fact]
    public void Percent_text_never_rounds_a_change_to_zero()
    {
        Assert.Equal("<0.01%", new ImageDiff.Result(3, 10_000_000, null, new Size(1, 1), new Size(1, 1)).PercentText);
        Assert.Equal("12.5%", new ImageDiff.Result(1, 8, null, new Size(1, 1), new Size(1, 1)).PercentText);
        Assert.Equal("0%", new ImageDiff.Result(0, 8, null, new Size(1, 1), new Size(1, 1)).PercentText);
    }

    [Fact]
    public async Task Document_compare_needs_libreoffice()
    {
        using var d = new TestDir();
        var zip = new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0, 0, 0 };
        var x = d.File("x.docx", zip);
        var y = d.File("y.txt", "hello\n");
        var s = Make.Settings();
        s.OfficePath = Path.Combine(d.Path, "nope", "soffice.com");
        Assert.Equal(2, A("doc.compare").Targets([Make.Item(x, d.Path), Make.Item(y, d.Path)]).Count);
        if (OfficeLocator.Find(s) != null) return;
        var ex = await Assert.ThrowsAsync<AutomationException>(() =>
            Automation.RunAsync(new Automation.RunRequest("doc.compare", [x, y], new Dictionary<string, string>(), null), s, null, CancellationToken.None));
        Assert.Equal("libreoffice_missing", ex.Code);
    }
}
