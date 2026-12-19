using System.Xml;

namespace CtxDrop.Core;

internal static partial class Handlers
{
    internal static async Task CsvToXlsx(JobContext context, CancellationToken ct)
    {
        string source = await ReadPlainTextForConversion(context, ct, "CSV").ConfigureAwait(false);
        var rows = ParseDelimitedRows(source, ',', ct);
        try { SpreadsheetCsv.Write(context.NewOutput(".xlsx", "_converted").TempPath, rows, ct); }
        catch (Exception ex) when (ex is InvalidDataException or XmlException) { throw new ToolException(ex.Message); }
    }

    internal static async Task XlsxToCsv(JobContext context, CancellationToken ct)
    {
        IReadOnlyList<string[]> rows;
        try { rows = SpreadsheetCsv.Read(context.Item.Path, ct); }
        catch (Exception ex) when (ex is InvalidDataException or XmlException) { throw new ToolException(ex.Message); }
        string csv = RenderDelimitedRows(rows, ',', "\r\n", ct);
        await WriteText(context.NewOutput(".csv", "_converted"), csv, ct).ConfigureAwait(false);
    }
}
