using System.Globalization;
using System.Text;
using System.Text.Json;
using CtxDrop.Core;

namespace CtxDrop.Tests;

public class PdfAnnotationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Exports_only_marked_words_and_comments_without_touching_the_pdf(bool rotated)
    {
        using var directory = new TestDir();
        var bytes = Fixture(rotated: rotated);
        var path = directory.File("Review notes.pdf", bytes);
        var file = Make.Item(path, directory.Path);
        var action = ActionRegistry.Create(Make.Settings()).Single(a => a.Id == "doc.pdf.annotations");
        Assert.True(action.Accepts(file));
        Assert.False(action.NeedsOffice);
        var result = await new JobRunner(1).RunAsync(action, [file], Make.NoParams,
            Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);
        Assert.Equal(JobStatus.Done, result.Status);
        var output = Assert.Single(result.Outputs);
        Assert.EndsWith("Review notes_annotations.json", output);
        using var json = JsonDocument.Parse(File.ReadAllBytes(output));
        Assert.Equal("ctxdrop.pdf-annotations/1", json.RootElement.GetProperty("schema").GetString());
        var entries = json.RootElement.GetProperty("annotations");
        Assert.Equal(2, entries.GetArrayLength()); // Ignore the attached popup.
        Assert.All(entries.EnumerateArray(), a => Assert.Equal(1, a.GetProperty("page").GetInt32()));
        Assert.Equal("ALPHA BETA", entries[0].GetProperty("markedText").GetString());
        Assert.Equal("available", entries[0].GetProperty("textStatus").GetString());
        Assert.Equal("Read these words", entries[0].GetProperty("comment").GetString());
        Assert.Equal("Sticky note", entries[1].GetProperty("comment").GetString());
        Assert.Equal(JsonValueKind.Null, entries[1].GetProperty("markedText").ValueKind);
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.True(File.Exists(output));

        // A second run must not replace the first export.
        var existing = File.ReadAllBytes(output);
        var rerun = await new JobRunner(1).RunAsync(action, [file], Make.NoParams,
            Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);
        Assert.Equal(JobStatus.Done, rerun.Status);
        Assert.NotEqual(output, Assert.Single(rerun.Outputs));
        Assert.Equal(existing, File.ReadAllBytes(output));
    }

    [Fact]
    public void Keeps_notes_when_no_marked_text_can_be_read()
    {
        using var directory = new TestDir();
        var path = directory.File("No text layer.pdf", Fixture(text: false));
        var entries = PdfAnnotations.Read(path, CancellationToken.None);
        Assert.Equal(2, entries.Count);
        Assert.Equal("Read these words", entries[0].Comment);
        Assert.Null(entries[0].MarkedText);
        Assert.Equal("unavailable", entries[0].TextStatus);
        Assert.Equal("Sticky note", entries[1].Comment);
    }

    [Fact]
    public async Task Unmarked_pdf_skips_and_corrupt_pdf_fails_without_an_output()
    {
        using var directory = new TestDir();
        var empty = directory.File("Clean.pdf", Fixture(markup: false));
        var broken = directory.File("Broken.pdf", "%PDF-1.4\nBroken PDF\n");
        var action = ActionRegistry.Create(Make.Settings()).Single(a => a.Id == "doc.pdf.annotations");
        async Task<JobResult> Run(string p) => await new JobRunner(1).RunAsync(action, [Make.Item(p, directory.Path)],
            Make.NoParams, Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);

        var skipped = await Run(empty);
        Assert.Equal(JobStatus.Skipped, skipped.Status);
        Assert.Empty(skipped.Outputs);
        var failed = await Run(broken);
        Assert.Equal(JobStatus.Failed, failed.Status);
        Assert.Empty(failed.Outputs);
    }

    [Fact]
    public void Canceled_export_does_not_open_the_pdf()
    {
        Assert.Throws<OperationCanceledException>(() => PdfAnnotations.Read("not-needed.pdf", new CancellationToken(true)));
    }

    // Generated PDF: short quads mark the left column, but the annotation's enclosing
    // rectangle also covers the right column. A duplicate quad must not duplicate text.
    internal static byte[] Fixture(bool rotated = false, bool text = true, bool markup = true)
    {
        var drawing = text
            ? "BT /F1 12 Tf 20 160 Td (ALPHA) Tj 0 -26 Td (BETA) Tj ET\nBT /F1 12 Tf 130 160 Td (NEIGHBOR) Tj 0 -26 Td (OTHER) Tj ET\n"
            : "q 0.8 g 20 130 150 40 re f Q\n";
        var page = "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 240 240] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R"
            + (rotated ? " /Rotate 90 /CropBox [8 8 220 230]" : "")
            + (markup ? " /Annots [6 0 R 7 0 R 8 0 R]" : "") + " >>";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            page,
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            $"<< /Length {drawing.Length.ToString(CultureInfo.InvariantCulture)} >>\nstream\n{drawing}endstream",
            "<< /Type /Annot /Subtype /Highlight /Rect [18 131 220 173] /QuadPoints [18 173 63 173 18 157 63 157 18 147 60 147 18 131 60 131 18 173 63 173 18 157 63 157] /Contents (Read these words) /Popup 7 0 R /C [1 1 0] >>",
            "<< /Type /Annot /Subtype /Popup /Rect [100 100 180 145] /Parent 6 0 R /Contents (Duplicate popup) >>",
            "<< /Type /Annot /Subtype /Text /Rect [100 100 122 125] /Contents (Sticky note) >>",
        ];
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (int i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        int xref = pdf.Length;
        pdf.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (int position in offsets) pdf.Append(CultureInfo.InvariantCulture, $"{position:0000000000} 00000 n \n");
        pdf.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        // Every character in the fixture is ASCII, so these character offsets are byte offsets.
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }
}
