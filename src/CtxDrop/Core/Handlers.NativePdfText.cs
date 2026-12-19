using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.Exceptions;

namespace CtxDrop.Core;

internal static partial class Handlers
{
    internal const long NativePdfTextMaxBytes = 32 * 1024 * 1024;
    const int NativePdfTextMaxPages = 200;
    const int NativePdfTextMaxChars = 4 * 1024 * 1024;

    internal static bool AcceptsNativePdfText(InputItem item) =>
        item.Readable && !item.CloudOnly && item.Kind == FileKind.Document && item.Format == "pdf" &&
        item.Size is >= 0 and <= NativePdfTextMaxBytes;

    internal static async Task PdfToNativeText(JobContext context, CancellationToken ct)
    {
        var (text, emptyPages) = ReadNativePdfText(context.Item.Path, ct);
        if (string.IsNullOrWhiteSpace(text))
        {
            context.Skip("This PDF has no extractable text. Use OCR for scanned pages.");
            return;
        }
        await WriteText(context.NewOutput(".txt", "_extracted"), text, ct).ConfigureAwait(false);
        context.Message = emptyPages == 0 ? "Extracted the text layer. Page layout and column order may differ." :
            $"Extracted the text layer. {emptyPages} page(s) had no extractable text; use OCR for those pages. Page layout and column order may differ.";
    }

    internal static (string Text, int EmptyPages) ReadNativePdfText(string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length > NativePdfTextMaxBytes)
            throw new ToolException("Use a PDF that is 32 MiB or smaller.");
        try
        {
            using var pdf = PdfDocument.Open(input, new ParsingOptions
            {
                MaxStackDepth = 64,
                SkipMissingFonts = false,
            });
            if (pdf.IsEncrypted) throw new ToolException("This PDF is protected. Use an unprotected source PDF.");
            if (pdf.NumberOfPages > NativePdfTextMaxPages)
                throw new ToolException("Use a PDF with 200 pages or fewer.");
            var body = new StringBuilder();
            int emptyPages = 0;
            for (int n = 1; n <= pdf.NumberOfPages; n++)
            {
                ct.ThrowIfCancellationRequested();
                var page = pdf.GetPage(n);
                if (page.Letters.Count > 100_000)
                    throw new ToolException("A PDF page has too much text to extract. Split the file first.");
                string text = ContentOrderTextExtractor.GetText(page).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
                if (string.IsNullOrWhiteSpace(text))
                {
                    text = "";
                    emptyPages++;
                }
                if (text.Length > NativePdfTextMaxChars - body.Length - 4)
                    throw new ToolException("The extracted text exceeds the 4 Mi-character limit. Split the file first.");
                if (n > 1) body.Append("\n\f\n");
                body.Append(text);
            }
            ct.ThrowIfCancellationRequested();
            return (emptyPages == pdf.NumberOfPages ? "" : body.ToString(), emptyPages);
        }
        catch (PdfDocumentEncryptedException)
        {
            throw new ToolException("This PDF is protected. Use an unprotected source PDF.");
        }
        catch (Exception ex) when (ex is PdfDocumentFormatException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            throw new ToolException("CtxDrop cannot read the text layer of this PDF. No text file was saved.");
        }
    }
}
