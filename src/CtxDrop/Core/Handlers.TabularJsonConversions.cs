using System.Buffers;
using System.Text;
using System.Text.Json;

namespace CtxDrop.Core;

internal static partial class Handlers
{
    internal static async Task TsvToJson(JobContext context, CancellationToken ct)
    {
        var source = await ReadPlainTextForConversion(context, ct, "TSV").ConfigureAwait(false);
        var output = RenderTsvAsJson(source, ct);
        await WriteText(context.NewOutput(".json", "_converted"), output, ct).ConfigureAwait(false);
    }

    internal static async Task JsonlToCsv(JobContext context, CancellationToken ct)
    {
        var source = await ReadPlainTextForConversion(context, ct, "JSON Lines").ConfigureAwait(false);
        var output = RenderJsonlAsCsv(source, ct);
        await WriteText(context.NewOutput(".csv", "_converted"), output, ct).ConfigureAwait(false);
    }

    internal static string RenderTsvAsJson(string source, CancellationToken ct)
    {
        var rows = ParseDelimitedRows(source, '\t', ct);
        if (rows.Count == 0) throw new ToolException("TSV needs a header row. No output was saved.");
        var header = rows[0];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in header)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(name) || !seen.Add(name))
                throw new ToolException("TSV header names must be nonempty and unique. No output was saved.");
        }

        var buffer = new ArrayBufferWriter<byte>();
        using var json = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true });
        json.WriteStartArray();
        for (int i = 1; i < rows.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var row = rows[i];
            if (row.Length != header.Length)
                throw new ToolException($"TSV record {i + 1} has {row.Length} fields; expected {header.Length}. No output was saved.");

            json.WriteStartObject();
            for (int column = 0; column < row.Length; column++)
            {
                ct.ThrowIfCancellationRequested();
                // Check a minimum before writing, then check actual encoded bytes (including escaping).
                if (json.BytesCommitted + json.BytesPending + header[column].Length + row[column].Length > DelimitedMaxOutputBytes)
                    throw DelimitedOutputTooLarge();
                json.WriteString(header[column], row[column]);
                if (json.BytesCommitted + json.BytesPending > DelimitedMaxOutputBytes)
                    throw DelimitedOutputTooLarge();
            }
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.Flush();
        if (buffer.WrittenCount >= DelimitedMaxOutputBytes) throw DelimitedOutputTooLarge();
        return Encoding.UTF8.GetString(buffer.WrittenSpan) + "\n";
    }

    internal static string RenderJsonlAsCsv(string source, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (source.Length > PlainTextConversionMaxBytes)
            throw new ToolException("JSON Lines exceeds 4 MiB. No output was saved.");
        var header = new List<string>();
        var columns = new HashSet<string>(StringComparer.Ordinal);
        var objects = new List<Dictionary<string, string>>();
        using var lines = new StringReader(source);
        int lineNumber = 0;
        while (lines.ReadLine() is { } line)
        {
            lineNumber++;
            ct.ThrowIfCancellationRequested();
            if (line.AsSpan().Trim(" \t").IsEmpty) continue;
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                using var document = JsonDocument.Parse(line, new JsonDocumentOptions { MaxDepth = 32 });
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                    throw InvalidJsonl(lineNumber, "Expected one JSON object.");
                foreach (var property in document.RootElement.EnumerateObject())
                {
                    ct.ThrowIfCancellationRequested();
                    var name = property.Name;
                    var value = property.Value.ValueKind switch
                    {
                        JsonValueKind.Null => "",
                        JsonValueKind.String => property.Value.GetString()!,
                        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => property.Value.GetRawText(),
                        _ => throw InvalidJsonl(lineNumber, "Nested objects and arrays cannot be written to CSV.")
                    };
                    if (!values.TryAdd(name, value)) throw InvalidJsonl(lineNumber, "Duplicate field name.");
                    if (columns.Add(name))
                    {
                        if (header.Count == DelimitedMaxColumns) throw DelimitedTableTooLarge();
                        header.Add(name);
                    }
                }
            }
            catch (JsonException) { throw InvalidJsonl(lineNumber, "Invalid JSON."); }
            catch (InvalidOperationException) { throw InvalidJsonl(lineNumber, "Invalid JSON string."); }

            // Include the CSV header in both limits. Check again when a later row expands the schema.
            if (objects.Count + 2 > DelimitedMaxRows ||
                (long)(objects.Count + 2) * header.Count > DelimitedMaxCells)
                throw DelimitedTableTooLarge();
            objects.Add(values);
        }

        if (header.Count == 0)
            throw new ToolException("JSON Lines needs at least one field to make a CSV header. No output was saved.");

        IEnumerable<IReadOnlyList<string>> Records()
        {
            yield return header;
            foreach (var row in objects)
            {
                ct.ThrowIfCancellationRequested();
                var cells = new string[header.Count];
                for (int i = 0; i < cells.Length; i++)
                    cells[i] = row.TryGetValue(header[i], out var value) ? value : "";
                yield return cells;
            }
        }

        return RenderDelimitedRows(Records(), ',', "\r\n", ct);
    }

    static ToolException InvalidJsonl(int lineNumber, string reason) =>
        new($"JSON Lines line {lineNumber}: {reason} No output was saved.");
}
