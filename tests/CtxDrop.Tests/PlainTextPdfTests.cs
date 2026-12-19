using System.Globalization;
using UglyToad.PdfPig;

namespace CtxDrop.Tests;

public sealed class PlainTextPdfTests
{
    [Fact]
    public void WritesRealSearchablePdfWithLetterPagesAndUnicode()
    {
        using var output = new MemoryStream();
        PlainTextPdf.Write(output, "Café\tα Ω Ж\r\n" + string.Join('\n', Enumerable.Repeat("Regular text.", 54)), default);
        Assert.True(output.CanWrite);
        output.Position = 0;
        using var pdf = PdfDocument.Open(output);
        Assert.Equal(2, pdf.NumberOfPages);
        Assert.Equal(612, pdf.GetPage(1).Width, 3);
        Assert.Equal(792, pdf.GetPage(1).Height, 3);
        Assert.Contains("Café", pdf.GetPage(1).Text);
        Assert.Contains("α", pdf.GetPage(1).Text);
        Assert.Contains("Ж", pdf.GetPage(1).Text);
        Assert.Contains("Regular text.", pdf.GetPage(2).Text);
    }

    [Fact]
    public void WrapsLongLinesWithoutDroppingText()
    {
        using var output = new MemoryStream();
        var text = new string('a', 88) + new string('b', 85) + "END";
        PlainTextPdf.Write(output, text, default);
        output.Position = 0;
        using var pdf = PdfDocument.Open(output);
        var page = pdf.GetPage(1);
        Assert.Equal(text, page.Text);
        Assert.True(page.Letters.First(letter => letter.Value == "b").StartBaseLine.Y <
            page.Letters.First(letter => letter.Value == "a").StartBaseLine.Y);
    }

    [Theory]
    [InlineData("Text \u202E after a bidi override.")]
    [InlineData("Emoji 🦦.")]
    [InlineData("مرحبا")]
    public void RefusesTextItCannotRenderAndWritesNothing(string text)
    {
        using var output = new MemoryStream();
        var error = Assert.Throws<InvalidDataException>(() => PlainTextPdf.Write(output, text, default));
        Assert.Contains("TXT to HTML", error.Message);
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void HasOneBlankPageForEmptyInput()
    {
        using var output = new MemoryStream();
        PlainTextPdf.Write(output, "", default);
        output.Position = 0;
        using var pdf = PdfDocument.Open(output);
        Assert.Equal(1, pdf.NumberOfPages);
        Assert.Empty(pdf.GetPage(1).Letters);
    }

    [Fact]
    public void DoesNotWriteAfterCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using var output = new MemoryStream();
        Assert.Throws<OperationCanceledException>(() => PlainTextPdf.Write(output, "text", cancellation.Token));
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void RejectsAnInputThatExceedsThePageBudget()
    {
        using var output = new MemoryStream();
        string source = new('\n', 500 * 51 + 1);
        var error = Assert.Throws<InvalidDataException>(() => PlainTextPdf.Write(output, source, default));
        Assert.Contains("500 PDF pages", error.Message);
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void UsesGregorianPdfDatesAndRestoresArabicCalendar()
    {
        var previous = CultureInfo.CurrentCulture;
        var defaultCulture = CultureInfo.DefaultThreadCurrentCulture;
        var caller = CultureInfo.GetCultureInfo("ar-SA");
        try
        {
            CultureInfo.CurrentCulture = caller;
            Assert.IsType<UmAlQuraCalendar>(CultureInfo.CurrentCulture.Calendar);
            var before = DateTime.Now.AddDays(-1);
            using var output = new MemoryStream();
            PlainTextPdf.Write(output, "Synthetic date metadata", default);
            Assert.Same(caller, CultureInfo.CurrentCulture);
            Assert.Same(defaultCulture, CultureInfo.DefaultThreadCurrentCulture);

            output.Position = 0;
            using var reopened = PdfSharp.Pdf.IO.PdfReader.Open(output, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
            Assert.InRange(reopened.Info.CreationDate, before, DateTime.Now.AddDays(1));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }
}
