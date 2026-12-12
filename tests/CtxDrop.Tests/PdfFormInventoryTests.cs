using System.Globalization;
using System.Text;
using System.Text.Json;

namespace CtxDrop.Tests;

public class PdfFormInventoryTests
{
    [Fact]
    public async Task Exports_field_names_and_pages_but_not_answers_or_hidden_controls()
    {
        using var d = new TestDir();
        var pdf = Path.Combine(d.Path, "sample.pdf");
        var original = Fixture();
        File.WriteAllBytes(pdf, original);
        var settings = Make.Settings();
        var item = Make.Item(pdf, d.Path);
        var action = ActionRegistry.Create(settings).Single(candidate => candidate.Id == "doc.pdf.formfields");
        var result = await new JobRunner(1).RunAsync(action, [item], new Dictionary<string, string>(),
            settings, new Tools(null), new Recorder(), CancellationToken.None);
        Assert.Equal(JobStatus.Done, result.Status);
        Assert.Equal("sample_form_fields.json", Path.GetFileName(result.Outputs.Single()));
        var text = File.ReadAllText(result.Outputs.Single());
        Assert.DoesNotContain("answer-must-not-export", text);
        Assert.DoesNotContain("page-text-must-not-export", text);
        Assert.DoesNotContain("PasswordField", text);
        Assert.DoesNotContain("HiddenField", text);
        using var json = JsonDocument.Parse(text);
        Assert.Equal("ctxdrop.pdf-form-fields/1", json.RootElement.GetProperty("schema").GetString());
        var field = Assert.Single(json.RootElement.GetProperty("fields").EnumerateArray());
        Assert.Equal("ContactName", field.GetProperty("name").GetString());
        Assert.Equal("text", field.GetProperty("type").GetString());
        Assert.Equal(1, field.GetProperty("page").GetInt32());
        Assert.True(field.GetProperty("required").GetBoolean());
        Assert.False(field.GetProperty("readOnly").GetBoolean());
        Assert.Equal(original, File.ReadAllBytes(pdf));

        // The same PDF really has page text. The field list must never fall back to page content.
        using var document = UglyToad.PdfPig.PdfDocument.Open(pdf);
        var chunks = new List<ContextChunk>();
        ContextObjects.PdfPages(document.GetPage(1).Text, chunks, []);
        var chunk = Assert.Single(chunks);
        Assert.Contains("page-text-must-not-export", chunk.Text);
        Assert.Equal(1, chunk.Loc.Page);
    }

    [Fact]
    public void No_form_does_not_infer_fields_from_page_text()
    {
        using var d = new TestDir();
        var pdf = Path.Combine(d.Path, "sample.pdf");
        File.WriteAllBytes(pdf, PdfAnnotationTests.Fixture());
        Assert.Empty(PdfFormInventory.Read(pdf, CancellationToken.None));
    }

    [Fact]
    public void Canceled_job_leaves_the_file_unopened() =>
        Assert.Throws<OperationCanceledException>(() => PdfFormInventory.Read("not-needed.pdf", new CancellationToken(true)));

    [Fact]
    public void Rejects_an_oversized_pdf_before_opening_the_document()
    {
        using var d = new TestDir();
        var pdf = Path.Combine(d.Path, "sample.pdf");
        using (var stream = File.Create(pdf)) stream.SetLength(64L * 1024 * 1024 + 1);
        Assert.Contains("64 MB", Assert.Throws<ToolException>(() => PdfFormInventory.Read(pdf, CancellationToken.None)).Message);
    }

    static byte[] Fixture()
    {
        const string page = "BT /F1 10 Tf 10 100 Td (page-text-must-not-export) Tj ET";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R /AcroForm 4 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 240 240] /Resources << /Font << /F1 8 0 R >> >> /Contents 9 0 R /Annots [5 0 R 6 0 R 7 0 R] >>",
            "<< /Fields [5 0 R 6 0 R 7 0 R] >>",
            "<< /Type /Annot /Subtype /Widget /P 3 0 R /FT /Tx /Rect [10 10 80 25] /Ff 2 /T (ContactName) /V (answer-must-not-export-A) >>",
            "<< /Type /Annot /Subtype /Widget /P 3 0 R /FT /Tx /Rect [10 30 80 50] /Ff 8192 /T (PasswordField) /V (answer-must-not-export-B) >>",
            "<< /Type /Annot /Subtype /Widget /P 3 0 R /FT /Tx /Rect [10 55 80 75] /F 2 /T (HiddenField) /V (answer-must-not-export-C) >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            FormattableString.Invariant($"<< /Length {page.Length} >>\nstream\n{page}\nendstream"),
        ];
        var text = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (int i = 0; i < objects.Length; i++)
        {
            offsets.Add(text.Length);
            text.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        int xref = text.Length;
        text.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets) text.Append(CultureInfo.InvariantCulture, $"{offset:0000000000} 00000 n \n");
        text.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(text.ToString());
    }
}
