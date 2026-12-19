using System.Text;

namespace CtxDrop.Core;

internal static partial class Handlers
{
    internal static Task CsvToTsv(JobContext context, CancellationToken ct) =>
        ConvertDelimited(context, ',', '\t', "\n", ".tsv", ct);

    internal static Task TsvToCsv(JobContext context, CancellationToken ct) =>
        ConvertDelimited(context, '\t', ',', "\r\n", ".csv", ct);

    static async Task ConvertDelimited(JobContext context, char from, char to, string recordEnding, string extension, CancellationToken ct)
    {
        string source = await ReadPlainTextForConversion(context, ct, from == ',' ? "CSV" : "TSV").ConfigureAwait(false);
        string converted = RewriteDelimited(source, from, to, recordEnding, ct);
        await WriteText(context.NewOutput(extension, "_converted"), converted, ct).ConfigureAwait(false);
    }

    internal const int DelimitedMaxRows = 100_000;
    internal const int DelimitedMaxCells = 1_000_000;
    internal const int DelimitedMaxColumns = 16_384;
    internal const int DelimitedMaxOutputBytes = 16 * 1024 * 1024;

    // TSV uses tab delimiters with the same double-quote rules as CSV. A TSV
    // consumer that does not support quoted fields cannot read all outputs.
    internal static string RewriteDelimited(string source, char from, char to, string recordEnding, CancellationToken ct) =>
        RenderDelimitedRows(EnumerateDelimitedRows(source, from, ct), to, recordEnding, ct);

    internal static IReadOnlyList<string[]> ParseDelimitedRows(string source, char delimiter, CancellationToken ct) =>
        EnumerateDelimitedRows(source, delimiter, ct).ToList();

    static IEnumerable<string[]> EnumerateDelimitedRows(string source, char delimiter, CancellationToken ct)
    {
        ValidateDelimitedSeparator(delimiter);
        ct.ThrowIfCancellationRequested();
        if (source.Length > PlainTextConversionMaxBytes)
            throw new ToolException("The delimited text is too large. Use an input file that is 4 MiB or smaller.");

        var fields = new List<string>();
        var cell = new StringBuilder();
        DelimitedField state = DelimitedField.Start;
        int completedRecords = 0, completedCells = 0;
        bool recordPending = false;

        void ReadField()
        {
            if (fields.Count == DelimitedMaxColumns || completedCells == DelimitedMaxCells)
                throw DelimitedTableTooLarge();
            completedCells++;
            fields.Add(cell.ToString());
            cell.Clear();
            state = DelimitedField.Start;
        }

        string[] EndRecord()
        {
            if (++completedRecords > DelimitedMaxRows) throw DelimitedTableTooLarge();
            ReadField();
            string[] result = fields.ToArray();
            fields.Clear();
            recordPending = false;
            return result;
        }

        ToolException Malformed() =>
            new($"Malformed delimited text at record {completedRecords + 1}, field {fields.Count + 1}. Check the quotation marks. No output was saved.");

        int scanned = 0;
        for (int i = 0; i < source.Length; i++)
        {
            if ((scanned++ & 0xfff) == 0) ct.ThrowIfCancellationRequested();
            char ch = source[i];
            if (char.IsControl(ch) && ch is not ('\r' or '\n' or '\t'))
                throw UnsupportedDelimitedControl();
            recordPending = true;

            if (state == DelimitedField.Quoted)
            {
                if (ch != '"') cell.Append(ch);
                else if (i + 1 < source.Length && source[i + 1] == '"') { cell.Append('"'); i++; }
                else state = DelimitedField.Closed;
                continue;
            }

            if (ch == delimiter)
                ReadField();
            else if (ch is '\r' or '\n')
            {
                if (ch == '\r' && i + 1 < source.Length && source[i + 1] == '\n') i++;
                yield return EndRecord();
            }
            else if (state == DelimitedField.Closed) throw Malformed();
            else if (state == DelimitedField.Start && ch == '"') state = DelimitedField.Quoted;
            else if (ch == '"') throw Malformed();
            else
            {
                cell.Append(ch);
                state = DelimitedField.Bare;
            }
        }

        if (state == DelimitedField.Quoted) throw Malformed();
        if (recordPending) yield return EndRecord();
        ct.ThrowIfCancellationRequested();
    }

    internal static string RenderDelimitedRows(IEnumerable<IReadOnlyList<string>> rows, char delimiter, string newLine, CancellationToken ct)
    {
        ValidateDelimitedSeparator(delimiter);
        if (newLine is not ("\n" or "\r\n")) throw new ArgumentException("Use LF or CRLF.", nameof(newLine));
        ct.ThrowIfCancellationRequested();

        var output = new StringBuilder();
        int rowCount = 0, cellCount = 0, byteCount = 0;
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            if (++rowCount > DelimitedMaxRows || row.Count > DelimitedMaxColumns ||
                row.Count > DelimitedMaxCells - cellCount)
                throw DelimitedTableTooLarge();
            if (row.Count == 0)
                throw new ToolException("A delimited record must contain at least one field. No output was saved.");
            cellCount += row.Count;

            for (int column = 0; column < row.Count; column++)
            {
                var value = row[column];
                if (value.Length > DelimitedMaxOutputBytes - byteCount) throw DelimitedOutputTooLarge();
                bool quote = false;
                int quotes = 0;
                for (int i = 0; i < value.Length; i++)
                {
                    if ((i & 0xfff) == 0) ct.ThrowIfCancellationRequested();
                    char ch = value[i];
                    if (char.IsControl(ch) && ch is not ('\r' or '\n' or '\t'))
                        throw UnsupportedDelimitedControl();
                    if (ch == '"') quotes++;
                    quote |= ch == delimiter || ch is '"' or '\r' or '\n' or '\t';
                }
                int columnsAfterFirst = column == 0 ? 0 : 1;
                int fieldBytes;
                try { fieldBytes = StrictMarkdownUtf8.GetByteCount(value); }
                catch (EncoderFallbackException)
                {
                    throw new ToolException("A delimited field contains invalid Unicode. No output was saved.");
                }
                byteCount += fieldBytes + quotes + (quote ? 2 : 0) + columnsAfterFirst;
                if (byteCount > DelimitedMaxOutputBytes) throw DelimitedOutputTooLarge();

                if (column != 0) output.Append(delimiter);
                if (!quote) output.Append(value);
                else
                {
                    output.Append('"');
                    for (int i = 0; i < value.Length; i++)
                    {
                        if ((i & 0xfff) == 0) ct.ThrowIfCancellationRequested();
                        if (value[i] == '"') output.Append('"');
                        output.Append(value[i]);
                    }
                    output.Append('"');
                }
            }

            byteCount += newLine.Length;
            if (byteCount > DelimitedMaxOutputBytes) throw DelimitedOutputTooLarge();
            output.Append(newLine);
        }
        ct.ThrowIfCancellationRequested();
        return output.ToString();
    }

    static void ValidateDelimitedSeparator(char delimiter)
    {
        if (delimiter is not (',' or '\t')) throw new ArgumentException("Use a comma or tab delimiter.", nameof(delimiter));
    }

    static ToolException DelimitedTableTooLarge() =>
        new("The delimited table exceeds the limit of 100,000 records, 16,384 fields per record, or 1,000,000 fields in total. No output was saved.");

    static ToolException DelimitedOutputTooLarge() =>
        new("The delimited output exceeds 16 MiB. Use a smaller table. No output was saved.");

    static ToolException UnsupportedDelimitedControl() =>
        new("The delimited table contains unsupported control characters. No output was saved.");

    enum DelimitedField { Start, Bare, Quoted, Closed }
}
