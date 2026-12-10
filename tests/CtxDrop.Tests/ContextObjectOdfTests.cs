using System.IO.Compression;
using System.Text;
using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

/// <summary>OpenDocument extractors, and Word comments and tracked changes.</summary>
public class ContextObjectOdfTests
{
    const string OdfNs = """xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0" xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0" xmlns:table="urn:oasis:names:tc:opendocument:xmlns:table:1.0" xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0" xmlns:presentation="urn:oasis:names:tc:opendocument:xmlns:presentation:1.0" xmlns:dc="http://purl.org/dc/elements/1.1/" """;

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

    static string OdfDoc(string body) => $"""<office:document-content {OdfNs}><office:body>{body}</office:body></office:document-content>""";

    static async Task<ContextObject> Run(string path)
    {
        var i = new InputItem { Path = path, BaseDir = Path.GetDirectoryName(path)!, Size = new FileInfo(path).Length };
        Detector.Classify(i);
        Assert.True(ContextObjects.Supports(i));
        return await ContextObjects.ExtractAsync(i, new Settings(), CancellationToken.None);
    }

    static IEnumerable<string> Summary(ContextObject o) => o.Chunks.Select(c => $"{c.Type}:{c.Text}:{ContextObjects.Cite(c.Loc)}");

    [Fact]
    public async Task Odt_gives_headings_paragraphs_lists_tables_and_comments()
    {
        using var dir = new TestDir();
        var path = Pack(dir.Path, "notes.odt", ("mimetype", "application/vnd.oasis.opendocument.text"), ("content.xml", OdfDoc(
            """<office:text><text:tracked-changes><text:changed-region><text:deletion><text:p>gone</text:p></text:deletion></text:changed-region></text:tracked-changes>"""
            + """<text:h text:outline-level="2">Plan</text:h><text:p>Two<text:s text:c="2"/>spaces<text:tab/>tab<text:note><text:note-body><text:p>foot</text:p></text:note-body></text:note>"""
            + """<office:annotation><dc:creator>Ana</dc:creator><dc:date>2026-01-01</dc:date><text:p>Check this</text:p></office:annotation></text:p>"""
            + """<text:p/><text:list><text:list-item><text:p>Step one</text:p></text:list-item></text:list>"""
            + """<table:table><table:table-row><table:table-cell><text:p>A</text:p></table:table-cell><table:table-cell/><table:table-cell><text:p>C</text:p></table:table-cell></table:table-row></table:table>"""
            + "</office:text>")));

        var o = await Run(path);
        Assert.Equal("odt", o.Extractor);
        Assert.Equal(["heading:Plan:paragraph 1", "paragraph:Two  spaces\ttab:paragraph 2", "comment:Ana: Check this:paragraph 2",
                      "list:Step one:paragraph 4", "table:A |  | C:table 1, row 1"], Summary(o));
        Assert.Equal(2, o.Chunks[0].Level);
        Assert.DoesNotContain(o.Notes, n => n.Contains("tracked"));   // a region with no id and no mark gives nothing
    }

    [Fact]
    public async Task Odt_tracked_changes_become_change_chunks()
    {
        // The shape LibreOffice 25 writes: regions first (with xml:id and text:id), then marks in the body. A text:p in
        // office:change-info is a comment on the change, not deleted text.
        using var dir = new TestDir();
        var path = Pack(dir.Path, "changes.odt", ("mimetype", "application/vnd.oasis.opendocument.text"), ("content.xml", OdfDoc(
            """<office:text><text:tracked-changes>"""
            + """<text:changed-region xml:id="c1" text:id="c1"><text:insertion><office:change-info><dc:creator>Ana</dc:creator><dc:date>2026-12-01T10:00:00</dc:date></office:change-info></text:insertion></text:changed-region>"""
            + """<text:changed-region xml:id="c2" text:id="c2"><text:deletion><office:change-info><dc:creator>Bo</dc:creator><dc:date>2026-12-01T11:00:00</dc:date><text:p>why</text:p><text:p/></office:change-info><text:p>old words</text:p></text:deletion></text:changed-region>"""
            + """<text:changed-region text:id="c3"><text:insertion><office:change-info><dc:creator>Cy</dc:creator></office:change-info></text:insertion></text:changed-region>"""
            + """<text:changed-region text:id="c4"><text:format-change><office:change-info><dc:creator>Di</dc:creator></office:change-info></text:format-change></text:changed-region>"""
            + """</text:tracked-changes>"""
            + """<text:p>Due in <text:change-start text:change-id="c1"/>January<text:change-end text:change-id="c1"/> now.</text:p>"""
            + """<text:p>Keep this<text:change text:change-id="c2"/> part.</text:p>"""
            + """<text:p>Start <text:change-start text:change-id="c3"/>one</text:p><text:p>two<text:change-end text:change-id="c3"/> end</text:p>"""
            + """<text:p><text:change-start text:change-id="c4"/>Bold<text:change-end text:change-id="c4"/></text:p>"""
            + "</office:text>")));

        var o = await Run(path);
        Assert.Equal(["paragraph:Due in January now.:paragraph 1", "change:Ana inserted: \"January\":paragraph 1",
                      "paragraph:Keep this part.:paragraph 2", "change:Bo deleted: \"old words\":paragraph 2",
                      "paragraph:Start one:paragraph 3", "paragraph:two end:paragraph 4", "change:Cy inserted: \"one two\":paragraph 4",
                      "paragraph:Bold:paragraph 5"], Summary(o));
        Assert.Contains(o.Notes, n => n.Contains("tracked insertions"));
    }

    [Fact]
    public async Task Flat_ods_expands_repeats_and_cites_cell_ranges()
    {
        using var dir = new TestDir();
        var path = Path.Combine(dir.Path, "book.fods");
        File.WriteAllText(path, $"""<office:document {OdfNs}><office:body><office:spreadsheet><table:table table:name="Costs">"""
            + """<table:table-row><table:table-cell table:number-columns-repeated="2"/><table:table-cell><text:p>Item</text:p></table:table-cell><table:table-cell office:value-type="float" office:value="0.5"><text:p>50%</text:p></table:table-cell></table:table-row>"""
            + """<table:table-row table:number-rows-repeated="3"><table:table-cell table:number-columns-repeated="2"/><table:table-cell table:number-columns-repeated="2"><text:p>x</text:p></table:table-cell></table:table-row>"""
            + """<table:table-row table:number-rows-repeated="1048570"><table:table-cell table:number-columns-repeated="1024"/></table:table-row>"""
            + "</table:table></office:spreadsheet></office:body></office:document>");

        var o = await Run(path);
        Assert.Equal("ods", o.Extractor);
        var chunk = Assert.Single(o.Chunks);
        Assert.Equal("Costs!C1:D4", ContextObjects.Cite(chunk.Loc));
        Assert.Equal("Item | 50%\nx | x\nx | x\nx | x", chunk.Text);
    }

    [Fact]
    public async Task Odp_gives_slide_titles_text_tables_and_notes()
    {
        using var dir = new TestDir();
        var path = Pack(dir.Path, "deck.odp", ("content.xml", OdfDoc("""<office:presentation>"""
            + """<draw:page><draw:frame presentation:class="title"><draw:text-box><text:p>Intro</text:p></draw:text-box></draw:frame>"""
            + """<draw:frame presentation:class="page-number"><draw:text-box><text:p>1</text:p></draw:text-box></draw:frame>"""
            + """<draw:custom-shape><text:p>Loose text</text:p></draw:custom-shape>"""
            + """<presentation:notes><draw:page-thumbnail/><draw:frame presentation:class="notes"><draw:text-box><text:p>Say hi</text:p></draw:text-box></draw:frame></presentation:notes></draw:page>"""
            + """<draw:page><draw:frame><table:table><table:table-row><table:table-cell><text:p>K</text:p></table:table-cell><table:table-cell><text:p>V</text:p></table:table-cell></table:table-row></table:table></draw:frame></draw:page>"""
            + "</office:presentation>")));

        var o = await Run(path);
        Assert.Equal("odp", o.Extractor);
        Assert.Equal(["heading:Intro:slide 1", "paragraph:Loose text:slide 1", "notes:Say hi:slide 1", "table:K | V:slide 2, table row 1"], Summary(o));
    }

    [Fact]
    public async Task Word_comments_and_tracked_changes_become_chunks()
    {
        using var dir = new TestDir();
        const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var path = Pack(dir.Path, "review.docx",
            ("word/document.xml", $"""<w:document xmlns:w="{W}"><w:body><w:p><w:r><w:t xml:space="preserve">Keep </w:t></w:r><w:ins w:author="Ana"><w:r><w:t>new</w:t></w:r></w:ins><w:del w:author="Bo"><w:r><w:delText>old</w:delText></w:r></w:del><w:r><w:commentReference w:id="7"/></w:r></w:p></w:body></w:document>"""),
            ("word/comments.xml", $"""<w:comments xmlns:w="{W}"><w:comment w:id="7" w:author="Cy"><w:p><w:r><w:t>Why?</w:t></w:r></w:p></w:comment></w:comments>"""));

        var o = await Run(path);
        Assert.Equal(["paragraph:Keep new:paragraph 1", "change:Ana inserted: \"new\":paragraph 1", "change:Bo deleted: \"old\":paragraph 1",
                      "comment:Cy: Why?:paragraph 1"], Summary(o));
        Assert.Single(o.Notes);
    }

    [Fact]
    public async Task An_odt_with_a_dtd_is_refused()
    {
        using var dir = new TestDir();
        var path = Pack(dir.Path, "x.odt", ("content.xml", """<!DOCTYPE x [<!ENTITY a "aaaa">]><office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0"/>"""));
        var i = new InputItem { Path = path, BaseDir = dir.Path, Size = new FileInfo(path).Length };
        Detector.Classify(i);
        await Assert.ThrowsAsync<System.Xml.XmlException>(() => ContextObjects.ExtractAsync(i, new Settings(), CancellationToken.None));
    }

    [Fact]
    public void Markdown_labels_comments_changes_and_notes()
    {
        var loc = new ChunkLocation(Paragraph: 2);
        var o = new ContextObject("ab", "r.docx", "word", "document", 1, "docx",
            [new("paragraph", "Body", loc), new("comment", "Bo: Why?", loc), new("change", "Ana inserted: \"x\"", loc), new("notes", "Line 1\nLine 2", new(Slide: 3))], false, []);
        var md = ContextObjects.ToMarkdown(o);
        Assert.Contains("> **Comment:** Bo: Why?\n*(paragraph 2)*", md);
        Assert.Contains("> **Change:** Ana inserted: \"x\"", md);
        Assert.Contains("> **Speaker notes:** Line 1\n> Line 2\n*(slide 3)*", md);
    }
}
