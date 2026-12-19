using System.Buffers;
using System.Text;
using System.Text.Json;

namespace CtxDrop.Core;

internal static partial class Handlers
{
    internal static async Task ExportSqlite(JobContext context, string target, CancellationToken ct, bool listOnly = false)
    {
        using var work = new EngineWork("sqlite-export");
        string snapshot = Path.Combine(work.Path, "input.sqlite");
        await WindowsSqliteReader.CopySnapshot(context.Item.Path, snapshot, ct).ConfigureAwait(false);
        var table = WindowsSqliteReader.ReadSnapshot(snapshot, ct, context.Str("table"), listOnly);
        try
        {
            if (target == ".xlsx")
            {
                SaveRecordWorkbook(context, SqliteTextRows(table, ct).ToArray(), ct);
                return;
            }
            string output = target switch
            {
                ".json" => SqliteJson(table, false, ct),
                ".jsonl" => SqliteJson(table, true, ct),
                ".yaml" => StructuredDataConversions.JsonToYaml(SqliteJson(table, false, ct), ct),
                ".csv" => RenderDelimitedRows(SqliteTextRows(table, ct), ',', "\r\n", ct),
                ".tsv" => RenderDelimitedRows(SqliteTextRows(table, ct), '\t', "\n", ct),
                ".html" => HtmlTable(SqliteTextRows(table, ct), ct),
                ".md" => DataMarkdownTable(SqliteTextRows(table, ct), ct),
                _ => throw new ArgumentOutOfRangeException(nameof(target)),
            };
            await WriteText(listOnly ? context.NewSuffixed("_tables", target) : context.NewOutput(target, "_converted"), output, ct).ConfigureAwait(false);
        }
        catch (EncoderFallbackException) { throw new ToolException("A SQLite cell cannot be encoded for this format. No output was saved."); }
    }

    private static IEnumerable<string[]> SqliteTextRows(SqliteTable input, CancellationToken ct)
    {
        yield return input.Columns;
        foreach (var row in input.Rows)
        {
            var cells = new string[row.Length];
            for (int i = 0; i < row.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                cells[i] = row[i] switch
                {
                    null => "",
                    string text => text,
                    long integer => integer.ToString(CultureInfo.InvariantCulture),
                    double real => SqliteRealText(real),
                    _ => throw new InvalidDataException("Unexpected SQLite storage type.")
                };
            }
            yield return cells;
        }
    }

    private static string SqliteRealText(double value)
    {
        string text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.AsSpan().IndexOfAny('.', 'E', 'e') < 0 ? text + ".0" : text;
    }

    private static string SqliteJson(SqliteTable input, bool lines, CancellationToken ct)
    {
        if (lines && input.Rows.Count == 0)
            throw new ToolException("JSON Lines needs at least one row. Use the JSON array action for an empty table.");
        var output = new BoundedDataText(ct);
        if (!lines) output.Add("[");
        var buffer = new ArrayBufferWriter<byte>();
        for (int n = 0; n < input.Rows.Count; n++)
        {
            buffer.Clear();
            using var writer = new Utf8JsonWriter(buffer);
            writer.WriteStartObject();
            for (int i = 0; i < input.Columns.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                writer.WritePropertyName(input.Columns[i]);
                switch (input.Rows[n][i])
                {
                    case null: writer.WriteNullValue(); break;
                    case string text: writer.WriteStringValue(text); break;
                    case long integer: writer.WriteNumberValue(integer); break;
                    case double real: writer.WriteRawValue(SqliteRealText(real)); break;
                    default: throw new InvalidDataException("Unexpected SQLite storage type.");
                }
            }
            writer.WriteEndObject();
            writer.Flush();
            if (!lines) output.Add(n != 0 ? ",\n  " : "\n  ");
            output.Add(Encoding.UTF8.GetString(buffer.WrittenSpan));
            if (lines) output.Add("\n");
        }
        if (!lines) output.Add(input.Rows.Count == 0 ? "]\n" : "\n]\n");
        return output.ToString();
    }
}
