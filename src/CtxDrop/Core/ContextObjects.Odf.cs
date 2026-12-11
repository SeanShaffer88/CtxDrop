using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace CtxDrop.Core;

/// <summary>
/// OpenDocument extractors (.odt, .ods, .odp and their template and flat-XML forms): content.xml read with XmlReader.
/// Text documents give headings, paragraphs, list items, table rows and comments; spreadsheets give the displayed cell
/// text in groups of 50 rows, cited as cell ranges; presentations give slide titles, text, table rows and speaker notes.
/// </summary>
public static partial class ContextObjects
{
    const string OfficeNs = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    const string TextNs = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    const string TableNs = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    const string DrawNs = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    const string PresNs = "urn:oasis:names:tc:opendocument:xmlns:presentation:1.0";
    const string DcNs = "http://purl.org/dc/elements/1.1/";
    const int MaxRepeat = 1000;

    static readonly HashSet<string> OdtExts = new(StringComparer.OrdinalIgnoreCase) { ".odt", ".ott", ".fodt" };
    static readonly HashSet<string> OdsExts = new(StringComparer.OrdinalIgnoreCase) { ".ods", ".ots", ".fods" };
    static readonly HashSet<string> OdpExts = new(StringComparer.OrdinalIgnoreCase) { ".odp", ".otp", ".fodp" };

    static bool IsOdf(string ext) => OdtExts.Contains(ext) || OdsExts.Contains(ext) || OdpExts.Contains(ext);

    /// <summary>Reads the document content: content.xml in the package, or the whole flat-XML file.</summary>
    internal static void Odf(string path, string ext, List<ContextChunk> chunks, List<string> notes, CancellationToken ct, CellCaptureBudget? capture = null)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, MaxCharactersInDocument = MaxXmlBytes,
        };
        bool flat = ext.StartsWith(".f", StringComparison.OrdinalIgnoreCase);
        using var zip = flat ? null : ZipFile.OpenRead(path);
        Stream stream;
        if (zip is null)
        {
            if (new FileInfo(path).Length > MaxXmlBytes) throw new ToolException("This file is too large.");
            stream = File.OpenRead(path);
        }
        else
        {
            var entry = zip.GetEntry("content.xml") ?? throw new ToolException("This OpenDocument file has no content part.");
            if (entry.Length > MaxXmlBytes) throw new ToolException("The document content is too large.");
            stream = entry.Open();
        }
        using (stream)
        using (var xml = XmlReader.Create(stream, settings))
        {
            xml.MoveToContent();
            if (OdsExts.Contains(ext)) OdsBody(xml, chunks, ct, capture);
            else if (OdpExts.Contains(ext)) OdpBody(xml, chunks, ct);
            else OdtBody(xml, chunks, notes, ct);
        }
    }

    /// <summary>
    /// The text of one text:p or text:h element; the reader ends after the element. Spaces (text:s), tabs and line breaks
    /// are kept; footnotes are left out; comments (office:annotation) go to <paramref name="comments"/>.
    /// </summary>
    static string OdfInline(XmlReader xml, List<string>? comments, OdfChanges? changes = null)
    {
        var sb = new StringBuilder();
        if (xml.IsEmptyElement) { xml.Read(); return ""; }
        int depth = xml.Depth;
        xml.Read();
        while (!xml.EOF && !(xml.NodeType == XmlNodeType.EndElement && xml.Depth == depth))
        {
            if (xml.NodeType is XmlNodeType.Text or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace or XmlNodeType.CDATA)
            {
                sb.Append(xml.Value);
                changes?.Append(xml.Value);
            }
            else if (changes is not null && xml.NodeType == XmlNodeType.Element && xml.NamespaceURI == TextNs && xml.LocalName is "change-start" or "change-end" or "change")
                changes.Mark(xml);
            else if (xml.NodeType == XmlNodeType.Element && xml.NamespaceURI == TextNs && xml.LocalName == "s")
                sb.Append(' ', Math.Clamp(int.TryParse(xml.GetAttribute("c", TextNs), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 1, 1, 1000));
            else if (xml.NodeType == XmlNodeType.Element && xml.NamespaceURI == TextNs && xml.LocalName == "tab") sb.Append('\t');
            else if (xml.NodeType == XmlNodeType.Element && xml.NamespaceURI == TextNs && xml.LocalName == "line-break") sb.Append('\n');
            else if (xml.NodeType == XmlNodeType.Element && xml.NamespaceURI == TextNs && xml.LocalName == "note") { xml.Skip(); continue; }
            else if (xml.NodeType == XmlNodeType.Element && xml.NamespaceURI == OfficeNs && xml.LocalName == "annotation")
            {
                var c = OdfAnnotation(xml);
                if (c.Length > 0) comments?.Add(c);
                continue;
            }
            xml.Read();
        }
        xml.Read();
        return sb.ToString();
    }

    /// <summary>"Author: text" of an office:annotation; the reader ends after the element.</summary>
    static string OdfAnnotation(XmlReader xml)
    {
        if (xml.IsEmptyElement) { xml.Read(); return ""; }
        string author = "";
        var parts = new List<string>();
        int depth = xml.Depth;
        xml.Read();
        while (!xml.EOF && !(xml.NodeType == XmlNodeType.EndElement && xml.Depth == depth))
        {
            if (xml.NodeType == XmlNodeType.Element && xml.NamespaceURI == DcNs && xml.LocalName == "creator") { author = xml.ReadElementContentAsString().Trim(); continue; }
            if (xml.NodeType == XmlNodeType.Element && xml.NamespaceURI == TextNs && xml.LocalName is "p" or "h")
            {
                var t = OdfInline(xml, null).Trim();
                if (t.Length > 0) parts.Add(t);
                continue;
            }
            if (xml.NodeType == XmlNodeType.Element && xml.NamespaceURI == DcNs) { xml.Skip(); continue; }   // the date
            xml.Read();
        }
        xml.Read();
        var text = string.Join(" ", parts);
        return text.Length == 0 ? "" : author.Length > 0 ? $"{author}: {text}" : text;
    }

    static bool Odf(XmlReader x, string ns, string name, XmlNodeType type = XmlNodeType.Element) =>
        x.NodeType == type && x.NamespaceURI == ns && x.LocalName == name;

    // ── Text documents ──────────────────────────────────────────────────────────

    static void OdtBody(XmlReader xml, List<ContextChunk> chunks, List<string> notes, CancellationToken ct)
    {
        int paragraph = 0, table = 0, tableDepth = 0, row = 0, listDepth = 0;
        var cells = new List<string>();
        var cell = new StringBuilder();
        var comments = new List<string>();
        var changes = new OdfChanges();
        bool inBody = false;

        while (!xml.EOF)
        {
            ct.ThrowIfCancellationRequested();
            if (Odf(xml, OfficeNs, "text")) inBody = true;
            if (!inBody) { xml.Read(); continue; }
            if (xml.NodeType == XmlNodeType.Element && xml.NamespaceURI == TextNs && xml.LocalName is "p" or "h")
            {
                bool heading = xml.LocalName == "h";
                int level = int.TryParse(xml.GetAttribute("outline-level", TextNs), NumberStyles.None, CultureInfo.InvariantCulture, out var lv) && lv is >= 1 and <= 10 ? lv : 1;
                var t = OdfInline(xml, comments, changes).Trim();
                changes.Append("\n");   // an insertion over more than one paragraph
                ChunkLocation loc;
                if (tableDepth > 0)
                {
                    if (t.Length > 0) cell.Append(cell.Length > 0 ? " " : "").Append(t);
                    loc = new ChunkLocation(Table: table, Row: row + 1);
                }
                else
                {
                    paragraph++;
                    loc = new ChunkLocation(Paragraph: paragraph);
                    if (t.Length > 0)
                        chunks.Add(heading ? new ContextChunk("heading", t, loc, level) : new ContextChunk(listDepth > 0 ? "list" : "paragraph", t, loc));
                }
                foreach (var c in changes.Pending) chunks.Add(new ContextChunk("change", c, loc));
                if (changes.Pending.Count > 0) changes.Any = true;
                changes.Pending.Clear();
                foreach (var c in comments) chunks.Add(new ContextChunk("comment", c, loc));
                comments.Clear();
                if (chunks.Count > MaxChunks) break;
                continue;
            }
            if (Odf(xml, TextNs, "list") && !xml.IsEmptyElement) listDepth++;
            else if (Odf(xml, TextNs, "list", XmlNodeType.EndElement)) listDepth--;
            else if (Odf(xml, TableNs, "table") && !xml.IsEmptyElement) { if (++tableDepth == 1) { table++; row = 0; } }
            else if (Odf(xml, TableNs, "table", XmlNodeType.EndElement)) tableDepth--;
            else if (tableDepth == 1 && Odf(xml, TableNs, "table-row")) cells.Clear();
            else if (tableDepth == 1 && Odf(xml, TableNs, "table-cell"))
            {
                cell.Clear();
                if (xml.IsEmptyElement) cells.Add("");
            }
            else if (tableDepth == 1 && Odf(xml, TableNs, "table-cell", XmlNodeType.EndElement)) cells.Add(cell.ToString().Trim());
            else if (tableDepth == 1 && Odf(xml, TableNs, "table-row", XmlNodeType.EndElement))
            {
                row++;
                if (cells.Any(c => c.Length > 0))
                    chunks.Add(new ContextChunk("table", string.Join(" | ", cells), new ChunkLocation(Table: table, Row: row)));
            }
            else if (Odf(xml, TextNs, "tracked-changes")) { OdfTrackedChanges(xml, changes); continue; }
            else if (xml.NodeType == XmlNodeType.Element && xml.NamespaceURI == TextNs && xml.LocalName is "change-start" or "change-end" or "change")
                changes.Mark(xml);   // a mark between paragraphs; its chunk goes with the next paragraph
            xml.Read();
        }
        if (changes.Any)
            notes.Add("The text includes tracked insertions and leaves out tracked deletions. Each change is also a \"change\" chunk.");
    }

    /// <summary>
    /// Reads text:tracked-changes: for each changed region, its kind, author and (for a deletion) the deleted text.
    /// The reader ends after the element. Format changes are kept as regions but give no chunk.
    /// </summary>
    static void OdfTrackedChanges(XmlReader xml, OdfChanges changes)
    {
        if (xml.IsEmptyElement) { xml.Read(); return; }
        int depth = xml.Depth;
        string? id = null, kind = null;
        string author = "";
        var deleted = new List<string>();
        xml.Read();
        while (!xml.EOF && !(xml.NodeType == XmlNodeType.EndElement && xml.Depth == depth))
        {
            if (Odf(xml, TextNs, "changed-region"))
            {
                id = xml.GetAttribute("id", TextNs) ?? xml.GetAttribute("id", "http://www.w3.org/XML/1998/namespace");
                kind = null; author = ""; deleted.Clear();
                if (xml.IsEmptyElement) id = null;
            }
            else if (xml.NodeType == XmlNodeType.Element && xml.NamespaceURI == TextNs && xml.LocalName is "insertion" or "deletion" or "format-change")
                kind = xml.LocalName switch { "insertion" => "inserted", "deletion" => "deleted", _ => "format" };
            else if (Odf(xml, OfficeNs, "change-info"))
            {
                // dc:creator and dc:date; a text:p here is a comment on the change, not deleted text.
                using (var info = xml.ReadSubtree())
                    while (info.Read())
                        if (info.NodeType == XmlNodeType.Element && info.NamespaceURI == DcNs && info.LocalName == "creator")
                        { author = info.ReadElementContentAsString().Trim(); break; }
                xml.Skip();
                continue;
            }
            else if (kind == "deleted" && xml.NodeType == XmlNodeType.Element && xml.NamespaceURI == TextNs && xml.LocalName is "p" or "h")
            {
                var d = OdfInline(xml, null).Trim();
                if (d.Length > 0) deleted.Add(d);
                continue;
            }
            else if (Odf(xml, TextNs, "changed-region", XmlNodeType.EndElement))
            {
                if (id is { Length: > 0 } && kind is not null && changes.Regions.Count < MaxChunks)
                    changes.Regions[id] = (kind, author, string.Join(" ", deleted));
                id = null;
            }
            xml.Read();
        }
        xml.Read();
    }

    /// <summary>
    /// Tracked changes of a text document. Insertions are marked in the body by text:change-start and text:change-end;
    /// deletions by text:change at the place of the deleted text, which is kept only in text:tracked-changes.
    /// </summary>
    sealed class OdfChanges
    {
        const int MaxOpen = 100, MaxText = 4000;
        public readonly Dictionary<string, (string Kind, string Author, string Deleted)> Regions = new(StringComparer.Ordinal);
        readonly Dictionary<string, StringBuilder> open = new(StringComparer.Ordinal);
        public readonly List<string> Pending = [];
        public bool Any;

        public void Append(string text)
        {
            foreach (var sb in open.Values)
                if (sb.Length < MaxText) sb.Append(text);
        }

        public void Mark(XmlReader xml)
        {
            var id = xml.GetAttribute("change-id", TextNs) ?? "";
            switch (xml.LocalName)
            {
                case "change-start" when open.Count < MaxOpen: open[id] = new StringBuilder(); break;
                case "change-end" when open.Remove(id, out var sb): Emit(id, sb.ToString()); break;
                case "change": Emit(id, null); break;
            }
        }

        void Emit(string id, string? inserted)
        {
            if (!Regions.TryGetValue(id, out var r)) return;
            string text;
            if (r.Kind == "inserted" && inserted is not null) text = inserted;
            else if (r.Kind == "deleted" && inserted is null) text = r.Deleted;
            else return;
            text = string.Join(" ", text.Split((char[])[' ', '\n', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries)).Trim();
            if (text.Length > MaxText) text = text[..MaxText] + "…";
            if (text.Length > 0) Pending.Add((r.Author.Length > 0 ? r.Author + " " : "") + $"{r.Kind}: \"{text}\"");
        }
    }

    // ── Spreadsheets ────────────────────────────────────────────────────────────

    static void OdsBody(XmlReader xml, List<ContextChunk> chunks, CancellationToken ct, CellCaptureBudget? capture)
    {
        var group = new List<(int Row, SortedDictionary<int, string> Cells)>();
        string sheet = "";
        int rowNumber = 0, col = 0, rowRepeat = 1, colRepeat = 1, tableDepth = 0, sheets = 0;
        SortedDictionary<int, string>? row = null;
        var cellText = new StringBuilder();

        while (!xml.EOF)
        {
            ct.ThrowIfCancellationRequested();
            if (Odf(xml, TableNs, "table"))
            {
                if (++tableDepth == 1) { sheets++; sheet = xml.GetAttribute("name", TableNs) ?? $"Sheet{sheets}"; rowNumber = 0; group.Clear(); }
                if (xml.IsEmptyElement) tableDepth--;
            }
            else if (Odf(xml, TableNs, "table", XmlNodeType.EndElement))
            {
                if (--tableDepth == 0) { SheetChunk(group, sheet, chunks, capture); if (chunks.Count > MaxChunks) return; }
            }
            else if (tableDepth == 1 && Odf(xml, TableNs, "table-row"))
            {
                rowRepeat = Repeat(xml, "number-rows-repeated", int.MaxValue / 2);
                row = []; col = 0;
                if (xml.IsEmptyElement) { rowNumber += rowRepeat; row = null; }
            }
            else if (tableDepth == 1 && row is not null && xml.NodeType == XmlNodeType.Element && xml.NamespaceURI == TableNs
                     && xml.LocalName is "table-cell" or "covered-table-cell")
            {
                colRepeat = Repeat(xml, "number-columns-repeated", 1 << 20);
                cellText.Clear();
                if (xml.IsEmptyElement) { col += colRepeat; xml.Read(); continue; }
            }
            else if (tableDepth == 1 && row is not null && Odf(xml, TextNs, "p"))
            {
                var t = OdfInline(xml, null).Trim();
                if (t.Length > 0) cellText.Append(cellText.Length > 0 ? " " : "").Append(t);
                continue;
            }
            else if (tableDepth == 1 && row is not null && xml.NodeType == XmlNodeType.EndElement && xml.NamespaceURI == TableNs
                     && xml.LocalName is "table-cell" or "covered-table-cell")
            {
                var t = cellText.ToString().Replace('\n', ' ').Replace('\r', ' ').Trim();
                if (t.Length > 0) for (int k = 1; k <= Math.Min(colRepeat, 256); k++) row[col + k] = t;
                col += colRepeat;
            }
            else if (tableDepth == 1 && row is not null && Odf(xml, TableNs, "table-row", XmlNodeType.EndElement))
            {
                if (row.Count == 0) rowNumber += rowRepeat;
                else
                    for (int k = 0; k < rowRepeat; k++)
                    {
                        rowNumber++;
                        if (k >= MaxRepeat) { rowNumber += rowRepeat - k - 1; break; }
                        group.Add((rowNumber, k == 0 ? row : new SortedDictionary<int, string>(row)));
                        if (group.Count == SheetRowsPerChunk) SheetChunk(group, sheet, chunks, capture);
                    }
                row = null;
                if (chunks.Count > MaxChunks) return;
            }
            xml.Read();
        }
    }

    static int Repeat(XmlReader xml, string attr, int max) =>
        int.TryParse(xml.GetAttribute(attr, TableNs), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? Math.Clamp(n, 1, max) : 1;

    // ── Presentations ───────────────────────────────────────────────────────────

    static void OdpBody(XmlReader xml, List<ContextChunk> chunks, CancellationToken ct)
    {
        int slide = 0, shapeDepth = -1, tableRow = 0, tableDepth = 0;
        bool inNotes = false;
        string? cls = null;
        var shape = new List<string>();
        var cells = new List<string>();
        var cell = new StringBuilder();

        while (!xml.EOF)
        {
            ct.ThrowIfCancellationRequested();
            if (Odf(xml, DrawNs, "page")) { slide++; tableRow = 0; }
            else if (Odf(xml, PresNs, "notes") && !xml.IsEmptyElement) inNotes = true;
            else if (Odf(xml, PresNs, "notes", XmlNodeType.EndElement)) inNotes = false;
            else if (xml.NodeType == XmlNodeType.Element && xml.NamespaceURI == DrawNs && xml.LocalName is "frame" or "custom-shape" or "rect" or "ellipse"
                     && shapeDepth < 0 && !xml.IsEmptyElement)
            {
                shapeDepth = xml.Depth; cls = xml.GetAttribute("class", PresNs); shape.Clear();
            }
            else if (xml.NodeType == XmlNodeType.EndElement && xml.Depth == shapeDepth)
            {
                shapeDepth = -1;
                if (shape.Count > 0 && slide > 0)
                {
                    var text = string.Join("\n", shape);
                    var loc = new ChunkLocation(Slide: slide);
                    if (inNotes) { if (cls is null or "notes") chunks.Add(new ContextChunk("notes", text, loc)); }
                    else if (cls is "title") chunks.Add(new ContextChunk("heading", text, loc, 1));
                    else if (cls is not ("page-number" or "date-time" or "footer" or "header")) chunks.Add(new ContextChunk("paragraph", text, loc));
                }
                if (chunks.Count > MaxChunks) return;
            }
            else if (Odf(xml, TableNs, "table") && !xml.IsEmptyElement) tableDepth++;
            else if (Odf(xml, TableNs, "table", XmlNodeType.EndElement)) tableDepth--;
            else if (tableDepth == 1 && Odf(xml, TableNs, "table-row")) cells.Clear();
            else if (tableDepth == 1 && Odf(xml, TableNs, "table-cell")) { cell.Clear(); if (xml.IsEmptyElement) cells.Add(""); }
            else if (tableDepth == 1 && Odf(xml, TableNs, "table-cell", XmlNodeType.EndElement)) cells.Add(cell.ToString().Trim());
            else if (tableDepth == 1 && Odf(xml, TableNs, "table-row", XmlNodeType.EndElement) && !inNotes)
            {
                tableRow++;
                if (cells.Any(c => c.Length > 0) && slide > 0)
                    chunks.Add(new ContextChunk("table", string.Join(" | ", cells), new ChunkLocation(Slide: slide, Row: tableRow)));
            }
            else if (xml.NodeType == XmlNodeType.Element && xml.NamespaceURI == TextNs && xml.LocalName is "p" or "h")
            {
                var t = OdfInline(xml, null).Trim();
                if (t.Length > 0)
                {
                    if (tableDepth > 0) cell.Append(cell.Length > 0 ? " " : "").Append(t);
                    else if (shapeDepth >= 0) shape.Add(t);
                }
                continue;
            }
            xml.Read();
        }
    }
}
