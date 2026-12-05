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
