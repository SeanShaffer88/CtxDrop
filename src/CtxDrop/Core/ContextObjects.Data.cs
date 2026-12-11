using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Parquet;

namespace CtxDrop.Core;

public static partial class ContextObjects
{
    const int MaxProfileRows = 100_000, MaxProfileColumns = 256;

    /// <summary>Column profiles use invariant numbers and Tukey's 1.5-IQR rule. Empty cells are excluded from numeric ranges.</summary>
    internal static void DataProfile(IReadOnlyList<string[]> rows, List<ContextChunk> chunks, List<string> notes, CancellationToken ct, string? sheet = null)
    {
        if (rows.Count == 0) return;
        int width = Math.Min(MaxProfileColumns, rows.Max(r => r.Length));
        int count = Math.Min(MaxProfileRows, rows.Count - 1);
        if (count < rows.Count - 1 || width < rows.Max(r => r.Length)) notes.Add("The data profile reached its 100000 row or 256 column limit.");
        var columns = new JsonArray();
        for (int c = 0; c < width; c++)
        {
            ct.ThrowIfCancellationRequested();
            int empty = 0, booleans = 0, dates = 0;
            var numbers = new List<double>();
            for (int r = 1; r <= count; r++)
            {
                if ((r & 1023) == 0) ct.ThrowIfCancellationRequested();
                var value = c < rows[r].Length ? rows[r][c].Trim() : "";
                if (value.Length == 0) { empty++; continue; }
                if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n)) numbers.Add(n);
                if (bool.TryParse(value, out _)) booleans++;
                if (DateTimeOffset.TryParseExact(value, ["yyyy-MM-dd", "O", "yyyy-MM-ddTHH:mm:ssK"], CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) dates++;
            }
            numbers.Sort();
            int nonempty = count - empty;
            string type = nonempty == 0 ? "empty" : numbers.Count == nonempty ? "number" : booleans == nonempty ? "boolean" : dates == nonempty ? "date" : "text";
            var column = new JsonObject { ["name"] = c < rows[0].Length ? rows[0][c] : $"Column {c + 1}", ["index"] = c + 1,
                ["type"] = type, ["empty"] = empty, ["rows"] = count };
            if (numbers.Count > 0)
            {
                column["min"] = numbers[0]; column["max"] = numbers[^1];
                double Q(double q) { double p = (numbers.Count - 1) * q; int lo = (int)p; return numbers[lo] + (numbers[Math.Min(lo + 1, numbers.Count - 1)] - numbers[lo]) * (p - lo); }
                double q1 = Q(.25), q3 = Q(.75), spread = q3 - q1;
                column["outliers"] = numbers.Count(n => n < q1 - 1.5 * spread || n > q3 + 1.5 * spread);
                column["outlier_rule"] = "Tukey 1.5 IQR, linear quantiles";
            }
            columns.Add(column);
        }
        chunks.Add(new("data-profile", new JsonObject { ["rows"] = count, ["columns"] = columns }.ToJsonString(),
            new(RowStart: 1, RowEnd: count, Sheet: sheet)));
    }

    internal static IReadOnlyList<string[]> JsonRows(string text)
    {
        using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 64 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Array) return [new[] { "value" }, new[] { root.GetRawText() }];
        if (root.GetArrayLength() > MaxProfileRows) throw new ToolException("This JSON array has more than 100000 rows.");
        var values = root.EnumerateArray().ToArray();
        var keys = values.Where(v => v.ValueKind == JsonValueKind.Object).SelectMany(v => v.EnumerateObject().Select(p => p.Name))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Take(MaxProfileColumns + 1).ToArray();
        if (keys.Length > MaxProfileColumns) throw new ToolException("This JSON table has more than 256 columns.");
        if (keys.Length == 0) return [new[] { "value" }, .. values.Select(v => new[] { JsonCell(v) })];
        return [keys, .. values.Select(v => keys.Select(k => v.ValueKind == JsonValueKind.Object && v.TryGetProperty(k, out var p) ? JsonCell(p) : "").ToArray())];
    }

    static string JsonCell(JsonElement value) => value.ValueKind switch { JsonValueKind.Null => "", JsonValueKind.String => value.GetString() ?? "", _ => value.GetRawText() };

    internal static void JsonData(string text, List<ContextChunk> chunks, List<string> notes, CancellationToken ct)
    {
        var rows = JsonRows(text);
        DataProfile(rows, chunks, notes, ct);
        for (int r = 1; r < rows.Count && chunks.Count <= MaxChunks; r += CsvRowsPerChunk)
        {
            ct.ThrowIfCancellationRequested();
            int end = Math.Min(rows.Count, r + CsvRowsPerChunk);
            chunks.Add(new("table", string.Join(" | ", rows[0]) + "\n" + string.Join("\n", rows.Skip(r).Take(end - r).Select(row => string.Join(" | ", row))),
                new(RowStart: r, RowEnd: end - 1)));
        }
    }

    static void SheetProfiles(List<ContextChunk> chunks, List<string> notes, CancellationToken ct)
    {
        foreach (var sheet in chunks.Where(c => c.Type == "table" && c.Loc.Sheet is not null).GroupBy(c => c.Loc.Sheet).ToArray())
        {
            var rows = sheet.Where(c => c.Cells is not null).SelectMany(c => c.Cells!).Select(row => row.ToArray()).Take(MaxProfileRows + 1).ToArray();
            DataProfile(rows, chunks, notes, ct, sheet.Key);
        }
        notes.Add("Sheet profiles treat the first nonempty row as column names. Empty rows and display formatting are not inferred.");
    }

    static async Task ParquetDataAsync(string path, List<ContextChunk> chunks, List<string> notes, CancellationToken ct)
    {
        if (new FileInfo(path).Length > MaxXmlBytes) throw new ToolException("The Parquet file exceeds the 64 MB context limit.");
        await using var reader = await Parquet.ParquetReader.CreateAsync(path, cancellationToken: ct).ConfigureAwait(false);
        var fields = reader.Schema.GetDataFields();
        if (fields.Length > MaxProfileColumns || reader.RowGroupCount > 1000)
            throw new ToolException("The Parquet file exceeds the context column or row-group limit.");
        var rows = new List<string[]> { fields.Select(f => f.Name).ToArray() };
        long decodedCharacters = 0;
        long uncompressedBytes = 0;
        for (int g = 0; g < reader.RowGroupCount; g++)
        {
            ct.ThrowIfCancellationRequested();
            using var group = reader.OpenRowGroupReader(g);
            if (group.RowCount < 0 || group.RowCount > MaxProfileRows || group.RowCount + rows.Count - 1 > MaxProfileRows)
                throw new ToolException("The Parquet file has more than 100000 rows.");
            if ((group.RowCount + rows.Count - 1) * fields.Length > 2_000_000)
                throw new ToolException("The Parquet file exceeds the 2 million cell context limit.");
            int count = (int)group.RowCount;
            var columns = new string[fields.Length][];
            for (int c = 0; c < fields.Length; c++)
            {
                var field = fields[c];
                var metadata = group.GetMetadata(field);
                if (metadata?.MetaData is not { } columnMetadata || columnMetadata.TotalUncompressedSize < 0)
                    throw new ToolException("The Parquet column has no valid decoded-size metadata.");
                uncompressedBytes += columnMetadata.TotalUncompressedSize;
                if (uncompressedBytes < 0 || uncompressedBytes > 64L * 1024 * 1024)
                    throw new ToolException("The Parquet columns exceed the 64 MB decoded context limit.");
                var type = Nullable.GetUnderlyingType(field.ClrType) ?? field.ClrType;
                columns[c] = type == typeof(string) || type == typeof(ReadOnlyMemory<char>) ? await ReadStrings(field) : type == typeof(int) ? await Read<int>(field)
                    : type == typeof(long) ? await Read<long>(field) : type == typeof(double) ? await Read<double>(field)
                    : type == typeof(float) ? await Read<float>(field) : type == typeof(decimal) ? await Read<decimal>(field)
                    : type == typeof(bool) ? await Read<bool>(field) : type == typeof(DateTime) ? await Read<DateTime>(field)
                    : type == typeof(DateTimeOffset) ? await Read<DateTimeOffset>(field)
                    : throw new ToolException($"Parquet column '{field.Name}' has an unsupported nested or binary type ({type.FullName}).");
                decodedCharacters += columns[c].Sum(value => (long)value.Length);
                if (decodedCharacters > 16L * 1024 * 1024)
                    throw new ToolException("The Parquet values exceed the 16 million character context limit.");
            }
            for (int r = 0; r < count; r++) rows.Add(columns.Select(col => col[r]).ToArray());

            async Task<string[]> ReadStrings(Parquet.Schema.DataField field)
            {
                var values = new string?[count];
                await group.ReadAsync(field, values.AsMemory(), cancellationToken: ct).ConfigureAwait(false);
                if (values.Any(v => v?.Length > 64 * 1024)) throw new ToolException("A Parquet cell exceeds the context text limit.");
                return values.Select(v => v ?? "").ToArray();
            }

            async Task<string[]> Read<T>(Parquet.Schema.DataField field) where T : struct
            {
                var values = new T?[count];
                await group.ReadAsync<T>(field, values.AsMemory(), cancellationToken: ct).ConfigureAwait(false);
                var result = new string[count];
                for (int r = 0; r < count; r++)
                {
                    if (values[r] is not { } value) { result[r] = ""; continue; }
                    result[r] = value is IFormattable formattable ? formattable.ToString(null, CultureInfo.InvariantCulture) ?? "" : value.ToString() ?? "";
                    if (result[r].Length > 64 * 1024) throw new ToolException("A Parquet cell exceeds the context text limit.");
                }
                return result;
            }
        }
        DataProfile(rows, chunks, notes, ct);
        for (int r = 1; r < rows.Count && chunks.Count <= MaxChunks; r += CsvRowsPerChunk)
        {
            int end = Math.Min(rows.Count, r + CsvRowsPerChunk);
            chunks.Add(new("table", string.Join(" | ", rows[0]) + "\n" + string.Join("\n", rows.Skip(r).Take(end - r).Select(row => string.Join(" | ", row))),
                new(RowStart: r, RowEnd: end - 1)));
        }
    }
}
