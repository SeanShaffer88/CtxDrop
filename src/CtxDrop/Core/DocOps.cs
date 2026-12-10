using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CtxDrop.Core;

/// <summary>Writes a PDF with one JPEG image per page (no extra libraries: JPEG data embeds as-is).</summary>
public static class PdfWriter
{
    public sealed record Page(byte[] Jpeg, int Width, int Height, double DpiX, double DpiY);

    /// <summary>Page size follows the image's DPI (96 when unknown), so photos print at their real size.</summary>
    public static void Write(Stream output, IReadOnlyList<Page> pages)
    {
        if (pages.Count == 0) throw new ArgumentException("No pages", nameof(pages));
        using var writer = new PdfPageWriter(output, pages.Count);
        foreach (var p in pages) writer.AddPage(p);
        writer.Finish();
    }

    internal static double Pt(int px, double dpi) => px * 72.0 / (dpi is > 1 and < 10000 ? dpi : 96);
    internal static string N(double v) => Math.Round(v, 2).ToString("0.##", CultureInfo.InvariantCulture);
}

/// <summary>
/// <see cref="PdfWriter"/> one page at a time: each page's objects are written as it is added and only its
/// offsets are kept, so a batch of large photos never has more than one image (and its JPEG) in memory.
/// The bytes are exactly what <see cref="PdfWriter.Write"/> produces for the same pages.
/// </summary>
public sealed class PdfPageWriter : IDisposable
{
    readonly Stream _output;
    readonly BinaryWriter _w;
    readonly List<long> _offsets = [];
    readonly int _count;
    int _written;

    public PdfPageWriter(Stream output, int pageCount)
    {
        if (pageCount <= 0) throw new ArgumentException("No pages", nameof(pageCount));
        _output = output;
        _count = pageCount;
        _w = new BinaryWriter(output, Encoding.Latin1, leaveOpen: true);
        Raw("%PDF-1.4\n%âãÏÓ\n");
        // 1 catalog, 2 page tree, then per page: page, image, content.
        Begin(); Raw("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        var kids = string.Join(" ", Enumerable.Range(0, pageCount).Select(i => $"{3 + i * 3} 0 R"));
        Begin(); Raw($"<< /Type /Pages /Kids [{kids}] /Count {pageCount} >>\nendobj\n");
    }

    void Raw(string s) => _w.Write(Encoding.Latin1.GetBytes(s));
    void Begin() { _w.Flush(); _offsets.Add(_output.Position); Raw($"{_offsets.Count} 0 obj\n"); }

    public void AddPage(PdfWriter.Page p)
    {
        if (_written >= _count) throw new InvalidOperationException("More pages than the count given.");
        int i = _written++;
        double pw = PdfWriter.Pt(p.Width, p.DpiX), ph = PdfWriter.Pt(p.Height, p.DpiY);
        int page = 3 + i * 3, img = page + 1, content = page + 2;
        var draw = Encoding.Latin1.GetBytes($"q {PdfWriter.N(pw)} 0 0 {PdfWriter.N(ph)} 0 0 cm /Im0 Do Q\n");

        Begin();
        Raw($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PdfWriter.N(pw)} {PdfWriter.N(ph)}] " +
            $"/Resources << /XObject << /Im0 {img} 0 R >> >> /Contents {content} 0 R >>\nendobj\n");
        Begin();
        Raw($"<< /Type /XObject /Subtype /Image /Width {p.Width} /Height {p.Height} /ColorSpace /DeviceRGB " +
            $"/BitsPerComponent 8 /Filter /DCTDecode /Length {p.Jpeg.Length} >>\nstream\n");
        _w.Write(p.Jpeg);
        Raw("\nendstream\nendobj\n");
        Begin();
        Raw($"<< /Length {draw.Length} >>\nstream\n");
        _w.Write(draw);
        Raw("endstream\nendobj\n");
    }

    public void Finish()
    {
        if (_written != _count) throw new InvalidOperationException($"Only {_written} of {_count} pages were added.");
        _w.Flush();
        long xref = _output.Position;
        var sb = new StringBuilder($"xref\n0 {_offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in _offsets) sb.Append(CultureInfo.InvariantCulture, $"{o:D10} 00000 n \n");
        sb.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {_offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        Raw(sb.ToString());
        _w.Flush();
    }

    public void Dispose() => _w.Dispose();
}

/// <summary>SubRip (.srt) ⇄ WebVTT (.vtt).</summary>
public static partial class Subtitles
{
    [GeneratedRegex(@"(\d{1,2}:)?(\d{1,2}):(\d{2})[.,](\d{1,3})")]
    private static partial Regex Stamp();

    public static string SrtToVtt(string srt)
    {
        var sb = new StringBuilder("WEBVTT\n\n");
        foreach (var block in Blocks(srt))
        {
            var lines = block.ToList();
            int t = lines.FindIndex(l => l.Contains("-->", StringComparison.Ordinal));
            if (t < 0) continue;
            sb.Append(Retime(lines[t], ".")).Append('\n');
            foreach (var l in lines.Skip(t + 1)) sb.Append(l).Append('\n');
            sb.Append('\n');
        }
        return sb.ToString();
    }

    public static string VttToSrt(string vtt)
    {
        var sb = new StringBuilder();
        int n = 0;
        foreach (var block in Blocks(vtt))
        {
            var lines = block.ToList();
            int t = lines.FindIndex(l => l.Contains("-->", StringComparison.Ordinal));
            if (t < 0) continue; // WEBVTT header, NOTE, STYLE and REGION blocks
            // VTT cue settings ("align:start") follow the end time; SRT has none.
            var timing = Retime(lines[t], ",");
            sb.Append(++n).Append('\n').Append(timing).Append('\n');
            foreach (var l in lines.Skip(t + 1)) sb.Append(StripVttTags(l)).Append('\n');
            sb.Append('\n');
        }
        return sb.ToString();
    }

    static string Retime(string line, string sep)
    {
        var stamps = Stamp().Matches(line);
        if (stamps.Count < 2) return line.Trim();
        string Fix(Match m)
        {
            var h = m.Groups[1].Success ? m.Groups[1].Value.TrimEnd(':') : "0";
            return $"{int.Parse(h, CultureInfo.InvariantCulture):D2}:{int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture):D2}:{m.Groups[3].Value}{sep}{m.Groups[4].Value.PadRight(3, '0')}";
        }
        return $"{Fix(stamps[0])} --> {Fix(stamps[1])}";
    }

    [GeneratedRegex(@"</?(c|v|lang|ruby|rt)(\.[^ >]*)?( [^>]*)?>|<\d{1,2}:\d{2}[^>]*>")]
    private static partial Regex VttOnlyTag();

    static string StripVttTags(string line) => VttOnlyTag().Replace(line, "");

    static IEnumerable<IEnumerable<string>> Blocks(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').TrimStart('﻿').Split('\n');
        var cur = new List<string>();
        foreach (var l in lines)
        {
            if (l.Trim().Length == 0)
            {
                if (cur.Count > 0) { yield return cur; cur = []; }
            }
            else cur.Add(l.TrimEnd());
        }
        if (cur.Count > 0) yield return cur;
    }

    /// <summary>One subtitle cue: its start and end in milliseconds and its text, with formatting tags removed.</summary>
    public sealed record Cue(long StartMs, long EndMs, string Text);

    /// <summary>The cues of an SRT or WebVTT file, in file order. Blocks with no readable times, and empty cues, are left out.</summary>
    public static IEnumerable<Cue> Cues(string text)
    {
        foreach (var block in Blocks(text))
        {
            var lines = block.ToList();
            int t = lines.FindIndex(l => l.Contains("-->", StringComparison.Ordinal));
            if (t < 0 || !TryStampPair(lines[t], out var start, out var end, out _)) continue;
            var body = string.Join("\n", lines.Skip(t + 1).Select(l => CueTag().Replace(StripVttTags(l), "").Trim()).Where(l => l.Length > 0));
            if (body.Length > 0) yield return new Cue(start, Math.Max(start, end), body);
        }
    }

    // SRT and WebVTT style tags (<i>, <b>, <u>, <font …>) and ASS override blocks ({\an8}) that ffmpeg keeps.
    [GeneratedRegex(@"</?(i|b|u|font)( [^>]*)?>|\{\\[^}]*\}")]
    private static partial Regex CueTag();
    /// <summary>The result of a timing shift: the rewritten file, and how many cues
    /// survived or fell before zero and were dropped.</summary>
    public sealed record ShiftResult(string Text, int Kept, int Dropped);

    /// <summary>Moves every SRT cue by <paramref name="seconds"/> (negative = earlier).</summary>
    public static ShiftResult ShiftSrt(string srt, double seconds) => Shift(srt, seconds, vtt: false);

    /// <summary>Moves every WebVTT cue by <paramref name="seconds"/> (negative = earlier).
    /// Header, NOTE, STYLE and REGION blocks pass through untouched, as do cue settings.</summary>
    public static ShiftResult ShiftVtt(string vtt, double seconds) => Shift(vtt, seconds, vtt: true);

    static ShiftResult Shift(string text, double seconds, bool vtt)
    {
        long off = (long)Math.Round(seconds * 1000);
        var sep = vtt ? "." : ",";
        var sb = new StringBuilder();
        int kept = 0, dropped = 0;
        foreach (var block in Blocks(text))
        {
            var lines = block.ToList();
            int t = lines.FindIndex(l => l.Contains("-->", StringComparison.Ordinal));
            if (t < 0 || !TryStampPair(lines[t], out var start, out var end, out var suffix))
            {
                // VTT blocks without a cue (header, NOTE, STYLE, REGION) pass through.
                // SRT has no such blocks; an unreadable one is left out, as in VttToSrt.
                if (vtt)
                {
                    foreach (var l in lines) sb.Append(l).Append('\n');
                    sb.Append('\n');
                }
                continue;
            }
            var newEnd = end + off;
            if (newEnd <= 0) { dropped++; continue; }
            var newStart = Math.Max(0, start + off);
            kept++;
            if (!vtt) sb.Append(kept).Append('\n');
            else for (int i = 0; i < t; i++) sb.Append(lines[i]).Append('\n');
            sb.Append(FormatStamp(newStart, sep)).Append(" --> ").Append(FormatStamp(newEnd, sep)).Append(suffix).Append('\n');
            foreach (var l in lines.Skip(t + 1)) sb.Append(l).Append('\n');
            sb.Append('\n');
        }
        return new ShiftResult(sb.ToString(), kept, dropped);
    }

    /// <summary>Reads the two stamps of a timing line as milliseconds; the text after
    /// the second stamp (WebVTT cue settings) comes back as the suffix.</summary>
    static bool TryStampPair(string line, out long start, out long end, out string suffix)
    {
        start = end = 0;
        suffix = "";
        var stamps = Stamp().Matches(line);
        if (stamps.Count < 2) return false;
        if (!StampMs(stamps[0], out start) || !StampMs(stamps[1], out end)) return false;
        suffix = line[(stamps[1].Index + stamps[1].Length)..];
        return true;
    }

    static bool StampMs(Match m, out long ms)
    {
        ms = 0;
        var h = m.Groups[1].Success ? m.Groups[1].Value.TrimEnd(':') : "0";
        if (!long.TryParse(h, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hh)
            || !long.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mm)
            || !long.TryParse(m.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ss))
            return false;
        ms = ((hh * 60 + mm) * 60 + ss) * 1000
            + long.Parse(m.Groups[4].Value.PadRight(3, '0'), CultureInfo.InvariantCulture);
        return true;
    }

    static string FormatStamp(long ms, string sep)
    {
        var t = TimeSpan.FromMilliseconds(ms);
        return $"{(int)t.TotalHours:D2}:{t.Minutes:D2}:{t.Seconds:D2}{sep}{t.Milliseconds:D3}";
    }
}

/// <summary>JSON formatting and CSV ⇄ JSON.</summary>
public static class DataOps
{
    static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static JsonNode ParseJson(string text)
    {
        try { return JsonNode.Parse(text.TrimStart('﻿'), documentOptions: Lenient) ?? throw new ToolException("The file is empty JSON (null)."); }
        catch (JsonException ex) { throw new ToolException($"Not valid JSON: {ex.Message}"); }
    }

    public static string Pretty(string json) =>
        ParseJson(json).ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n";

    public static string Minify(string json) =>
        ParseJson(json).ToJsonString(new JsonSerializerOptions { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    /// <summary>The delimiter that splits the header line into the most fields: comma, semicolon, tab or pipe.</summary>
    public static char GuessDelimiter(string text)
    {
        var first = text.TrimStart('﻿').Split('\n')[0];
        return new[] { ',', ';', '\t', '|' }.OrderByDescending(d => ParseCsv(first, d).FirstOrDefault()?.Count ?? 0).First();
    }

    /// <summary>RFC 4180 records: quoted fields may hold the delimiter, doubled quotes and line breaks.</summary>
    public static List<List<string>> ParseCsv(string text, char delim)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool quoted = false, any = false;
        text = text.TrimStart('﻿');
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (quoted)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else quoted = false;
                }
                else field.Append(ch);
                continue;
            }
            if (ch == '"' && field.Length == 0) { quoted = true; any = true; }
            else if (ch == delim) { row.Add(field.ToString()); field.Clear(); any = true; }
            else if (ch is '\n' or '\r')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                if (any || field.Length > 0) { row.Add(field.ToString()); rows.Add(row); }
                row = []; field.Clear(); any = false;
            }
            else { field.Append(ch); any = true; }
        }
        if (any || field.Length > 0) { row.Add(field.ToString()); rows.Add(row); }
        return rows;
    }

    /// <summary>First row is the header; each further row becomes an object. Numbers and true/false stay strings (no guessing).</summary>
    public static string CsvToJson(string text)
    {
        var rows = ParseCsv(text, GuessDelimiter(text));
        if (rows.Count == 0) throw new ToolException("The CSV file has no rows.");
        var header = rows[0].Select((h, i) => string.IsNullOrWhiteSpace(h) ? $"column{i + 1}" : h.Trim()).ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < header.Count; i++)
        {
            var name = header[i];
            for (int n = 2; !seen.Add(name); n++) name = $"{header[i]}_{n}";
            header[i] = name;
        }
        var arr = new JsonArray();
        foreach (var r in rows.Skip(1))
        {
            var o = new JsonObject();
            for (int i = 0; i < Math.Max(header.Count, r.Count); i++)
                o[i < header.Count ? header[i] : $"column{i + 1}"] = i < r.Count ? r[i] : "";
            arr.Add(o);
        }
        return arr.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n";
    }

    /// <summary>An array of objects (or one object) becomes rows; nested values are written as JSON text.</summary>
    public static string JsonToCsv(string json)
    {
        var node = ParseJson(json);
        var rows = node switch
        {
            JsonArray a => a.ToList(),
            JsonObject o when o.Count == 1 && o.First().Value is JsonArray inner => inner.ToList(),
            JsonObject o => [o],
            _ => throw new ToolException("The file must contain a JSON array of objects."),
        };
        var cols = new List<string>();
        foreach (var r in rows)
        {
            if (r is not JsonObject o) throw new ToolException("Every item in the array must be an object.");
            foreach (var k in o.Select(kv => kv.Key)) if (!cols.Contains(k)) cols.Add(k);
        }
        var sb = new StringBuilder();
        sb.AppendJoin(',', cols.Select(Quote)).Append("\r\n");
        foreach (JsonObject o in rows.Cast<JsonObject>())
            sb.AppendJoin(',', cols.Select(c => Quote(Cell(o[c])))).Append("\r\n");
        return sb.ToString();
    }

    static string Cell(JsonNode? v) => v switch
    {
        null => "",
        JsonValue jv when jv.TryGetValue<string>(out var s) => s,
        JsonValue jv => jv.ToJsonString(),
        _ => v.ToJsonString(),
    };

    static string Quote(string s) =>
        s.IndexOfAny([',', '"', '\n', '\r']) >= 0 || s.StartsWith(' ') || s.EndsWith(' ') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
}

/// <summary>Text encodings and line endings.</summary>
public static class TextOps
{
    static TextOps() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>Largest file the text actions read. They hold the whole text in memory several times over.</summary>
    public const long MaxFileBytes = 64L * 1024 * 1024;

    /// <summary>
    /// Largest file the line-based actions (line endings, UTF-8 conversion, line operations, counts) take.
    /// Above <see cref="MaxFileBytes"/> they stream instead of reading (see <see cref="TextStream"/>), so the
    /// bound is a safety valve against absurd inputs, not a memory limit: 1 TiB.
    /// </summary>
    public const long MaxStreamFileBytes = 1L << 40;

    /// <summary>Reads a file for a text action, refusing one over <see cref="MaxFileBytes"/> before reading it.</summary>
    public static async Task<byte[]> ReadFileAsync(string path, CancellationToken ct)
    {
        long size = new FileInfo(path).Length;
        if (size > MaxFileBytes)
            throw new ToolException(string.Format(CultureInfo.InvariantCulture,
                "{0} is too large for this action ({1}; the limit is {2}).", Path.GetFileName(path), Fmt.Bytes(size), Fmt.Bytes(MaxFileBytes)));
        return await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
    }

    /// <summary>BOM first, then strict UTF-8, then the system's legacy ANSI code page.</summary>
    public static (string Text, string Encoding) Decode(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return (Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3), "UTF-8 with BOM");
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return (Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2), "UTF-16 LE");
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return (Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2), "UTF-16 BE");
        try { return (new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes), "UTF-8"); }
        catch (DecoderFallbackException) { }
        var ansi = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.ANSICodePage);
        return (ansi.GetString(bytes), ansi.WebName);
    }

    public static string LineEndings(string text, string newline) =>
        text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", newline);

    public static string Describe(string text)
    {
        int crlf = 0, lf = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n') { if (i > 0 && text[i - 1] == '\r') crlf++; else lf++; }
        }
        return crlf > 0 && lf > 0 ? "mixed" : crlf > 0 ? "CRLF" : lf > 0 ? "LF" : "none";
    }
}
