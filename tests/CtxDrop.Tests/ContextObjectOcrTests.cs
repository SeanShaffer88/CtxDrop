using System.Drawing;
using System.Drawing.Imaging;
using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

/// <summary>The OCR tier: Tesseract TSV parsing, images, and PDF pages with no text layer. A stand-in tesseract.cmd prints fixed TSV.</summary>
public class ContextObjectOcrTests
{
    const string Header = "level\tpage_num\tblock_num\tpar_num\tline_num\tword_num\tleft\ttop\twidth\theight\tconf\ttext";

    static readonly string[] Tsv =
    [
        Header,
        "1\t1\t0\t0\t0\t0\t0\t0\t400\t300\t-1\t",
        "5\t1\t1\t1\t1\t1\t10\t20\t50\t12\t96.1\tHello",
        "5\t1\t1\t1\t1\t2\t65\t21\t40\t12\t95.0\tworld",
        "5\t1\t1\t1\t2\t1\t10\t40\t30\t12\t91.2\tagain",
        "5\t1\t2\t1\t1\t1\t200\t100\t60\t15\t-1\t ",
        "5\t1\t2\t1\t1\t2\t200\t100\t60\t15\t88.0\tTotal:",
        "5\t1\t2\t1\t1\t3\t265\t100\t20\t15\t87.5\t42",
    ];

    static InputItem Item(string path)
    {
        var i = new InputItem { Path = path, BaseDir = Path.GetDirectoryName(path)!, Size = new FileInfo(path).Length };
        Detector.Classify(i);
        return i;
    }

    static string Png(string dir)
    {
        var path = Path.Combine(dir, "shot.png");
        using var bmp = new Bitmap(40, 30);
        bmp.Save(path, ImageFormat.Png);
        return path;
    }

    /// <summary>Settings whose Tesseract is a batch file that prints <see cref="Tsv"/>, whatever the input.</summary>
    static Settings FakeTesseract(string dir)
    {
        File.WriteAllLines(Path.Combine(dir, "ocr.tsv"), Tsv);
        var cmd = Path.Combine(dir, "tesseract.cmd");
        File.WriteAllText(cmd, "@echo off\r\ntype \"%~dp0ocr.tsv\"\r\n");
        var s = new Settings();
        s.DependencyPaths["tesseract"] = cmd;
        return s;
    }

    [Fact]
    public void Tsv_words_group_into_paragraphs_with_boxes()
    {
        var chunks = ContextObjects.OcrParagraphs(Tsv, page: null, withBoxes: true);
        Assert.Equal(["Hello world again", "Total: 42"], chunks.Select(c => c.Text));
        Assert.Equal(new PixelBox(10, 20, 95, 32), chunks[0].Loc.Box);
        Assert.Equal("at 10,20 (95×32 px)", ContextObjects.Cite(chunks[0].Loc));
        Assert.All(chunks, c => Assert.Equal("ocr", c.Tier));
        Assert.Empty(ContextObjects.OcrParagraphs([Header], 1, false));
    }

    [Fact]
    public async Task An_image_without_tesseract_gives_its_size_and_a_note()
    {
        using var dir = new TestDir();
        var item = Item(Png(dir.Path));
        Assert.True(ContextObjects.Supports(item));
        var s = new Settings();
        s.DependencyPaths["tesseract"] = Path.Combine(dir.Path, "missing.exe");
        if (ToolResolver.Resolve(Capability.Tesseract, s) is not null) return;   // a real Tesseract is on PATH here
        var o = await ContextObjects.ExtractAsync(item, s, CancellationToken.None);
        Assert.Equal("image", o.Extractor);
        var details = Assert.Single(o.Chunks);
        Assert.Equal(("details", "40 × 30 px", "whole file"), (details.Type, details.Text, ContextObjects.Cite(details.Loc)));
        Assert.Contains(o.Notes, n => n.Contains("Tesseract"));
        Assert.Equal("text", (string)ContextObjects.ToJson(o)["tier"]!);
    }

    [Fact]
    public async Task An_image_with_tesseract_gives_ocr_paragraphs_with_boxes()
    {
        using var dir = new TestDir();
        var o = await ContextObjects.ExtractAsync(Item(Png(dir.Path)), FakeTesseract(dir.Path), CancellationToken.None);
        Assert.Equal(["details:40 × 30 px", "paragraph:Hello world again", "paragraph:Total: 42"], o.Chunks.Select(c => $"{c.Type}:{c.Text}"));
        var json = ContextObjects.ToJson(o);
        Assert.Equal("ocr", (string)json["tier"]!);
        var c2 = json["chunks"]![1]!;
        Assert.Equal("ocr", (string)c2["tier"]!);
        Assert.Equal(95, (int)c2["loc"]!["box"]!["w"]!);
    }

    [Fact]
    public async Task Pdf_pages_with_no_text_layer_are_read_with_ocr_in_page_order()
    {
        using var dir = new TestDir();
        FakeTesseract(dir.Path);
        Png(dir.Path);
        // Stand-in pdftoppm: "renders" the page by copying a PNG to <prefix>.png (the prefix is its 10th argument; shift also moves %0, so the folder is kept first).
        var pdftoppm = Path.Combine(dir.Path, "pdftoppm.cmd");
        File.WriteAllText(pdftoppm, "@echo off\r\nset here=%~dp0\r\nshift\r\ncopy /y \"%here%shot.png\" \"%~9.png\" >nul\r\n");
        var chunks = new List<ContextChunk>();
        var notes = new List<string>();
        var empty = ContextObjects.PdfPages("Typed page\n\f\f\nThird page\n\f", chunks, notes);
        Assert.Equal([2], empty);

        await ContextObjects.OcrPdfPagesAsync(Path.Combine(dir.Path, "scan.pdf"), empty, Path.Combine(dir.Path, "tesseract.cmd"), pdftoppm,
            chunks, notes, CancellationToken.None);

        Assert.Equal(["Typed page:page 1:", "Hello world again:page 2:ocr", "Total: 42:page 2:ocr", "Third page:page 3:"],
            chunks.Select(c => $"{c.Text}:{ContextObjects.Cite(c.Loc)}:{c.Tier}"));
        Assert.Equal(["Page 2 has no text layer, so Tesseract read it (tier \"ocr\")."], notes);
        var o = new ContextObject("ab", "scan.pdf", "pdf", "document", 1, "pdf", chunks, false, notes);
        Assert.Equal("text+ocr", (string)ContextObjects.ToJson(o)["tier"]!);
    }

    [Theory]
    [InlineData(true, true, "Tesseract and Poppler's pdftoppm. They are")]
    [InlineData(true, false, "Tesseract. Tesseract is")]
    [InlineData(false, true, "Poppler's pdftoppm. It is")]
    public void The_missing_tool_note_names_what_is_missing(bool noTesseract, bool noPdftoppm, string expected) =>
        Assert.Contains("CtxDrop needs " + expected + " not on this computer.", ContextObjects.MissingOcrToolsNote(noTesseract, noPdftoppm));
}
