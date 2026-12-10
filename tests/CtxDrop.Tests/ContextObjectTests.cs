using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

public class ContextObjectTests
{
    static InputItem Item(string path)
    {
        var i = new InputItem { Path = path, BaseDir = Path.GetDirectoryName(path)!, Size = new FileInfo(path).Length };
        Detector.Classify(i);
        return i;
    }

    static async Task<ContextObject> Extract(TestDir dir, string name, string text)
    {
        var path = Path.Combine(dir.Path, name);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return await ContextObjects.ExtractAsync(Item(path), new Settings(), CancellationToken.None);
    }

    [Fact]
    public async Task Markdown_gives_headings_paragraphs_lists_tables_and_code_with_line_ranges()
    {
        using var dir = new TestDir();
        var o = await Extract(dir, "notes.md", string.Join("\n",
            "# Title", "", "First line", "goes on.", "", "- one", "- two", "  more", "",
            "| A | B |", "|---|---|", "| 1 | 2 |", "", "```cs", "var x = 1;", "", "x++;", "```", "## Sub ##"));

        Assert.Equal("markdown", o.Extractor);
        Assert.Equal(["heading", "paragraph", "list", "table", "code", "heading"], o.Chunks.Select(c => c.Type));
        Assert.Equal((1, "Title"), (o.Chunks[0].Level!.Value, o.Chunks[0].Text));
        Assert.Equal("First line goes on.", o.Chunks[1].Text);
        Assert.Equal((3, 4), (o.Chunks[1].Loc.LineStart!.Value, o.Chunks[1].Loc.LineEnd!.Value));
        Assert.Equal("- one\n- two\n  more", o.Chunks[2].Text);
        Assert.Equal("A | B\n1 | 2", o.Chunks[3].Text);
        Assert.Equal("var x = 1;\n\nx++;", o.Chunks[4].Text);
        Assert.Equal((14, 18), (o.Chunks[4].Loc.LineStart!.Value, o.Chunks[4].Loc.LineEnd!.Value));
        Assert.Equal((2, "Sub"), (o.Chunks[5].Level!.Value, o.Chunks[5].Text));
    }

    [Fact]
    public async Task Plain_text_and_code_split_at_blank_lines()
    {
        using var dir = new TestDir();
        var t = await Extract(dir, "a.txt", "one\r\ntwo\r\n\r\n\r\nthree\r\n");
        Assert.Equal("text", t.Extractor);
        Assert.Equal(["one\ntwo", "three"], t.Chunks.Select(c => c.Text));
        Assert.Equal("lines 1–2", ContextObjects.Cite(t.Chunks[0].Loc));
        Assert.Equal("line 5", ContextObjects.Cite(t.Chunks[1].Loc));

        var py = await Extract(dir, "b.py", "import os\n\ndef f():\n    return 1\n");
        Assert.Equal("code", py.Extractor);
        Assert.All(py.Chunks, c => Assert.Equal("code", c.Type));
    }

    [Fact]
    public async Task Csv_rows_come_in_cited_groups_with_the_header()
    {
        using var dir = new TestDir();
        var csv = "name,qty\n" + string.Join("\n", Enumerable.Range(1, 120).Select(n => $"item {n},{n}")) + "\n";
        var o = await Extract(dir, "data.csv", csv);
        Assert.Equal("csv", o.Extractor);
        Assert.Equal(3, o.Chunks.Count);
        Assert.StartsWith("name | qty\nitem 1 | 1\n", o.Chunks[0].Text);
        Assert.Equal("rows 1–50", ContextObjects.Cite(o.Chunks[0].Loc));
        Assert.Equal("rows 101–120", ContextObjects.Cite(o.Chunks[2].Loc));
    }

    static string MakeDocx(string dir)
    {
        const string body = """
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>
            <w:p><w:pPr><w:pStyle w:val="Title"/></w:pPr><w:r><w:t>Report</w:t></w:r></w:p>
            <w:p><w:pPr><w:pStyle w:val="Heading2"/></w:pPr><w:r><w:t>Scope</w:t></w:r></w:p>
            <w:p><w:r><w:t xml:space="preserve">Plain </w:t></w:r><w:r><w:t>text.</w:t></w:r></w:p>
            <w:p/>
            <w:p><w:pPr><w:numPr><w:ilvl w:val="0"/></w:numPr></w:pPr><w:r><w:t>A step</w:t></w:r></w:p>
            <w:tbl><w:tr><w:tc><w:p><w:r><w:t>Key</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Value</w:t></w:r></w:p></w:tc></w:tr>
            <w:tr><w:tc><w:p><w:r><w:t>a</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>1</w:t></w:r></w:p><w:p><w:r><w:t>more</w:t></w:r></w:p></w:tc></w:tr></w:tbl>
            <w:p><w:pPr><w:outlineLvl w:val="2"/></w:pPr><w:r><w:t>Outlined</w:t></w:r></w:p>
            </w:body></w:document>
            """;
        var path = Path.Combine(dir, "report.docx");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using var w = new StreamWriter(zip.CreateEntry("[Content_Types].xml").Open());
            w.Write("""<?xml version="1.0"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"/>""");
            w.Dispose();
            using var d = new StreamWriter(zip.CreateEntry("word/document.xml").Open());
            d.Write(body);
        }
        return path;
    }

    [Fact]
    public async Task Word_files_give_headings_paragraphs_lists_and_table_rows()
    {
        using var dir = new TestDir();
        var item = Item(MakeDocx(dir.Path));
        Assert.True(ContextObjects.Supports(item));
        var o = await ContextObjects.ExtractAsync(item, new Settings(), CancellationToken.None);

        Assert.Equal("docx", o.Extractor);
        Assert.Equal(["heading", "heading", "paragraph", "list", "table", "table", "heading"], o.Chunks.Select(c => c.Type));
        Assert.Equal([1, 2], o.Chunks.Take(2).Select(c => c.Level!.Value));
        Assert.Equal("Plain text.", o.Chunks[2].Text);
        Assert.Equal("paragraph 3", ContextObjects.Cite(o.Chunks[2].Loc));
        Assert.Equal("paragraph 5", ContextObjects.Cite(o.Chunks[3].Loc));   // the empty paragraph 4 still counts
        Assert.Equal("a | 1 more", o.Chunks[5].Text);
        Assert.Equal("table 1, row 2", ContextObjects.Cite(o.Chunks[5].Loc));
        Assert.Equal(3, o.Chunks[6].Level);
        Assert.Contains("- A step\n*(paragraph 5)*", ContextObjects.ToMarkdown(o));
    }

    [Fact]
    public void Word_files_with_a_DTD_are_refused()
    {
        using var dir = new TestDir();
        var path = Path.Combine(dir.Path, "bad.docx");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        using (var w = new StreamWriter(zip.CreateEntry("word/document.xml").Open()))
            w.Write("""<!DOCTYPE x [<!ENTITY a "aaaa">]><w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"/>""");
        Assert.Throws<System.Xml.XmlException>(() => ContextObjects.Docx(path, [], [], CancellationToken.None));
    }

    [Fact]
    public async Task Zip_archives_list_their_files_in_order_without_opening_them()
    {
        using var dir = new TestDir();
        var path = Path.Combine(dir.Path, "pack.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            foreach (var n in new[] { "z.txt", "a/b.txt", "a/" })
            {
                var e = zip.CreateEntry(n);
                if (!n.EndsWith('/')) { using var w = new StreamWriter(e.Open()); w.Write("hi"); }
            }
        }
        var o = await ContextObjects.ExtractAsync(Item(path), new Settings(), CancellationToken.None);
        Assert.Equal("zip", o.Extractor);
        Assert.Equal(["a/b.txt", "z.txt"], o.Chunks.Select(c => c.Loc.EntryPath));
        Assert.StartsWith("a/b.txt (2 bytes, CRC-32 ", o.Chunks[0].Text);
        Assert.Single(o.Notes);
    }

    [Fact]
    public async Task Json_output_follows_the_schema_and_is_the_same_every_time()
    {
        using var dir = new TestDir();
        var a = ContextObjects.ToJson(await Extract(dir, "n.md", "# H\n\ntext\n")).ToJsonString();
        var b = ContextObjects.ToJson(await Extract(dir, "n.md", "# H\n\ntext\n")).ToJsonString();
        Assert.Equal(a, b);

        var j = JsonNode.Parse(a)!.AsObject();
        Assert.Equal("ctxdrop.context/1", (string?)j["schema"]);
        Assert.Equal("sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("# H\n\ntext\n"))), (string?)j["file"]!["id"]);
        Assert.Equal("text", (string?)j["tier"]);
        var c1 = j["chunks"]![0]!;
        Assert.Equal("c1", (string?)c1["id"]);
        Assert.Equal("heading", (string?)c1["type"]);
        Assert.Equal(1, (int)c1["level"]!);
        Assert.Equal(1, (int)c1["loc"]!["line_start"]!);
        Assert.Null(j["chunks"]![1]!["level"]);
    }

    [Fact]
    public async Task Markdown_output_cites_every_chunk_and_keeps_code_fences_closed()
    {
        using var dir = new TestDir();
        var o = await Extract(dir, "x.md", "# H\n\nSome text.\n\n````\n```inner```\n````\n");
        var md = ContextObjects.ToMarkdown(o);
        Assert.Contains("## H <!-- line 1 -->", md);
        Assert.Contains("Some text.\n*(line 3)*", md);
        Assert.Contains("````\n```inner```\n````", md);
    }

    [Fact]
    public void Other_file_types_have_no_extractor_yet()
    {
        using var dir = new TestDir();
        var png = Path.Combine(dir.Path, "a.mp3");
        File.WriteAllBytes(png, [0x49, 0x44, 0x33, 3, 0, 0, 0, 0, 0, 0, 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0]);
        Assert.False(ContextObjects.Supports(Item(png)));
    }

    [Fact]
    public async Task The_automation_call_returns_objects_and_lists_unsupported_files_as_problems()
    {
        using var dir = new TestDir();
        File.WriteAllText(Path.Combine(dir.Path, "a.txt"), "hello");
        File.WriteAllBytes(Path.Combine(dir.Path, "b.mp3"), [0x49, 0x44, 0x33, 3, 0, 0, 0, 0, 0, 0, 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0]);
        var r = await Automation.ExtractContextAsync([dir.Path], new Settings(), CancellationToken.None);
        Assert.True((bool)r["ok"]!);
        Assert.Single(r["objects"]!.AsArray());
        Assert.Contains(r["problems"]!.AsArray(), p => ((string)p!).Contains("b.mp3"));
    }

    [Fact]
    public void The_menu_offers_the_actions_only_for_files_with_an_extractor()
    {
        using var dir = new TestDir();
        var md = Path.Combine(dir.Path, "a.md");
        var png = Path.Combine(dir.Path, "b.mp3");
        File.WriteAllText(md, "# x");
        File.WriteAllBytes(png, [0x49, 0x44, 0x33, 3, 0, 0, 0, 0, 0, 0, 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0]);
        string[] Ids(string path) => [.. Automation.ListActions([path], new Settings())["actions"]!.AsArray().Select(a => (string)a!["id"]!)];
        Assert.Contains("file.context.json", Ids(md));
        Assert.Contains("file.context.md", Ids(md));
        Assert.DoesNotContain("file.context.json", Ids(png));
    }
}
