using System.Text;
using System.Text.Json.Nodes;

namespace CtxDrop.Tests;

/// <summary>Documents (LibreOffice wiring), images to PDF, subtitles, JSON/CSV and text conversions.</summary>
public class DocumentTests
{
    static readonly List<DropAction> Actions = ActionRegistry.Create(Make.Settings());
    static DropAction A(string id) => Actions.Single(a => a.Id == id);

    static Task<JobResult> Run(string id, params InputItem[] items) =>
        new JobRunner(2).RunAsync(A(id), items, Make.NoParams, Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);

    static string Utf8(string path) => File.ReadAllText(path, Encoding.UTF8);

    // ── Detection and action lists ──────────────────────────────────────────────

    [Fact]
    public void Office_files_are_documents_with_the_right_actions()
    {
        using var d = new TestDir();
        var zip = new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0, 0, 0 };
        var docx = Make.Item(d.File("letter.docx", zip), d.Path);
        var xlsx = Make.Item(d.File("budget.xlsx", zip), d.Path);
        var pptx = Make.Item(d.File("deck.pptx", zip), d.Path);
        var pdf = Make.Item(d.File("scan.pdf", "%PDF-1.7\n"), d.Path);
        Assert.Equal((FileKind.Document, "word"), (docx.Kind, docx.Format));
        Assert.Equal((FileKind.Document, "sheet"), (xlsx.Kind, xlsx.Format));
        Assert.Equal((FileKind.Document, "slides"), (pptx.Kind, pptx.Format));
        Assert.Equal((FileKind.Document, "pdf"), (pdf.Kind, pdf.Format));

        string[] For(InputItem i) => [.. Actions.Where(a => a.Section == Sections.Document && a.Accepts(i)).Select(a => a.Id)];
        Assert.Equal(["doc.pdf", "doc.odt", "doc.rtf", "doc.txt", "doc.html", "doc.compare", "doc.print", "doc.layout.local", "doc.docx.md", "doc.epub", "doc.mobi"], For(docx));
        Assert.Equal(["doc.pdf", "doc.ods", "doc.csv", "doc.compare", "doc.print", "doc.layout.local"], For(xlsx));
        Assert.Equal(["doc.pdf", "doc.compare", "doc.odp", "doc.print", "doc.layout.local"], For(pptx));
        Assert.Equal(["doc.compare", "doc.pdf.merge", "doc.pdf.pages", "doc.print", "doc.pdf.annotations", "doc.pdf.formfields", "doc.pdf.ocr",
            "doc.pdf.delete", "doc.pdf.reorder", "doc.pdf.rotate", "doc.pdf.metadata", "doc.pdf.encrypt", "doc.pdf.decrypt", "doc.pdf.watermark.image", "doc.pdf.embedded", "doc.pdf.flatten",
            "doc.pdf.txt.native", "doc.pdf.html.native", "doc.pdf.docx.native", "doc.pdf.context.formvalues", "doc.layout.local", "doc.pdftotext", "doc.pdf.images", "doc.pdf.split", "doc.pdf.compress"], For(pdf));
        // The built-in document rows go through Office — except Merge PDFs (Poppler's
        // pdfunite), Extract pages (Ghostscript), Print (the shell print verb), OCR PDF
        // (Poppler renders the pages, Tesseract reads them), and the ebook rows
        // (Calibre; the cover needs no tool); descriptor rows (Pandoc, Poppler,
        // Ghostscript, Calibre) are external tools and do not use Office either.
        string[] office = ["doc.pdf", "doc.docx", "doc.odt", "doc.rtf", "doc.txt", "doc.html", "doc.xlsx", "doc.ods", "doc.csv", "doc.pptx", "doc.compare", "doc.odp"];
        Assert.Equal(office.Order(StringComparer.Ordinal), Actions.Where(a => a.NeedsOffice).Select(a => a.Id).Order(StringComparer.Ordinal));
        Assert.All(new[] { "doc.layout.local", "doc.pdf.delete", "doc.pdf.encrypt", "doc.pdf.flatten" }, id => Assert.False(A(id).NeedsOffice));
        Assert.DoesNotContain(Actions.Where(a => a.Section != Sections.Document), a => a.NeedsOffice);
    }

    [Fact]
    public void Csv_and_html_also_open_in_libreoffice()
    {
        using var d = new TestDir();
        var csv = Make.Item(d.File("t.csv", "a,b\n1,2\n"), d.Path);
        var html = Make.Item(d.File("page.html", "<html><body>hi</body></html>"), d.Path);
        Assert.True(A("doc.xlsx").Accepts(csv));
        Assert.True(A("text.csv2json").Accepts(csv));
        Assert.True(A("doc.pdf").Accepts(html));
        Assert.True(A("doc.docx").Accepts(html));
        Assert.False(A("doc.csv").Accepts(csv));
    }

    [Fact]
    public void Libreoffice_runs_headless_with_a_private_profile()
    {
        var args = Office.Args(@"C:\w\input.docx", @"C:\w\out", OfficeTarget.Pdf, @"C:\w\profile");
        Assert.Equal("-env:UserInstallation=file:///C:/w/profile/", args[0]);
        Assert.Contains("--headless", args);
        Assert.Equal(["--convert-to", "pdf", "--outdir", @"C:\w\out", @"C:\w\input.docx"], args.TakeLast(5));
        Assert.StartsWith("csv:", OfficeTarget.Csv.Filter);
        Assert.Contains(",76,", OfficeTarget.Csv.Filter); // UTF-8
    }

    [Fact]
    public async Task Missing_libreoffice_gives_a_stable_error_and_exit_code()
    {
        using var d = new TestDir();
        var doc = d.File("a.docx", new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0, 0, 0 });
        var s = Make.Settings();
        s.OfficePath = Path.Combine(d.Path, "nope", "soffice.com");
        if (OfficeLocator.Find(s) != null) return; // this machine has LibreOffice: nothing to assert
        var ex = await Assert.ThrowsAsync<AutomationException>(() =>
            Automation.RunAsync(new Automation.RunRequest("doc.pdf", [doc], new Dictionary<string, string>(), null), s, null, CancellationToken.None));
        Assert.Equal("libreoffice_missing", ex.Code);
        Assert.Equal(Automation.ExitNeedsOffice, ex.ExitCode);
        Assert.Contains("winget install TheDocumentFoundation.LibreOffice", ex.Message);
    }

    [Fact]
    public void Configured_libreoffice_folder_is_found()
    {
        using var d = new TestDir();
        var exe = d.File(Path.Combine("LO", "program", "soffice.com"), "x");
        Assert.Equal(exe, OfficeLocator.Find(new Settings { OfficePath = Path.Combine(d.Path, "LO", "program") }));
        Assert.Equal(exe, OfficeLocator.Find(new Settings { OfficePath = exe }));
    }

    // ── Images to PDF ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Images_combine_into_one_pdf_with_a_page_each()
    {
        using var d = new TestDir();
        var a = Make.Item(d.Png("a.png", 96, 48), d.Path);
        var b = Make.Item(d.Png("b.png", 30, 60, Color.Orange), d.Path);
        var r = await Run("image.pdf", a, b);
        Assert.Equal(JobStatus.Done, r.Status);
        Assert.Equal(Path.Combine(d.Path, "a_combined.pdf"), r.Outputs.Single());
        Assert.Equal("Combine 2 images into one PDF", A("image.pdf").TitleFor(2));

        var bytes = File.ReadAllBytes(r.Outputs[0]);
        var text = Encoding.Latin1.GetString(bytes);
        Assert.StartsWith("%PDF-1.4", text);
        Assert.EndsWith("%%EOF\n", text);
        Assert.Contains("/Count 2", text);
        Assert.Equal(2, CountOf(text, "/Subtype /Image"));
        Assert.Contains("/MediaBox [0 0 ", text);

        // Page size follows the image DPI: 96 px at 96 dpi = 1 inch = 72 pt; unknown DPI counts as 96.
        using var ms = new MemoryStream();
        PdfWriter.Write(ms, [new PdfWriter.Page([0xFF, 0xD8, 0xFF, 0xD9], 96, 48, 96, 0)]);
        Assert.Contains("/MediaBox [0 0 72 36]", Encoding.Latin1.GetString(ms.ToArray()));

        // Every xref entry points at its "n 0 obj" header.
        int start = int.Parse(text[(text.LastIndexOf("startxref\n", StringComparison.Ordinal) + 10)..].Split('\n')[0]);
        var lines = text[start..].Split('\n');
        Assert.Equal("xref", lines[0]);
        int count = int.Parse(lines[1].Split(' ')[1]);
        for (int i = 1; i < count; i++)
        {
            long off = long.Parse(lines[2 + i][..10]);
            Assert.StartsWith($"{i} 0 obj", text[(int)off..]);
        }
    }

    [Fact]
    public async Task One_image_to_pdf_is_named_after_it()
    {
        using var d = new TestDir();
        var r = await Run("image.pdf", Make.Item(d.Png("photo.png", 20, 20), d.Path));
        Assert.Equal(Path.Combine(d.Path, "photo.pdf"), r.Outputs.Single());
    }

    static int CountOf(string s, string what)
    {
        int n = 0;
        for (int i = s.IndexOf(what, StringComparison.Ordinal); i >= 0; i = s.IndexOf(what, i + 1, StringComparison.Ordinal)) n++;
        return n;
    }

    // ── Subtitles ────────────────────────────────────────────────────────────────

    const string Srt = "1\r\n00:00:01,000 --> 00:00:02,500\r\nHello\r\n\r\n2\r\n00:01:02,03 --> 00:01:04,000\r\nTwo\r\nlines\r\n";

    [Fact]
    public void Srt_and_vtt_convert_both_ways()
    {
        var vtt = Subtitles.SrtToVtt(Srt);
        Assert.Equal("WEBVTT\n\n00:00:01.000 --> 00:00:02.500\nHello\n\n00:01:02.030 --> 00:01:04.000\nTwo\nlines\n\n", vtt);
        Assert.Equal("1\n00:00:01,000 --> 00:00:02,500\nHello\n\n2\n00:01:02,030 --> 00:01:04,000\nTwo\nlines\n\n", Subtitles.VttToSrt(vtt));

        var web = "WEBVTT - title\n\nNOTE a comment\n\nSTYLE\n::cue { color: red }\n\nintro\n01:02.500 --> 01:03.000 align:start\n<v Bob>Hi <c.loud>there</c></v>\n";
        Assert.Equal("1\n00:01:02,500 --> 00:01:03,000\nHi there\n\n", Subtitles.VttToSrt(web));
    }

    [Fact]
    public async Task Srt_file_becomes_vtt_beside_it()
    {
        using var d = new TestDir();
        var srt = Make.Item(d.File("movie.srt", Srt), d.Path);
        Assert.False(A("text.srt").Accepts(srt));
        var r = await Run("text.vtt", srt);
        Assert.Equal(Path.Combine(d.Path, "movie.vtt"), r.Outputs.Single());
        Assert.StartsWith("WEBVTT", Utf8(r.Outputs[0]));
    }

    // ── JSON and CSV ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Json_formats_and_minifies_and_rejects_bad_json()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("data.json", "{\"a\":[1,2],/*c*/\"é\":\"x\",}"), d.Path);
        var pretty = await Run("text.json.pretty", item);
        Assert.Equal(Path.Combine(d.Path, "data_pretty.json"), pretty.Outputs.Single());
        Assert.Contains("\n  \"a\": [", Utf8(pretty.Outputs[0]));
        Assert.Contains("\"é\"", Utf8(pretty.Outputs[0]));

        var min = await Run("text.json.min", item);
        Assert.Equal(Path.Combine(d.Path, "data.min.json"), min.Outputs.Single());
        Assert.Equal("{\"a\":[1,2],\"é\":\"x\"}", Utf8(min.Outputs[0]));

        var bad = await Run("text.json.min", Make.Item(d.File("bad.json", "{oops"), d.Path));
        Assert.Equal(JobStatus.Failed, bad.Status);
        Assert.StartsWith("Not valid JSON", bad.Message);
    }

    [Fact]
    public void Csv_parses_quotes_newlines_and_guesses_the_delimiter()
    {
        var rows = DataOps.ParseCsv("a,\"b,c\",\"say \"\"hi\"\"\"\r\n1,\"two\nlines\",3\n,,\n", ',');
        Assert.Equal(["a", "b,c", "say \"hi\""], rows[0]);
        Assert.Equal(["1", "two\nlines", "3"], rows[1]);
        Assert.Equal(["", "", ""], rows[2]);
        Assert.Equal(';', DataOps.GuessDelimiter("name;age;city\nA;1;B"));
        Assert.Equal('\t', DataOps.GuessDelimiter("name\tage\nA\t1"));
    }

    [Fact]
    public void Csv_and_json_round_trip()
    {
        var json = DataOps.CsvToJson("\uFEFFname,age,name\nAda,36,x\nBob,,y,extra\n");
        var arr = JsonNode.Parse(json)!.AsArray();
        Assert.Equal("Ada", (string?)arr[0]!["name"]);
        Assert.Equal("x", (string?)arr[0]!["name_2"]);
        Assert.Equal("36", (string?)arr[0]!["age"]);
        Assert.Equal("extra", (string?)arr[1]!["column4"]);

        var csv = DataOps.JsonToCsv("[{\"a\":1,\"b\":\"x, y\"},{\"a\":true,\"c\":{\"n\":null}}]");
        Assert.Equal("a,b,c\r\n1,\"x, y\",\r\ntrue,,\"{\"\"n\"\":null}\"\r\n", csv);
        Assert.Equal("id\r\n7\r\n", DataOps.JsonToCsv("{\"rows\":[{\"id\":7}]}"));
        Assert.Throws<ToolException>(() => DataOps.JsonToCsv("[1,2]"));
    }

    // ── Encodings and line endings ───────────────────────────────────────────────

    [Fact]
    public async Task Utf16_and_legacy_text_become_utf8_and_utf8_is_skipped()
    {
        using var d = new TestDir();
        var u16 = Make.Item(d.File("u16.txt", [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("Grüße")]), d.Path);
        var r = await Run("text.utf8", u16);
        Assert.Equal(Path.Combine(d.Path, "u16_utf8.txt"), r.Outputs.Single());
        Assert.Equal(Encoding.UTF8.GetBytes("Grüße"), File.ReadAllBytes(r.Outputs[0]));
        Assert.Equal("Was UTF-16 LE", r.Message);

        var plain = Make.Item(d.File("plain.txt", "already fine é"), d.Path);
        Assert.Equal(JobStatus.Skipped, (await Run("text.utf8", plain)).Status);

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var legacy = TextOps.Decode([0x63, 0x61, 0x66, 0xE9]); // "café" in Windows-1252
        Assert.NotEqual("UTF-8", legacy.Encoding);
    }

    [Fact]
    public async Task Line_endings_convert_and_keep_a_bom()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("w.txt", [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("a\r\nb\r\n")]), d.Path);
        var r = await Run("text.lf", item);
        Assert.Equal(Path.Combine(d.Path, "w_lf.txt"), r.Outputs.Single());
        Assert.Equal([0xEF, 0xBB, 0xBF, (byte)'a', 10, (byte)'b', 10], File.ReadAllBytes(r.Outputs[0]));
        Assert.Equal(JobStatus.Skipped, (await Run("text.crlf", item)).Status);
        Assert.Equal("mixed", TextOps.Describe("a\nb\r\n"));
    }
}
