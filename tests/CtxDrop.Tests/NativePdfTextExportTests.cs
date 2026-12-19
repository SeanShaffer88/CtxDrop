using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace CtxDrop.Tests;

public sealed class NativePdfTextExportTests
{
    const string Html = "doc.pdf.html.native";
    const string Word = "doc.pdf.docx.native";

    static Task<JsonObject> Run(string action, string input, TestDir d) =>
        Automation.RunAsync(new(action, [input], Make.NoParams, null),
            new Settings { LoadFailed = true, BackupDirectory = Path.Combine(d.Path, "owned-backups") },
            null, CancellationToken.None);

    static byte[] Searchable(string content)
    {
        using var stream = new MemoryStream();
        PlainTextPdf.Write(stream, content, CancellationToken.None);
        return stream.ToArray();
    }

    static byte[] Pdf(PdfDocument document)
    {
        using var stream = new MemoryStream();
        document.Save(stream, closeStream: false);
        return stream.ToArray();
    }

    [Theory]
    [InlineData(Html, ".html")]
    [InlineData(Word, ".docx")]
    public async Task Text_is_literal_and_existing_destination_and_pdf_stay_unchanged(string action, string extension)
    {
        using var d = new TestDir();
        var source = Searchable("First <em>literal</em> & word\n" +
            string.Concat(Enumerable.Repeat("another line\n", 50)) + "Final page line");
        var input = d.File("source.pdf", source);
        var existing = d.File("source" + extension, "existing output");
        var result = await Run(action, input, d);

        Assert.True(result["ok"]!.GetValue<bool>(), result.ToJsonString());
        string output = Assert.Single(result["outputs"]!.AsArray())!.GetValue<string>();
        Assert.Equal(Path.Combine(d.Path, "source_2" + extension), output);
        Assert.Contains("Formatting, images and layout were not kept", result.ToJsonString());
        Assert.Equal(source, await File.ReadAllBytesAsync(input));
        Assert.Equal("existing output", await File.ReadAllTextAsync(existing));

        if (action == Html)
        {
            string html = await File.ReadAllTextAsync(output);
            Assert.Contains("&lt;em&gt;literal&lt;/em&gt; &amp; word", html);
            Assert.Contains("Final page line", html);
            Assert.Contains("default-src 'none'", html);
            Assert.DoesNotContain("<em>", html);
            Assert.DoesNotContain("\f", html);
        }
        else
        {
            using var zip = ZipFile.OpenRead(output);
            Assert.Equal(["[Content_Types].xml", "_rels/.rels", "word/document.xml"],
                zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            using var xml = zip.GetEntry("word/document.xml")!.Open();
            var words = XDocument.Load(xml).Descendants(w + "t").Select(x => x.Value).ToArray();
            Assert.Contains(words, line => line.Contains("<em>literal</em> & word", StringComparison.Ordinal));
            Assert.Contains(words, line => line.Contains("Final page line", StringComparison.Ordinal));
            using var rels = zip.GetEntry("_rels/.rels")!.Open();
            var relationship = Assert.Single(XDocument.Load(rels).Root!.Elements());
            Assert.Null(relationship.Attribute("TargetMode"));
            Assert.Equal("word/document.xml", relationship.Attribute("Target")?.Value);
        }
    }

    [Theory]
    [InlineData(Html)]
    [InlineData(Word)]
    public async Task Image_only_and_password_protected_PDFs_do_not_create_any_output(string action)
    {
        using var d = new TestDir();
        using var imageOnly = new PdfDocument();
        var page = imageOnly.AddPage();
        using (var graphics = XGraphics.FromPdfPage(page))
        using (var image = XImage.FromFile(d.Png("scan.png", 32, 32)))
            graphics.DrawImage(image, 20, 20, 32, 32);
        var scan = d.File("scan.pdf", Pdf(imageOnly));
        var result = await Run(action, scan, d);
        Assert.Contains("Use OCR for scanned pages", result.ToJsonString());
        Assert.Empty(result["outputs"]!.AsArray());

        using var protectedPdf = PdfReader.Open(new MemoryStream(Searchable("synthetic protected document")), PdfDocumentOpenMode.Modify);
        protectedPdf.SecuritySettings.UserPassword = "synthetic-test-password";
        protectedPdf.SecuritySettings.OwnerPassword = "synthetic-test-owner";
        var protectedInput = d.File("protected.pdf", Pdf(protectedPdf));
        var refusal = await Run(action, protectedInput, d);
        Assert.Contains("This PDF is protected", refusal.ToJsonString());
        Assert.Empty(refusal["outputs"]!.AsArray());
        Assert.DoesNotContain(Directory.GetFiles(d.Path), p => Path.GetExtension(p) is ".html" or ".docx");
    }

    [Theory]
    [InlineData(Html)]
    [InlineData(Word)]
    public async Task Shared_page_limit_fails_without_output(string action)
    {
        using var d = new TestDir();
        using var tooMany = new PdfDocument();
        for (int page = 0; page < 201; page++) tooMany.AddPage();
        var result = await Run(action, d.File("long.pdf", Pdf(tooMany)), d);
        Assert.Contains("Use a PDF with 200 pages or fewer", result.ToJsonString());
        Assert.Empty(result["outputs"]!.AsArray());
    }

    [Fact]
    public void Shared_reader_honors_cancellation_before_opening()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            Handlers.ReadNativePdfText("fixture-that-does-not-exist.pdf", stop.Token));
    }
}
