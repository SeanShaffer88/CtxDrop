using System.Drawing;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using CtxDrop.UI;

namespace CtxDrop.Tests;

/// <summary>Text tools, checksums, reports, archives, PE details, pixel ops, themes and snapping.</summary>
public class ToolsTests
{
    static readonly List<DropAction> Actions = ActionRegistry.Create(Make.Settings());
    static DropAction A(string id) => Actions.Single(a => a.Id == id);

    static Task<JobResult> Run(string id, IReadOnlyDictionary<string, string> ps, params InputItem[] items) =>
        new JobRunner(2).RunAsync(A(id), items, ps, Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);

    static Dictionary<string, string> P(string k, string v) => new() { [k] = v };

    // ── Text ───────────────────────────────────────────────────────────────────

    [Fact]
    public void Line_operations_keep_newline_style_and_trailing_newline()
    {
        const string t = "b\r\nA\r\n\r\nb\r\n  c  \r\n";
        Assert.Equal("\r\nA\r\nb\r\nb\r\n", TextTools.Lines("b\r\nA\r\n\r\nb\r\n", "sort"));
        Assert.Equal("b\r\nA\r\n\r\n  c  \r\n", TextTools.Lines(t, "dedupe"));
        Assert.Equal("b\r\nA\r\nb\r\n  c  \r\n", TextTools.Lines(t, "noblank"));
        Assert.Equal("b\r\nA\r\n\r\nb\r\nc\r\n", TextTools.Lines(t, "trim"));
        Assert.Equal("1. x\n2. y", TextTools.Lines("x\ny", "number"));
        Assert.Equal("c\nb\na", TextTools.Lines("a\nb\nc", "reverse"));
        Assert.Equal("file2\nfile10", TextTools.Lines("file10\nfile2", "sort")); // natural order
        var shuffled = TextTools.Lines("1\n2\n3\n4\n5", "shuffle", new Random(1));
        Assert.Equal(["1", "2", "3", "4", "5"], shuffled.Split('\n').Order());
        Assert.Throws<ArgumentException>(() => TextTools.Lines("x", "bogus"));
    }

    [Theory]
    [InlineData("camel", "helloWorldFooBar")]
    [InlineData("pascal", "HelloWorldFooBar")]
    [InlineData("snake", "hello_world_foo_bar")]
    [InlineData("kebab", "hello-world-foo-bar")]
    public void Identifier_cases_split_words(string op, string expected) =>
        Assert.Equal(expected, TextTools.Case("hello world-fooBar", op));

    [Fact]
    public void Sentence_and_title_case()
    {
        Assert.Equal("Hello there. How are you?", TextTools.Case("HELLO THERE. how ARE you?", "sentence"));
        Assert.Equal("ABC", TextTools.Case("abc", "upper"));
    }

    [Fact]
    public void Extract_finds_unique_items_in_order()
    {
        const string t = "Mail a@b.com or x.y+z@mail.example.org. Again a@b.com. Site https://ex.com/p?q=1, ftp://f.org.\n" +
                         "IPs 10.0.0.1 and 999.1.1.1 and ::1 and fe80::1%x 2001:db8::ff. Version 1.2.3.4.5 n=-42 and 3.14";
        Assert.Equal(["a@b.com", "x.y+z@mail.example.org"], TextTools.Extract(t, "emails"));
        Assert.Equal(["https://ex.com/p?q=1", "ftp://f.org"], TextTools.Extract(t, "urls"));
        var ips = TextTools.Extract(t, "ips");
        Assert.Contains("10.0.0.1", ips);
        Assert.Contains("2001:db8::ff", ips);
        Assert.DoesNotContain("999.1.1.1", ips);
        Assert.Contains("-42", TextTools.Extract(t, "numbers"));
        Assert.Contains("3.14", TextTools.Extract(t, "numbers"));
    }

    [Fact]
    public void Strip_html_keeps_blocks_and_drops_scripts()
    {
        var text = TextTools.StripHtml("<html><head><style>p{}</style><script>alert(1)</script></head><body><h1>Title</h1><p>One &amp; two</p><p>Three<br>Four</p><!-- x --></body></html>");
        Assert.Equal("Title\nOne & two\nThree\nFour\n", text);
    }

    [Fact]
    public void Count_words_lines_and_characters()
    {
        var s = TextTools.Count("Hello world\nsecond line here\n");
        Assert.Equal(new TextTools.Stats(2, 5, 29, 24), s);
        Assert.Equal(0, TextTools.Count("").Lines);
    }

    [Fact]
    public void Codecs_round_trip()
    {
        var bytes = Encoding.UTF8.GetBytes("Grüße & 100%");
        foreach (var (enc, dec) in new[] { ("base64", "base64-decode"), ("hex", "hex-decode"), ("url", "url-decode") })
            Assert.Equal(bytes, TextTools.Codec(TextTools.Codec(bytes, enc), dec));
        Assert.Equal("Gr%C3%BC%C3%9Fe%20%26%20100%25", Encoding.ASCII.GetString(TextTools.Codec(bytes, "url")));
        Assert.Throws<FormatException>(() => TextTools.Codec("not base64!"u8.ToArray(), "base64-decode"));
        Assert.True(TextTools.LooksLikeText("plain\r\n"u8.ToArray()));
        Assert.False(TextTools.LooksLikeText([0, 1, 2, 0xFF]));
    }

    [Fact]
    public async Task Text_actions_write_beside_the_file()
    {
        using var d = new TestDir();
        var f = Make.Item(d.File("list.txt", "pear\napple\npear\n"), d.Path);
        var r = await Run("text.lines", P("lines", "dedupe"), f);
        Assert.Equal(JobStatus.Done, r.Status);
        Assert.Equal(Path.Combine(d.Path, "list_dedupe.txt"), r.Outputs.Single());
        Assert.Equal("pear\napple\n", File.ReadAllText(r.Outputs[0]));

        var same = Make.Item(d.File("sorted.txt", "a\nb\n"), d.Path);
        Assert.Equal(JobStatus.Skipped, (await Run("text.lines", P("lines", "sort"), same)).Status);

        var none = await Run("text.extract", P("extract", "emails"), f);
        Assert.Equal(JobStatus.Skipped, none.Status);

        var stats = await Run("text.stats", Make.NoParams, f);
        Assert.StartsWith("list.txt: 3 lines, 3 words", stats.ClipboardText);

        var bin = Make.Item(d.File("blob.bin", new byte[] { 0, 1, 2, 255 }), d.Path);
        var b64 = await Run("file.encode", P("codec", "base64"), bin);
        Assert.Equal("AAEC/w==", File.ReadAllText(b64.Outputs.Single()));
        var back = await Run("file.encode", P("codec", "base64-decode"), Make.Item(b64.Outputs[0], d.Path));
        Assert.EndsWith(".bin", back.Outputs.Single());
        Assert.Equal(new byte[] { 0, 1, 2, 255 }, File.ReadAllBytes(back.Outputs[0]));
    }

    // ── Checksums, reports, duplicates ─────────────────────────────────────────

    [Theory]
    [InlineData("md5", "5d41402abc4b2a76b9719d911017c592")]
    [InlineData("sha1", "aaf4c61ddcc5e8a2dabede0f3b482cd9aea9434d")]
    [InlineData("sha256", "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824")]
    [InlineData("crc32", "3610a686")]
    public async Task Checksums_match_known_values(string algo, string expected)
    {
        using var d = new TestDir();
        var f = Make.Item(d.File("h.txt", "hello"), d.Path);
        var r = await Run("file.checksum", P("algo", algo), f);
        Assert.Equal(expected, r.ClipboardText);
    }

    [Fact]
    public async Task Manifest_report_and_duplicates()
    {
        using var d = new TestDir();
        var sub = Path.Combine(d.Path, "pics");
        Directory.CreateDirectory(sub);
        var a = Make.Item(d.File(@"pics\a.png", "same bytes"), d.Path);
        var b = Make.Item(d.File(@"pics\b.png", "same bytes"), d.Path);
        var c = Make.Item(d.File(@"pics\c.txt", "different!"), d.Path);

        var m = await Run("file.manifest", Make.NoParams, a, b, c);
        var lines = File.ReadAllLines(m.Outputs.Single());
        Assert.Equal(Path.Combine(d.Path, "pics.sha256"), m.Outputs[0]);
        Assert.Equal(3, lines.Length);
        Assert.EndsWith(" *pics/a.png", lines[0]);

        var rep = await Run("file.report", Make.NoParams, a, b, c);
        var text = File.ReadAllText(rep.Outputs.Single());
        Assert.Contains("3 files", text);
        Assert.Contains(".png", text);

        var dup = await Run("file.dupes", Make.NoParams, a, b, c);
        var dtext = File.ReadAllText(dup.Outputs.Single());
        Assert.Contains("1 sets", dtext);
        Assert.Contains(@"pics\a.png", dtext);
        Assert.DoesNotContain("c.txt", dtext);
        Assert.Equal(JobStatus.Skipped, (await Run("file.dupes", Make.NoParams, a, c)).Status);
    }

    // ── Archives ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task Tar_gz_round_trips_and_blocks_traversal()
    {
        using var d = new TestDir();
        var x = Make.Item(d.File("x.txt", "xx"), d.Path);
        var y = Make.Item(d.File("y.txt", "yyy"), d.Path);
        var r = await Run("file.targz", Make.NoParams, x, y);
        var tgz = r.Outputs.Single();
        Assert.EndsWith(".tar.gz", tgz);

        var item = Make.Item(tgz, d.Path);
        Assert.Equal("gzip", item.Format);
        var ex = await Run("archive.extracttar", Make.NoParams, item);
        Assert.Equal(JobStatus.Done, ex.Status);
        Assert.Equal("yyy", File.ReadAllText(Path.Combine(ex.Outputs.Single(), "y.txt")));

        var evil = Path.Combine(d.Path, "evil.tar");
        await using (var fs = File.Create(evil))
        await using (var w = new TarWriter(fs, TarEntryFormat.Pax))
        {
            var e = new PaxTarEntry(TarEntryType.RegularFile, "../escape.txt") { DataStream = new MemoryStream("x"u8.ToArray()) };
            await w.WriteEntryAsync(e);
        }
        var bad = await Run("archive.extracttar", Make.NoParams, Make.Item(evil, d.Path));
        Assert.Equal(JobStatus.Failed, bad.Status);
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(d.Path)!, "escape.txt")));
    }

    [Fact]
    public async Task Zip_contents_listing()
    {
        using var d = new TestDir();
        var zipPath = Path.Combine(d.Path, "z.zip");
        using (var z = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            using (var s = z.CreateEntry("dir/one.txt").Open()) s.Write("1"u8);
            z.CreateEntry("dir/");
        }
        var r = await Run("archive.list", Make.NoParams, Make.Item(zipPath, d.Path));
        Assert.Contains("dir/one.txt", r.ClipboardText);
        Assert.Equal("1 file, 1 B unpacked", r.Message);
    }

    // ── PE ─────────────────────────────────────────────────────────────────────

    [Fact]
    public void Pe_header_of_a_real_dll()
    {
        var path = typeof(object).Assembly.Location; // System.Private.CoreLib.dll
        var bytes = File.ReadAllBytes(path).AsSpan(0, 8192);
        var pe = FileTools.ReadPe(bytes);
        Assert.NotNull(pe);
        Assert.True(pe.IsDll);
        Assert.True(pe.DotNet);
        Assert.Null(FileTools.ReadPe("MZ not really"u8));
        Assert.Contains("DLL", FileTools.DescribePe(pe, null, "x.dll"));
    }

    // ── Pixels ─────────────────────────────────────────────────────────────────

    [Fact]
    public void Pixel_ops()
    {
        using var src = new Bitmap(10, 6);
        using (var g = Graphics.FromImage(src))
        {
            g.Clear(Color.White);
            g.FillRectangle(Brushes.Red, 3, 2, 4, 2);
        }
        Assert.Equal(new Rectangle(3, 2, 4, 2), PixelOps.ContentBounds(src));
        using var gray = PixelOps.Grayscale(src);
        var p = gray.GetPixel(4, 2);
        Assert.Equal(p.R, p.G);
        Assert.Equal(p.G, p.B);
        using var inv = PixelOps.Invert(src);
        Assert.Equal(Color.FromArgb(255, 0, 255, 255), inv.GetPixel(4, 2));
        using var sq = PixelOps.PadSquare(src, Color.Transparent);
        Assert.Equal(new Size(10, 10), sq.Size);
        using var row = PixelOps.Combine([src, src], "row", Color.White);
        Assert.Equal(new Size(20, 6), row.Size);
        using var col = PixelOps.Combine([src, src], "column", Color.White);
        Assert.Equal(new Size(10, 12), col.Size);
        using var grid = PixelOps.Combine([src, src, src], "grid", Color.White, gap: 2, cell: 50);
        Assert.Equal(new Size(102, 102), grid.Size);
        using var plain = new Bitmap(4, 4);
        Assert.Null(PixelOps.ContentBounds(plain));
    }

    // ── Window bits ────────────────────────────────────────────────────────────

    [Fact]
    public void Snap_pulls_to_edges_only_when_close()
    {
        var area = new Rectangle(0, 0, 1920, 1040);
        var size = new Size(92, 92);
        var g = Placement.Gaps.All(8);
        Assert.Equal(new Point(8, 8), Placement.Snap(new Point(10, 12), size, area, 16, g));
        Assert.Equal(new Point(1920 - 92 - 8, 1040 - 92 - 8), Placement.Snap(new Point(1820, 940), size, area, 16, g));
        Assert.Equal(new Point(500, 400), Placement.Snap(new Point(500, 400), size, area, 16, g));

        // Taskbar at the bottom: a 48 px gap there, 8 elsewhere; dragging into the gap snaps back out of it.
        var bottomBar = Placement.GapsFor(new Rectangle(0, 0, 1920, 1080), area, 8, 48);
        Assert.Equal(new Placement.Gaps(8, 8, 8, 48), bottomBar);
        Assert.Equal(new Point(1920 - 92 - 8, 1040 - 92 - 48), Placement.Snap(new Point(1825, 945), size, area, 16, bottomBar));
        Assert.Equal(new Point(700, 1040 - 92 - 48), Placement.Snap(new Point(700, 920), size, area, 16, bottomBar));
        // Taskbar on the left.
        Assert.Equal(new Placement.Gaps(48, 8, 8, 8), Placement.GapsFor(new Rectangle(0, 0, 1920, 1080), new Rectangle(60, 0, 1860, 1080), 8, 48));
    }

    [Fact]
    public void Every_theme_has_a_palette_and_unknown_falls_back()
    {
        foreach (var (id, _) in Theme.Names) Assert.NotNull(Theme.For(id));
        try
        {
            Theme.Apply("neon");
            Assert.Equal("neon", Theme.Current);
            Assert.True(Theme.Dark);
            Theme.Apply("nonsense");
            Assert.Equal("system", Theme.Current);
        }
        finally { Theme.Apply("system"); }
    }

    [Fact]
    public void Custom_accent_overrides_every_palette_until_cleared()
    {
        try
        {
            Theme.Apply("neon");
            var paletteAccent = Theme.Accent;
            Theme.SetAccentOverride("#123456");
            var custom = Color.FromArgb(0x12, 0x34, 0x56);
            // The applied surface, an unapplied palette, and the tile's graphite all take it.
            Assert.Equal(custom, Theme.Accent);
            Assert.Equal(custom, Theme.AccentFor(Theme.For("light")));
            Assert.Equal(custom, Theme.AccentFor(Theme.Graphite));
            // A theme change does not clear the override.
            Theme.Apply("dark");
            Assert.Equal(custom, Theme.Accent);
            // Clearing it restores each palette's own accent.
            Theme.SetAccentOverride("");
            Theme.Apply("neon");
            Assert.Equal(paletteAccent, Theme.Accent);
            Assert.Equal(paletteAccent, Theme.AccentFor(Theme.For("neon")));
        }
        finally { Theme.SetAccentOverride(null); Theme.Apply("system"); }
    }

    [Fact]
    public void Settings_normalize_new_fields()
    {
        var s = new Settings { Theme = "  NEON ", PinnedActions = ["a", "a", " "], HiddenActions = null! };
        s.DropTarget.Opacity = 5;
        s.Normalize();
        Assert.Equal("neon", s.Theme);
        Assert.Equal(["a"], s.PinnedActions);
        Assert.Empty(s.HiddenActions);
        Assert.Equal(25, s.DropTarget.Opacity);
    }
}
