namespace CtxDrop.Core;

internal static partial class Handlers
{
    internal static async Task CsvToSqlite(JobContext context, CancellationToken ct)
    {
        string source = await ReadPlainTextForConversion(context, ct, "CSV").ConfigureAwait(false);
        var rows = ParseDelimitedRows(source, ',', ct);
        WindowsSqliteWriter.ValidateRows(rows, ct);
        WindowsSqliteWriter.Write(context.NewOutput(".sqlite", "_converted").TempPath, rows, ct);
    }
}