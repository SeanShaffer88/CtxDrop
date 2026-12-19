namespace CtxDrop.Core;

internal static partial class Handlers
{
    internal static async Task PlainTextToPdf(JobContext context, CancellationToken ct)
    {
        string source = await ReadPlainTextForConversion(context, ct).ConfigureAwait(false);
        var staged = context.NewOutput(".pdf", "_converted").TempPath;
        try
        {
            using var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            PlainTextPdf.Write(output, source, ct);
            ct.ThrowIfCancellationRequested();
        }
        catch (Exception ex) when (ex is InvalidDataException or PdfSharp.PdfSharpException)
        {
            throw new ToolException(ex.Message);
        }
    }
}
