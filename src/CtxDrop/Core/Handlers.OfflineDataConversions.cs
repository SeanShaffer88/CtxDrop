using System.Buffers;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;
using System.Xml;

namespace CtxDrop.Core;

internal enum OfflineDataFormat
{
    CsvJsonl, TsvJsonl, JsonJsonl, JsonlJson, JsonlYaml,
    JsonTsv, JsonlTsv, CsvHtml, TsvHtml, JsonHtml, JsonlHtml, IniJson, IniYaml, TsvMarkdown, JsonlMarkdown,
}

internal static partial class Handlers
{
    internal static async Task RunOfflineDataConversion(JobContext context, string source, string target,
        OfflineDataFormat format, CancellationToken ct)
    {
        var input = await ReadPlainTextForConversion(context, ct, source[1..].ToUpperInvariant()).ConfigureAwait(false);
        var output = RenderOfflineData(input, format, ct);
        await WriteText(context.NewOutput(target, "_converted"), output, ct).ConfigureAwait(false);
    }

    internal static string RenderOfflineData(string input, OfflineDataFormat format, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (input.Length > PlainTextConversionMaxBytes)
            throw new ToolException("Use an input file that is 4 MiB or smaller.");
        try
        {
            return format switch
            {
                OfflineDataFormat.CsvJsonl or OfflineDataFormat.TsvJsonl =>
                    DelimitedJsonl(input, format == OfflineDataFormat.CsvJsonl ? ',' : '\t', ct),
                OfflineDataFormat.JsonJsonl => JsonObjects(input, false, true, ct),
                OfflineDataFormat.JsonlJson => JsonObjects(input, true, false, ct),
                OfflineDataFormat.JsonlYaml => StructuredDataConversions.JsonToYaml(JsonObjects(input, true, false, ct, compact: true), ct),
                OfflineDataFormat.JsonTsv or OfflineDataFormat.JsonlTsv =>
                    RenderDelimitedRows(FlatJsonTable(input, format == OfflineDataFormat.JsonlTsv, ct), '\t', "\n", ct),
                OfflineDataFormat.CsvHtml or OfflineDataFormat.TsvHtml =>
                    HtmlTable(RectangularRows(input, format == OfflineDataFormat.CsvHtml ? ',' : '\t', ct), ct),
                OfflineDataFormat.JsonHtml or OfflineDataFormat.JsonlHtml =>
                    HtmlTable(FlatJsonTable(input, format == OfflineDataFormat.JsonlHtml, ct), ct),
                OfflineDataFormat.TsvMarkdown => DataMarkdownTable(RectangularRows(input, '\t', ct), ct),
                OfflineDataFormat.JsonlMarkdown => DataMarkdownTable(FlatJsonTable(input, true, ct), ct),
                OfflineDataFormat.IniJson => IniJson(input, false, ct),
                OfflineDataFormat.IniYaml => StructuredDataConversions.JsonToYaml(IniJson(input, true, ct), ct),
                _ => throw new ArgumentOutOfRangeException(nameof(format)),
            };
        }
        catch (JsonException) { throw new ToolException("Expected a valid JSON array of objects. No output was saved."); }
        catch (InvalidOperationException) { throw new ToolException("The input contains an invalid JSON string. No output was saved."); }
        catch (EncoderFallbackException) { throw new ToolException("The input contains invalid Unicode. No output was saved."); }
    }

    internal static async Task TsvToXlsx(JobContext context, CancellationToken ct)
    {
        string input = await ReadPlainTextForConversion(context, ct, "TSV").ConfigureAwait(false);
        var rows = ParseDelimitedRows(input, '\t', ct);
        try { SpreadsheetCsv.Write(context.NewOutput(".xlsx", "_converted").TempPath, rows, ct); }
        catch (Exception ex) when (ex is InvalidDataException or XmlException) { throw new ToolException(ex.Message); }
    }

    internal static async Task XlsxToTsv(JobContext context, CancellationToken ct)
    {
        IReadOnlyList<string[]> rows;
        try { rows = SpreadsheetCsv.Read(context.Item.Path, ct); }
        catch (Exception ex) when (ex is InvalidDataException or XmlException) { throw new ToolException(ex.Message); }
        string tsv = RenderDelimitedRows(rows, '\t', "\n", ct);
        await WriteText(context.NewOutput(".tsv", "_converted"), tsv, ct).ConfigureAwait(false);
    }

    internal static async Task TsvToSqlite(JobContext context, CancellationToken ct)
    {
        string input = await ReadPlainTextForConversion(context, ct, "TSV").ConfigureAwait(false);
        var rows = ParseDelimitedRows(input, '\t', ct);
        WindowsSqliteWriter.ValidateRows(rows, ct);
        WindowsSqliteWriter.Write(context.NewOutput(".sqlite", "_converted").TempPath, rows, ct);
    }

    internal static async Task JsonRecordsToXlsx(JobContext context, bool lines, CancellationToken ct)
    {
        string input = await ReadPlainTextForConversion(context, ct, lines ? "JSON Lines" : "JSON").ConfigureAwait(false);
        try
        {
            var rows = FlatJsonTable(input, lines, ct).ToArray();
            SaveRecordWorkbook(context, rows, ct);
        }
        catch (JsonException) { throw new ToolException("Expected a valid JSON array of objects. No output was saved."); }
        catch (InvalidOperationException) { throw new ToolException("The input contains an invalid JSON string. No output was saved."); }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or EncoderFallbackException) { throw new ToolException(ex.Message); }
    }

    internal static async Task DelimitedToYaml(JobContext context, char delimiter, CancellationToken ct)
    {
        string input = await ReadPlainTextForConversion(context, ct, delimiter == ',' ? "CSV" : "TSV").ConfigureAwait(false);
        string yaml = StructuredDataConversions.JsonToYaml(WriteRowObjects(RectangularRows(input, delimiter, ct), false, ct, compact: true), ct);
        await WriteText(context.NewOutput(".yaml", "_converted"), yaml, ct).ConfigureAwait(false);
    }

    internal static async Task YamlRecords(JobContext context, string target, CancellationToken ct)
    {
        string input = await ReadPlainTextForConversion(context, ct, "YAML").ConfigureAwait(false);
        string json = StructuredDataConversions.YamlToJson(input, ct);
        if (target == ".jsonl")
        {
            string data = JsonObjects(json, false, true, ct);
            await WriteText(context.NewOutput(target, "_converted"), data, ct).ConfigureAwait(false);
            return;
        }

        var rows = FlatJsonTable(json, false, ct);
        switch (target)
        {
            case ".xlsx":
                SaveRecordWorkbook(context, rows.ToArray(), ct);
                return;
            case ".sqlite":
                SaveRecordSqlite(context, rows.ToArray(), ct);
                return;
            case ".csv":
            case ".tsv":
                string delimited = RenderDelimitedRows(rows, target == ".csv" ? ',' : '\t', "\n", ct);
                await WriteText(context.NewOutput(target, "_converted"), delimited, ct).ConfigureAwait(false);
                return;
            case ".md":
                string markdown = DataMarkdownTable(rows, ct);
                await WriteText(context.NewOutput(target, "_converted"), markdown, ct).ConfigureAwait(false);
                return;
            case ".html":
                string html = HtmlTable(rows, ct);
                await WriteText(context.NewOutput(target, "_converted"), html, ct).ConfigureAwait(false);
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(target));
        }
    }

    internal static async Task RecordsToSqlite(JobContext context, bool lines, CancellationToken ct)
    {
        string input = await ReadPlainTextForConversion(context, ct, lines ? "JSON Lines" : "JSON").ConfigureAwait(false);
        try { SaveRecordSqlite(context, FlatJsonTable(input, lines, ct).ToArray(), ct); }
        catch (JsonException) { throw new ToolException("Expected a valid JSON array of objects. No output was saved."); }
        catch (InvalidOperationException) { throw new ToolException("The input contains an invalid JSON string. No output was saved."); }
        catch (EncoderFallbackException) { throw new ToolException("The input contains invalid Unicode. No output was saved."); }
    }

    static void SaveRecordSqlite(JobContext context, IReadOnlyList<string[]> rows, CancellationToken ct)
    {
        WindowsSqliteWriter.ValidateRows(rows, ct);
        WindowsSqliteWriter.Write(context.NewOutput(".sqlite", "_converted").TempPath, rows, ct);
    }

    static void SaveRecordWorkbook(JobContext context, IReadOnlyList<string[]> rows, CancellationToken ct)
    {
        try { SpreadsheetCsv.Write(context.NewOutput(".xlsx", "_converted").TempPath, rows, ct); }
        catch (Exception ex) when (ex is InvalidDataException or XmlException) { throw new ToolException(ex.Message); }
    }

    internal static async Task XlsxToTable(JobContext context, string target, bool lines, CancellationToken ct)
    {
        IReadOnlyList<string[]> rows;
        try { rows = SpreadsheetCsv.Read(context.Item.Path, ct); }
        catch (Exception ex) when (ex is InvalidDataException or XmlException) { throw new ToolException(ex.Message); }
        if (rows.Count == 0) throw new ToolException("The worksheet needs a header row. No output was saved.");
        string content = target switch
        {
            ".html" => HtmlTable(rows, ct),
            ".md" => DataMarkdownTable(rows, ct),
            ".yaml" => StructuredDataConversions.JsonToYaml(WriteRowObjects(rows, false, ct, compact: true), ct),
            _ => WriteRowObjects(rows, lines, ct),
        };
        await WriteText(context.NewOutput(target, "_converted"), content, ct).ConfigureAwait(false);
    }

    static IReadOnlyList<string[]> RectangularRows(string input, char delimiter, CancellationToken ct)
    {
        var rows = ParseDelimitedRows(input, delimiter, ct);
        if (rows.Count == 0) throw new ToolException("The table needs a header row. No output was saved.");
        var header = rows[0];
        for (int i = 1; i < rows.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (rows[i].Length != header.Length)
                throw new ToolException($"Record {i + 1} has {rows[i].Length} fields; expected {header.Length}. No output was saved.");
        }
        return rows;
    }

    static string DelimitedJsonl(string input, char delimiter, CancellationToken ct) =>
        WriteRowObjects(RectangularRows(input, delimiter, ct), true, ct);

    static string WriteRowObjects(IReadOnlyList<string[]> rows, bool lines, CancellationToken ct, bool compact = false)
    {
        var header = rows[0];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < header.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(header[i]) || !seen.Add(header[i]))
                throw new ToolException($"Header names must be nonempty and unique. Check column {i + 1}. No output was saved.");
        }
        var output = new BoundedDataText(ct);
        if (!lines) output.Add("[");
        var buffer = new ArrayBufferWriter<byte>();
        for (int row = 1; row < rows.Count; row++)
        {
            ct.ThrowIfCancellationRequested();
            if (!lines) output.Add(compact ? (row == 1 ? "" : ",") : (row == 1 ? "\n  " : ",\n  "));
            buffer.Clear();
            using var json = new Utf8JsonWriter(buffer);
            json.WriteStartObject();
            for (int column = 0; column < header.Length; column++)
            {
                ct.ThrowIfCancellationRequested();
                json.WriteString(header[column], rows[row][column]);
                if (json.BytesCommitted + json.BytesPending > DelimitedMaxOutputBytes)
                    throw DelimitedOutputTooLarge();
            }
            json.WriteEndObject();
            json.Flush();
            output.Add(Encoding.UTF8.GetString(buffer.WrittenSpan));
            if (lines) output.Add("\n");
        }
        if (!lines) output.Add(compact ? "]" : (rows.Count == 1 ? "]\n" : "\n]\n"));
        return output.ToString();
    }

    static void VisitJsonObjects(string input, bool lines, CancellationToken ct, Action<JsonElement, int> visit)
    {
        var options = new JsonDocumentOptions { MaxDepth = 32 };
        int nodes = 0;
        void Check(JsonElement value, int record)
        {
            ct.ThrowIfCancellationRequested();
            if (++nodes > DelimitedMaxCells) throw DelimitedTableTooLarge();
            switch (value.ValueKind)
            {
                case JsonValueKind.Object:
                    var keys = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var child in value.EnumerateObject())
                    {
                        if (!keys.Add(child.Name)) throw InputError(record, "Duplicate field name.");
                        _ = StrictMarkdownUtf8.GetByteCount(child.Name);
                        Check(child.Value, record);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var child in value.EnumerateArray()) Check(child, record);
                    break;
                case JsonValueKind.String:
                    _ = StrictMarkdownUtf8.GetByteCount(value.GetString()!);
                    break;
            }
        }
        ToolException InputError(int record, string message) =>
            lines ? InvalidJsonl(record, message) : new ToolException($"JSON record {record}: {message} No output was saved.");
        void Process(JsonElement value, int record)
        {
            if (value.ValueKind != JsonValueKind.Object) throw InputError(record, "Expected one JSON object.");
            Check(value, record);
            visit(value, record);
        }
        if (lines)
        {
            using var reader = new StringReader(input);
            int lineNo = 0, records = 0;
            while (reader.ReadLine() is { } line)
            {
                ct.ThrowIfCancellationRequested();
                lineNo++;
                if (line.AsSpan().Trim(" \t").IsEmpty) continue;
                if (++records > DelimitedMaxRows) throw DelimitedTableTooLarge();
                try
                {
                    using var doc = JsonDocument.Parse(line, options);
                    Process(doc.RootElement, lineNo);
                }
                catch (JsonException) { throw InputError(lineNo, "Invalid JSON."); }
                catch (InvalidOperationException) { throw InputError(lineNo, "Invalid JSON string."); }
                catch (EncoderFallbackException) { throw InputError(lineNo, "Invalid Unicode."); }
            }
            return;
        }

        using var document = JsonDocument.Parse(input, options);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new ToolException("Expected a JSON array of objects. No output was saved.");
        if (document.RootElement.GetArrayLength() > DelimitedMaxRows) throw DelimitedTableTooLarge();
        int no = 0;
        foreach (var element in document.RootElement.EnumerateArray()) Process(element, ++no);
    }

    static string JsonObjects(string input, bool lines, bool toLines, CancellationToken ct, bool compact = false)
    {
        var output = new BoundedDataText(ct);
        var buffer = new ArrayBufferWriter<byte>();
        if (!toLines) output.Add("[");
        bool first = true;
        VisitJsonObjects(input, lines, ct, (value, _) =>
        {
            if (!toLines)
            {
                if (!first) output.Add(",");
                if (!compact) output.Add("\n  ");
            }
            buffer.Clear();
            if (compact)
                output.Add(value.GetRawText());
            else
            {
                using var json = new Utf8JsonWriter(buffer);
                value.WriteTo(json);
                json.Flush();
                output.Add(Encoding.UTF8.GetString(buffer.WrittenSpan));
            }
            if (toLines) output.Add("\n");
            first = false;
        });
        if (!toLines)
        {
            if (!first && !compact) output.Add("\n");
            output.Add(compact ? "]" : "]\n");
        }
        return output.ToString();
    }

    static IEnumerable<string[]> FlatJsonTable(string input, bool lines, CancellationToken ct)
    {
        var header = new List<string>();
        var columns = new HashSet<string>(StringComparer.Ordinal);
        var objects = new List<Dictionary<string, string>>();
        VisitJsonObjects(input, lines, ct, (value, record) =>
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var field in value.EnumerateObject())
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(field.Name))
                    throw new ToolException($"Record {record} has an empty field name. No output was saved.");
                values.Add(field.Name, field.Value.ValueKind switch
                {
                    JsonValueKind.Null => "",
                    JsonValueKind.String => field.Value.GetString()!,
                    JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => field.Value.GetRawText(),
                    _ => throw new ToolException($"Record {record} contains an object or array inside a field. Use flat objects. No output was saved."),
                });
                if (columns.Add(field.Name))
                {
                    if (columns.Count > DelimitedMaxColumns) throw DelimitedTableTooLarge();
                    header.Add(field.Name);
                }
            }
            if (objects.Count + 2 > DelimitedMaxRows ||
                (long)(objects.Count + 2) * header.Count > DelimitedMaxCells) throw DelimitedTableTooLarge();
            objects.Add(values);
        });
        if (header.Count == 0) throw new ToolException("The table needs at least one named field. No output was saved.");
        yield return header.ToArray();
        foreach (var row in objects)
        {
            ct.ThrowIfCancellationRequested();
            var cells = new string[header.Count];
            for (int i = 0; i < cells.Length; i++)
                cells[i] = row.TryGetValue(header[i], out var value) ? value : "";
            yield return cells;
        }
    }

    static string DataMarkdownTable(IEnumerable<IReadOnlyList<string>> rows, CancellationToken ct)
    {
        try { return TextUtilities.MarkdownTable(rows.ToList(), ct); }
        catch (ArgumentException ex) { throw new ToolException(ex.Message + " No output was saved."); }
    }

    static string HtmlTable(IEnumerable<IReadOnlyList<string>> rows, CancellationToken ct)
    {
        var output = new BoundedDataText(ct);
        output.Add("""
            <!doctype html>
            <html lang="en"><head>
            <meta charset="utf-8">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>Data table</title>
            <style>html{color-scheme:light dark}body{font:16px system-ui;margin:2rem}table{border-collapse:collapse}th,td{border:1px solid #999;padding:.4rem;text-align:left;white-space:pre-wrap;overflow-wrap:anywhere}th{font-weight:700}</style>
            </head><body><main><table><thead>
            """ + "\n");
        int count = 0;
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            bool header = count++ == 0;
            output.Add("<tr>");
            foreach (var value in row)
            {
                foreach (char c in value)
                    if (char.IsControl(c) && c is not ('\r' or '\n' or '\t'))
                        throw UnsupportedDelimitedControl();
                output.Add(header ? "<th scope=\"col\">" : "<td>");
                output.Add(WebUtility.HtmlEncode(value));
                output.Add(header ? "</th>" : "</td>");
            }
            output.Add(header ? "</tr>\n</thead><tbody>\n" : "</tr>\n");
        }
        output.Add("</tbody></table></main></body>\n</html>\n");
        return output.ToString();
    }

    static string IniJson(string input, bool compact, CancellationToken ct)
    {
        var global = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var current = global;
        using var lines = new StringReader(input);
        int number = 0;
        while (lines.ReadLine() is { } raw)
        {
            ct.ThrowIfCancellationRequested();
            if (++number > DelimitedMaxRows) throw DelimitedTableTooLarge();
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line.Any(c => char.IsControl(c) && c != '\t'))
                throw new ToolException($"INI line {number} contains a control character. No output was saved.");
            if (line.StartsWith('['))
            {
                if (!line.EndsWith(']') || line.Length <= 2)
                    throw new ToolException($"INI line {number} has an invalid section name. No output was saved.");
                string name = line[1..^1].Trim();
                if (name.Length == 0 || name.Contains('[') || name.Contains(']'))
                    throw new ToolException($"INI line {number} has an invalid section name. No output was saved.");
                current = new(StringComparer.OrdinalIgnoreCase);
                if (!sections.TryAdd(name, current))
                    throw new ToolException($"INI line {number} repeats a section name. No output was saved.");
                continue;
            }
            int eq = line.IndexOf('=');
            if (eq <= 0)
                throw new ToolException($"INI line {number} needs a key followed by an equals sign. No output was saved.");
            string key = line[..eq].Trim();
            if (key.Length == 0 || !current.TryAdd(key, line[(eq+1)..].Trim()))
                throw new ToolException($"INI line {number} has an empty or repeated key. No output was saved.");
        }

        var value = new { global, sections };
        var output = new BoundedDataText(ct);
        output.Add(JsonSerializer.Serialize(value, new JsonSerializerOptions
        {
            WriteIndented = !compact,
            Encoder = compact ? JavaScriptEncoder.UnsafeRelaxedJsonEscaping : JavaScriptEncoder.Default,
        }));
        if (!compact) output.Add("\n");
        return output.ToString();
    }

    sealed class BoundedDataText(CancellationToken ct)
    {
        readonly StringBuilder builder = new();
        int bytes;
        public void Add(string text)
        {
            ct.ThrowIfCancellationRequested();
            bytes += StrictMarkdownUtf8.GetByteCount(text);
            if (bytes > DelimitedMaxOutputBytes) throw DelimitedOutputTooLarge();
            builder.Append(text);
        }

        public override string ToString() => builder.ToString();
    }
}
