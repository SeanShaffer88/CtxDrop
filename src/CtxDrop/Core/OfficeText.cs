using System.Text;
using System.Xml;

namespace CtxDrop.Core;

/// <summary>
/// Plain text from LibreOffice's flat OpenDocument XML, for comparing spreadsheets, slides and PDFs.
/// Spreadsheets (.fods): every sheet, one CSV-style line per row. Drawings (.fodg from a PDF,
/// .fodp from slides): each page's text in reading order, rebuilt from the text boxes' positions.
/// The XML comes from LibreOffice but describes the user's file, so it's read with DTDs and external
/// resources off, and the output is capped.
/// </summary>
public static class OfficeText
{
    const string TableNs = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    const string TextNs = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    const string DrawNs = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    const string SvgNs = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    const string OfficeNs = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    const string PresentationNs = "urn:oasis:names:tc:opendocument:xmlns:presentation:1.0";

    /// <summary>Runs of identical rows (including empty ones) longer than this are summarized in one line.</summary>
    public const int MaxRepeat = 1000;

    /// <summary>Thrown when the text would exceed the caller's limit.</summary>
    public sealed class TooLargeException() : Exception("The text is too large.");

    static XmlReader Open(TextReader xml) => XmlReader.Create(xml, new XmlReaderSettings
    {
        DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true,
    });

    sealed class Output(long maxChars)
    {
        public readonly StringBuilder Sb = new();
        public void Line(string s)
        {
            if (Sb.Length + s.Length + 1 > maxChars) throw new TooLargeException();
            Sb.Append(s).Append('\n');
        }
    }

    // ── Spreadsheets ────────────────────────────────────────────────────────────────────────────

    /// <summary>Every sheet as "[Sheet name]" followed by its rows; trailing empty cells and rows are dropped.</summary>
    public static string Spreadsheet(TextReader xml, long maxChars)
    {
        var o = new Output(maxChars);
        using var r = Open(xml);
        long pendingEmpty = 0;
        bool inBody = false;
        while (r.Read())
        {
            if (r.NodeType != XmlNodeType.Element) continue;
            if (r.LocalName == "body" && r.NamespaceURI == OfficeNs) { inBody = true; continue; }
            if (!inBody || r.NamespaceURI != TableNs) continue;
            if (r.LocalName == "table")
            {
                pendingEmpty = 0;
                o.Line("[" + (r.GetAttribute("name", TableNs) ?? "Sheet") + "]");
            }
            else if (r.LocalName == "table-row")
            {
                long repeat = Count(r.GetAttribute("number-rows-repeated", TableNs));
                var cells = ReadRow(r);
                if (cells.Count == 0) { pendingEmpty += repeat; continue; }
                Repeat(o, "", pendingEmpty, "empty rows");
                pendingEmpty = 0;
                Repeat(o, string.Join(',', cells.Select(Csv)), repeat, "identical rows");
            }
        }
        return o.Sb.ToString();
    }

    /// <summary>The row's cell texts, trailing empty cells removed. Leaves the reader on the row's end.</summary>
    static List<string> ReadRow(XmlReader r)
    {
        var cells = new List<string>();
        if (r.IsEmptyElement) return cells;
        long pending = 0;
        using var row = r.ReadSubtree();
        row.Read();
        while (row.Read())
        {
            if (row.NodeType != XmlNodeType.Element || row.NamespaceURI != TableNs
                || (row.LocalName != "table-cell" && row.LocalName != "covered-table-cell")) continue;
            long repeat = Count(row.GetAttribute("number-columns-repeated", TableNs));
            var text = row.IsEmptyElement ? "" : ReadParagraphs(row, " ");
            if (text.Length == 0) { pending += repeat; continue; }
            for (long i = 0; i < Math.Min(pending, MaxRepeat); i++) cells.Add("");
            pending = 0;
            for (long i = 0; i < Math.Min(repeat, MaxRepeat); i++) cells.Add(text);
        }
        return cells;
    }

    static void Repeat(Output o, string line, long times, string what)
    {
        if (times <= MaxRepeat) { for (long i = 0; i < times; i++) o.Line(line); return; }
        if (line.Length > 0) o.Line(line);
        o.Line(string.Format(System.Globalization.CultureInfo.InvariantCulture, "({0:N0} {1})", times - (line.Length > 0 ? 1 : 0), what));
    }

    static long Count(string? s) => long.TryParse(s, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n > 0 ? n : 1;

    static string Csv(string s) =>
        s.Length > 0 && (s.IndexOfAny([',', '"', '\n', '\r']) >= 0 || char.IsWhiteSpace(s[0]) || char.IsWhiteSpace(s[^1]))
            ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    // ── Drawings: PDF pages and slides ──────────────────────────────────────────────────────────

    sealed record Box(double X, double Y, double W, double H, List<string> Lines);

    /// <summary>
    /// Each page as "[<paramref name="pageLabel"/> N]" followed by its text in reading order: top to bottom,
    /// boxes on the same line joined left to right. Speaker notes and master-page furniture are left out.
    /// </summary>
    public static string Drawing(TextReader xml, string pageLabel, long maxChars)
    {
        var o = new Output(maxChars);
        using var r = Open(xml);
        bool inBody = false, advance = true;
        int page = 0, pageDepth = -1;
        List<Box>? boxes = null;
        while (true)
        {
            if (advance && !r.Read()) break;
            advance = true;
            if (r.NodeType == XmlNodeType.EndElement && boxes != null && r.Depth == pageDepth && r.LocalName == "page")
            {
                EmitPage(o, pageLabel, page, boxes);
                boxes = null;
                continue;
            }
            if (r.NodeType != XmlNodeType.Element) continue;
            if (r.LocalName == "body" && r.NamespaceURI == OfficeNs) { inBody = true; continue; }
            if (!inBody) continue;
            if (r.LocalName == "page" && r.NamespaceURI == DrawNs)
            {
                page++;
                if (r.IsEmptyElement) EmitPage(o, pageLabel, page, []);
                else { boxes = []; pageDepth = r.Depth; }
                continue;
            }
            if (boxes == null) continue;
            if (r.LocalName == "notes" && r.NamespaceURI == PresentationNs) { r.Skip(); advance = false; continue; }
            var y = r.GetAttribute("y", SvgNs);
            if (y == null || r.IsEmptyElement) continue;
            double x = Length(r.GetAttribute("x", SvgNs)), w = Length(r.GetAttribute("width", SvgNs)), h = Length(r.GetAttribute("height", SvgNs));
            var lines = ReadParagraphs(r, "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            if (lines.Count > 0) boxes.Add(new Box(x, Length(y), w, h, lines));
        }
        return o.Sb.ToString();
    }

    static void EmitPage(Output o, string label, int page, List<Box> boxes)
    {
        o.Line(string.Format(System.Globalization.CultureInfo.InvariantCulture, "[{0} {1}]", label, page));
        var rows = new List<List<Box>>();
        foreach (var b in boxes.OrderBy(b => b.Y).ThenBy(b => b.X))
        {
            // Single-line boxes whose vertical middles are within half a line of each other share a row.
            var last = rows.Count > 0 ? rows[^1] : null;
            if (last != null && b.Lines.Count == 1 && last.All(x => x.Lines.Count == 1)
                && Math.Abs(Mid(b) - Mid(last[0])) <= Math.Max(0.05, 0.5 * Math.Max(b.H, last[0].H)))
                last.Add(b);
            else rows.Add([b]);
        }
        foreach (var row in rows)
        {
            if (row.Count == 1 && row[0].Lines.Count > 1) { foreach (var l in row[0].Lines) o.Line(l); continue; }
            var sb = new StringBuilder();
            Box? prev = null;
            foreach (var b in row.OrderBy(b => b.X))
            {
                // Fragments of one word sit edge to edge; a visible gap means a space.
                if (prev != null && b.X - (prev.X + prev.W) > 0.12 * Math.Max(b.H, prev.H)) sb.Append(' ');
                sb.Append(b.Lines[0]);
                prev = b;
            }
            o.Line(sb.ToString());
        }
    }

    static double Mid(Box b) => b.Y + b.H / 2;

    /// <summary>Length in cm from an ODF measure such as "2.54cm", "1in", "10mm", "12pt".</summary>
    public static double Length(string? s)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        int i = 0;
        while (i < s.Length && (char.IsDigit(s[i]) || s[i] is '.' or '-' or '+' or 'e' or 'E')) i++;
        if (!double.TryParse(s.AsSpan(0, i), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) return 0;
        return s[i..] switch { "mm" => v / 10, "in" => v * 2.54, "pt" => v * 2.54 / 72, "pc" => v * 2.54 / 6, "px" => v * 2.54 / 96, _ => v };
    }

    // ── Text content ────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The text of the current element's paragraphs and headings, joined by <paramref name="separator"/>.
    /// Reads to the element's end tag.
    /// </summary>
    static string ReadParagraphs(XmlReader r, string separator)
    {
        if (r.IsEmptyElement) return "";
        var paras = new List<string>();
        StringBuilder? cur = null;
        int depth = r.Depth;
        bool advance = true;
        while (true)
        {
            if (advance && !r.Read()) break;
            advance = true;
            if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) break;
            if (r.NodeType == XmlNodeType.Element && r.NamespaceURI == TextNs)
            {
                switch (r.LocalName)
                {
                    case "p" or "h":
                        if (cur != null) paras.Add(cur.ToString());
                        cur = r.IsEmptyElement ? null : new StringBuilder();
                        break;
                    case "s": cur?.Append(' ', (int)Math.Min(Count(r.GetAttribute("c", TextNs)), 100)); break;
                    case "tab": cur?.Append('\t'); break;
                    case "line-break": cur?.Append(' '); break;
                    // Footnotes and change-tracking records aren't part of the visible line.
                    case "note" or "tracked-changes": r.Skip(); advance = false; break;
                }
            }
            else if (r.NodeType is XmlNodeType.Text or XmlNodeType.SignificantWhitespace or XmlNodeType.CDATA)
                cur?.Append(r.Value);
            else if (r.NodeType == XmlNodeType.EndElement && r.NamespaceURI == TextNs && r.LocalName is "p" or "h" && cur != null)
            {
                paras.Add(cur.ToString());
                cur = null;
            }
        }
        if (cur != null) paras.Add(cur.ToString());
        return string.Join(separator, paras.Select(p => p.Trim()).Where(p => p.Length > 0));
    }
}
