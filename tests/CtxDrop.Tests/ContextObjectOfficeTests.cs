using System.IO.Compression;
using System.Text;
using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

public class ContextObjectOfficeTests
{
    const string Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    const string RNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    static string Pack(string dir, string name, params (string Path, string Xml)[] parts)
    {
        var path = Path.Combine(dir, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (p, xml) in parts)
        {
            using var w = new StreamWriter(zip.CreateEntry(p).Open(), new UTF8Encoding(false));
            w.Write(xml);
        }
        return path;
    }

    static InputItem Item(string path)
    {
        var i = new InputItem { Path = path, BaseDir = Path.GetDirectoryName(path)!, Size = new FileInfo(path).Length };
        Detector.Classify(i);
        return i;
    }

    static string Rels(params (string Id, string Type, string Target)[] rels) =>
        $"""<Relationships xmlns="{Rel}">""" + string.Concat(rels.Select(r => $"""<Relationship Id="{r.Id}" Type="{r.Type}" Target="{r.Target}"/>""")) + "</Relationships>";

    static string Shape(string? ph, params string[] paras) =>
        $"""<p:sp><p:nvSpPr><p:nvPr>{(ph is null ? "" : $"<p:ph type=\"{ph}\"/>")}</p:nvPr></p:nvSpPr><p:txBody>"""
        + string.Concat(paras.Select(t => $"<a:p><a:r><a:t>{t}</a:t></a:r></a:p>")) + "</p:txBody></p:sp>";

    static string Slide(string body) =>
        """<p:sld xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"><p:cSld><p:spTree>"""
        + body + "</p:spTree></p:cSld></p:sld>";

    [Fact]
    public async Task Slides_come_in_presentation_order_with_titles_text_tables_and_notes()
    {
        using var dir = new TestDir();
        var table = """<p:graphicFrame><a:graphic><a:graphicData><a:tbl><a:tr><a:tc><a:txBody><a:p><a:r><a:t>Q</a:t></a:r></a:p></a:txBody></a:tc><a:tc><a:txBody><a:p><a:r><a:t>Sales</a:t></a:r></a:p></a:txBody></a:tc></a:tr></a:tbl></a:graphicData></a:graphic></p:graphicFrame>""";
        var path = Pack(dir.Path, "deck.pptx",
            ("[Content_Types].xml", """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"/>"""),
            ("ppt/presentation.xml", $"""<p:presentation xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" xmlns:r="{RNs}"><p:sldIdLst><p:sldId id="256" r:id="rId2"/><p:sldId id="257" r:id="rId1"/></p:sldIdLst></p:presentation>"""),
            ("ppt/_rels/presentation.xml.rels", Rels(("rId1", RNs + "/slide", "slides/slide1.xml"), ("rId2", RNs + "/slide", "slides/slide2.xml"))),
            ("ppt/slides/slide1.xml", Slide(Shape("title", "Second") + Shape(null, "Point A", "Point B") + table + Shape("sldNum", "2"))),
            ("ppt/slides/slide2.xml", Slide(Shape("ctrTitle", "Opening"))),
            ("ppt/slides/_rels/slide2.xml.rels", Rels(("rId9", RNs + "/notesSlide", "../notesSlides/notesSlide1.xml"))),
            ("ppt/notesSlides/notesSlide1.xml", Slide(Shape("sldImg") + Shape("body", "Say hello"))));

        var item = Item(path);
        Assert.True(ContextObjects.Supports(item));
        var o = await ContextObjects.ExtractAsync(item, new Settings(), CancellationToken.None);

        Assert.Equal("pptx", o.Extractor);
        Assert.Equal(["heading:Opening:slide 1", "notes:Say hello:slide 1", "heading:Second:slide 2",
                      "paragraph:Point A\nPoint B:slide 2", "table:Q | Sales:slide 2, table row 1"],
            o.Chunks.Select(c => $"{c.Type}:{c.Text}:{ContextObjects.Cite(c.Loc)}"));
    }

    [Fact]
    public async Task Sheets_give_cell_ranges_shared_strings_and_a_note_about_numbers()
    {
        using var dir = new TestDir();
        const string S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var rows = string.Concat(Enumerable.Range(2, 60).Select(r => $"""<row r="{r}"><c r="B{r}" t="s"><v>1</v></c><c r="D{r}"><v>{r * 10}</v></c></row>"""));
        var path = Pack(dir.Path, "book.xlsx",
            ("[Content_Types].xml", """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"/>"""),
            ("xl/workbook.xml", $"""<workbook xmlns="{S}" xmlns:r="{RNs}"><sheets><sheet name="Totals" sheetId="1" r:id="rId1"/><sheet name="Empty" sheetId="2" r:id="rId2"/></sheets></workbook>"""),
            ("xl/_rels/workbook.xml.rels", Rels(("rId1", RNs + "/worksheet", "worksheets/sheet1.xml"), ("rId2", RNs + "/worksheet", "/xl/worksheets/sheet2.xml"),
                ("rId3", RNs + "/sharedStrings", "sharedStrings.xml"))),
            ("xl/sharedStrings.xml", $"""<sst xmlns="{S}"><si><t>Name</t></si><si><r><t>Wid</t></r><r><t>get</t></r><rPh><t>x</t></rPh></si></sst>"""),
            ("xl/worksheets/sheet1.xml", $"""<worksheet xmlns="{S}"><sheetData><row r="1"><c r="B1" t="s"><v>0</v></c><c r="C1" t="inlineStr"><is><t>Note</t></is></c><c r="D1" t="b"><v>1</v></c></row>{rows}</sheetData></worksheet>"""),
            ("xl/worksheets/sheet2.xml", $"""<worksheet xmlns="{S}"><sheetData/></worksheet>"""));

        var o = await ContextObjects.ExtractAsync(Item(path), new Settings(), CancellationToken.None);

        Assert.Equal("xlsx", o.Extractor);
        Assert.Equal(["Totals!B1:D50", "Totals!B51:D61"], o.Chunks.Select(c => ContextObjects.Cite(c.Loc)));
        Assert.StartsWith("Name | Note | TRUE\nWidget |  | 20\n", o.Chunks[0].Text);
        Assert.Single(o.Notes);
    }

    [Theory]
    [InlineData("A1", 1)]
    [InlineData("z9", 26)]
    [InlineData("AA10", 27)]
    [InlineData("XFD1", 16384)]
    [InlineData("12", null)]
    public void Reads_cell_columns(string cell, int? col)
    {
        Assert.Equal(col, ContextObjects.CellColumn(cell));
        if (col is { } c) Assert.Equal(cell.TrimEnd("0123456789".ToCharArray()).ToUpperInvariant(), ContextObjects.ColumnName(c));
    }

    [Theory]
    [InlineData("ppt", "slides/slide1.xml", "ppt/slides/slide1.xml")]
    [InlineData("ppt/slides", "../notesSlides/n.xml", "ppt/notesSlides/n.xml")]
    [InlineData("xl", "/xl/worksheets/s.xml", "xl/worksheets/s.xml")]
    [InlineData("a", "../../../b.xml", "b.xml")]
    public void Resolves_part_targets(string baseDir, string target, string expected) =>
        Assert.Equal(expected, ContextObjects.ResolvePart(baseDir, target));

    [Fact]
    public void Pdf_pages_drop_running_headers_and_footers_and_name_empty_pages()
    {
        var pages = Enumerable.Range(1, 4).Select(p => p == 3
            ? "\n\n"
            : $"ACME Report\n\nFirst paragraph of page {p}\ngoes on here.\n\nSecond one.\n\nPage {p} of 4\n");
        var chunks = new List<ContextChunk>();
        var notes = new List<string>();
        ContextObjects.PdfPages(string.Join("\f", pages) + "\f", chunks, notes);

        Assert.Equal(9 - 3, chunks.Count);   // 2 paragraphs on each of pages 1, 2 and 4
        Assert.DoesNotContain(chunks, c => c.Text.Contains("ACME") || c.Text.StartsWith("Page "));
        Assert.Equal("First paragraph of page 4 goes on here.", chunks[4].Text);
        Assert.Equal("page 4", ContextObjects.Cite(chunks[4].Loc));
        Assert.Contains("Removed 6 repeated header or footer lines.", notes);
        Assert.Contains(notes, n => n.StartsWith("Page 3 has no text layer"));
    }

    [Fact]
    public void Pdf_paragraphs_split_without_blank_lines()
    {
        var chunks = new List<ContextChunk>();
        var body = "The first printed line of a long paragraph that goes on and\nthe second printed line of the same paragraph ends here.\nSecond paragraph, one line only.\n";
        ContextObjects.PdfPages("Plan\n" + body + "\f", chunks, []);
        Assert.Equal(["Plan",
                      "The first printed line of a long paragraph that goes on and the second printed line of the same paragraph ends here.",
                      "Second paragraph, one line only."], chunks.Select(c => c.Text));
    }

    [Fact]
    public void Two_pdf_pages_keep_their_first_lines()
    {
        var chunks = new List<ContextChunk>();
        ContextObjects.PdfPages("Title\n\nBody one\fTitle\n\nBody two\f", chunks, []);
        Assert.Equal(4, chunks.Count);   // fewer than 3 pages: nothing counts as a running header
    }

    [Fact]
    public async Task A_pdf_without_poppler_says_what_is_missing()
    {
        using var dir = new TestDir();
        var pdf = Path.Combine(dir.Path, "a.pdf");
        File.WriteAllText(pdf, "%PDF-1.4\n%%EOF\n");
        var item = Item(pdf);
        Assert.True(ContextObjects.Supports(item));
        if (ToolResolver.Resolve(Capability.Poppler, new Settings()) is not null) return;   // Poppler is installed here
        var ex = await Assert.ThrowsAsync<ToolException>(() => ContextObjects.ExtractAsync(item, new Settings(), CancellationToken.None));
        Assert.Contains("Poppler", ex.Message);
    }

    [Fact]
    public async Task A_word_tab_right_after_text_is_kept()
    {
        using var dir = new TestDir();
        var path = Pack(dir.Path, "t.docx", ("word/document.xml",
            """<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>a</w:t><w:tab/><w:t>b</w:t></w:r></w:p></w:body></w:document>"""));
        var o = await ContextObjects.ExtractAsync(Item(path), new Settings(), CancellationToken.None);
        Assert.Equal("a\tb", Assert.Single(o.Chunks).Text);
    }
}
