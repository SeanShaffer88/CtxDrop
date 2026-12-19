using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using System.Text.Json.Nodes;

namespace CtxDrop.Tests;

public sealed class NativePdfTextTests
{
    static Task<JsonObject> Run(string path) =>
        Automation.RunAsync(new("doc.pdf.txt.native", [path], new Dictionary<string, string>(), null),
            new Settings(), null, CancellationToken.None);

    [Fact]
    public async Task Extracts_both_text_pages_keeps_source_and_existing_output()
    {
        using var dir = new TestDir();
        using var stream = new MemoryStream();
        PlainTextPdf.Write(stream, "First page line\n" + string.Concat(Enumerable.Repeat("a line\n", 50)) + "Final page line", default);
        var bytes = stream.ToArray();
        var input = dir.File("example.pdf", bytes);
        var existing = dir.File("example.txt", "keep"u8.ToArray());
        var result = await Run(input);
        Assert.True(result["ok"]!.GetValue<bool>());
        var output = Assert.Single(result["outputs"]!.AsArray())!.GetValue<string>();
        Assert.Equal(Path.Combine(dir.Path, "example_2.txt"), output);
        var pages = (await File.ReadAllTextAsync(output)).Split('\f');
        Assert.Equal(2, pages.Length);
        Assert.Contains("First page line", pages[0]);
        Assert.Contains("Final page line", pages[1]);
        Assert.Equal("keep", await File.ReadAllTextAsync(existing));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(input));
    }

    [Fact]
    public async Task Empty_text_layer_produces_no_text_file()
    {
        using var dir = new TestDir();
        using var blank = new PdfDocument();
        blank.AddPage();
        using var stream = new MemoryStream();
        blank.Save(stream, closeStream: false);
        var result = await Run(dir.File("scanned.pdf", stream.ToArray()));
        Assert.Empty(result["outputs"]!.AsArray());
        Assert.Contains("OCR", result.ToJsonString());
        Assert.Empty(Directory.EnumerateFiles(dir.Path, "*.txt"));
    }

    [Fact]
    public void Partial_text_layer_preserves_page_boundaries()
    {
        using var dir = new TestDir();
        using var source = new MemoryStream();
        PlainTextPdf.Write(source, "Only page with text", default);
        source.Position = 0;
        using var imported = PdfReader.Open(source, PdfDocumentOpenMode.Import);
        using var mixed = new PdfDocument();
        mixed.AddPage();
        mixed.AddPage(imported.Pages[0]);
        mixed.AddPage();
        using var file = new MemoryStream();
        mixed.Save(file, closeStream: false);
        var result = Handlers.ReadNativePdfText(dir.File("mixed.pdf", file.ToArray()), default);
        Assert.Equal(2, result.EmptyPages);
        var pages = result.Text.Split('\f');
        Assert.Equal(3, pages.Length);
        Assert.All(new[] {pages[0], pages[2]}, page => Assert.True(string.IsNullOrWhiteSpace(page)));
        Assert.Contains("Only page with text", pages[1]);
    }
}
