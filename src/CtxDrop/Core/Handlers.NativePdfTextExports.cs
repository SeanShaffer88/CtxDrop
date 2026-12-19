using System.Xml;

namespace CtxDrop.Core;

internal static partial class Handlers
{
    internal static Task PdfToLiteralHtml(JobContext context, CancellationToken ct) =>
        ExportNativePdfText(context, word: false, ct);

    internal static Task PdfToLiteralDocx(JobContext context, CancellationToken ct) =>
        ExportNativePdfText(context, word: true, ct);

    static async Task ExportNativePdfText(JobContext context, bool word, CancellationToken ct)
    {
        // Same original file, byte/page/letter/text limits, and protected-PDF refusal as the
        // built-in TXT route. Do not route through Poppler, LibreOffice, or OCR.
        var (extracted, emptyPages) = ReadNativePdfText(context.Item.Path, ct);
        if (string.IsNullOrWhiteSpace(extracted))
        {
            context.Skip("This PDF has no extractable text. Use OCR for scanned pages.");
            return;
        }

        // PDF extraction puts form feed between pages. Represent these as paragraph spacing,
        // not Word layout or an HTML control character.
        string text = extracted.Replace('\f', '\n');
        ct.ThrowIfCancellationRequested();
        try { XmlConvert.VerifyXmlChars(text); }
        catch (XmlException)
        {
            throw new ToolException("The PDF text contains unsupported characters. No output was saved.");
        }
        ct.ThrowIfCancellationRequested();

        if (word)
        {
            var staged = context.NewOutput(".docx", "_extracted").TempPath;
            try
            {
                PlainTextDocx.Write(staged, text, ct);
                PlainTextDocx.VerifyStaged(staged, ct);
            }
            catch (Exception ex) when (ex is InvalidDataException or XmlException)
            {
                throw new ToolException("Could not write the PDF text as Word. No output was saved.");
            }
        }
        else
        {
            string html = LiteralHtml(text, ct);
            await WriteText(context.NewOutput(".html", "_extracted"), html, ct).ConfigureAwait(false);
        }

        const string fidelity = "Kept text only. Formatting, images and layout were not kept, and reading order can differ.";
        context.Message = emptyPages == 0 ? fidelity :
            $"{fidelity} {emptyPages} page(s) had no extractable text. Use OCR for those pages.";
    }
}
