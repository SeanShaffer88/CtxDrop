using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace CtxDrop.Core;

/// <summary>PowerPoint (.pptx) and Excel (.xlsx) extractors: the XML parts inside the file, read with XmlReader.</summary>
public static partial class ContextObjects
{
    const string P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    const string S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    const string PkgRels = "http://schemas.openxmlformats.org/package/2006/relationships";
    const int SheetRowsPerChunk = 50;
    const int MaxSharedStrings = 2_000_000;

    static readonly HashSet<string> SlideExts = new(StringComparer.OrdinalIgnoreCase) { ".pptx", ".pptm", ".ppsx", ".potx" };
    static readonly HashSet<string> SheetExts = new(StringComparer.OrdinalIgnoreCase) { ".xlsx", ".xlsm", ".xltx" };

    /// <summary>A part of the package as a safe XmlReader (no DTD, no external resolver, size cap), or null when it is missing.</summary>
    static XmlReader? OpenPart(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name);
        if (entry is null) return null;
        if (entry.Length > MaxXmlBytes) throw new ToolException("A part of this file is too large.");
        var reader = XmlReader.Create(entry.Open(), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true,
            MaxCharactersInDocument = MaxXmlBytes, CloseInput = true,
        });
        reader.MoveToContent();
        return reader;
    }

    sealed record Rel(string Id, string Type, string Target);

    /// <summary>The relationships of one part, with targets resolved to package paths. External targets are left out.</summary>
    static List<Rel> Rels(ZipArchive zip, string part)
    {
        var dir = part.Contains('/') ? part[..part.LastIndexOf('/')] : "";
        var relsPath = (dir.Length > 0 ? dir + "/" : "") + "_rels/" + part[(part.LastIndexOf('/') + 1)..] + ".rels";
        var list = new List<Rel>();
        using var xml = OpenPart(zip, relsPath);
        if (xml is null) return list;
        while (!xml.EOF)
        {
            if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "Relationship" && xml.NamespaceURI == PkgRels
                && xml.GetAttribute("TargetMode") != "External"
                && xml.GetAttribute("Id") is { } id && xml.GetAttribute("Target") is { } target)
                list.Add(new Rel(id, xml.GetAttribute("Type") ?? "", ResolvePart(dir, target)));
            xml.Read();
        }
        return list;
    }

    internal static string ResolvePart(string baseDir, string target)
    {
        var parts = new List<string>();
        var full = target.StartsWith('/') ? target[1..] : (baseDir.Length > 0 ? baseDir + "/" : "") + target;
        foreach (var seg in full.Split('/'))
        {
            if (seg is "" or ".") continue;
            if (seg == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); continue; }
            parts.Add(seg);
        }
        return string.Join("/", parts);
    }

    static bool Is(XmlReader x, string ns, string name) => x.NamespaceURI == ns && x.LocalName == name;

    // ── PowerPoint ──────────────────────────────────────────────────────────────

    static readonly Regex SlideFile = new(@"^ppt/slides/slide(\d+)\.xml$", RegexOptions.CultureInvariant);

    /// <summary>Slide parts in presentation order (the slide list), or by their number when the list is missing.</summary>
    static List<string> SlideParts(ZipArchive zip)
    {
        var rels = Rels(zip, "ppt/presentation.xml").ToDictionary(r => r.Id, r => r.Target);
        var order = new List<string>();
        using (var xml = OpenPart(zip, "ppt/presentation.xml"))
        {
            while (xml is { EOF: false })
            {
                if (xml.NodeType == XmlNodeType.Element && Is(xml, P, "sldId") && xml.GetAttribute("id", R) is { } rid
                    && rels.TryGetValue(rid, out var target) && zip.GetEntry(target) is not null)
                    order.Add(target);
                xml.Read();
            }
        }
        if (order.Count > 0) return order;
        return [.. zip.Entries.Select(e => SlideFile.Match(e.FullName)).Where(m => m.Success)
            .OrderBy(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).Select(m => m.Value)];
    }

    internal static void Pptx(string path, List<ContextChunk> chunks, CancellationToken ct)
    {
        using var zip = ZipFile.OpenRead(path);
        int n = 0;
        foreach (var slide in SlideParts(zip))
        {
            ct.ThrowIfCancellationRequested();
            n++;
            ReadSlide(zip, slide, n, chunks, notes: false);
            if (Rels(zip, slide).FirstOrDefault(r => r.Type.EndsWith("/notesSlide", StringComparison.Ordinal)) is { } notesRel)
                ReadSlide(zip, notesRel.Target, n, chunks, notes: true);
            if (chunks.Count > MaxChunks) return;
        }
    }

    /// <summary>
    /// One slide's shapes in file order: a title placeholder becomes a heading, other text shapes become paragraphs,
    /// and each table row becomes a table chunk. For a notes page only the notes text (the body placeholder) is kept.
    /// </summary>
    static void ReadSlide(ZipArchive zip, string part, int slide, List<ContextChunk> chunks, bool notes)
    {
        using var xml = OpenPart(zip, part);
        if (xml is null) return;
        var para = new StringBuilder();
        var shape = new List<string>();
        var cells = new List<string>();
        var cell = new StringBuilder();
        string? placeholder = null;
        bool inShape = false, inCell = false;
        int tableRow = 0;

        while (!xml.EOF)
        {
            if (xml.NodeType == XmlNodeType.Element && Is(xml, A, "t")) { para.Append(xml.ReadElementContentAsString()); continue; }
            if (xml.NodeType == XmlNodeType.Element)
            {
                if (Is(xml, P, "sp")) { inShape = true; placeholder = null; shape.Clear(); }
                else if (Is(xml, P, "ph")) placeholder = xml.GetAttribute("type") ?? "body";
                else if (Is(xml, A, "p")) para.Clear();
                else if (Is(xml, A, "br")) para.Append('\n');
                else if (Is(xml, A, "tr")) cells.Clear();
                else if (Is(xml, A, "tc")) { inCell = true; cell.Clear(); }
            }
            else if (xml.NodeType == XmlNodeType.EndElement)
            {
                if (Is(xml, A, "p"))
                {
                    var t = para.ToString().Trim();
                    if (t.Length > 0)
                    {
                        if (inCell) cell.Append(cell.Length > 0 ? " " : "").Append(t);
                        else if (inShape) shape.Add(t);
                    }
                }
                else if (Is(xml, A, "tc")) { cells.Add(cell.ToString()); inCell = false; }
                else if (Is(xml, A, "tr") && !notes)
                {
                    tableRow++;
                    if (cells.Any(c => c.Length > 0))
                        chunks.Add(new ContextChunk("table", string.Join(" | ", cells), new ChunkLocation(Slide: slide, Row: tableRow)));
                }
                else if (Is(xml, P, "sp"))
                {
                    inShape = false;
                    if (shape.Count > 0)
                    {
                        var text = string.Join("\n", shape);
                        var loc = new ChunkLocation(Slide: slide);
                        if (notes) { if (placeholder == "body") chunks.Add(new ContextChunk("notes", text, loc)); }
                        else if (placeholder is "title" or "ctrTitle") chunks.Add(new ContextChunk("heading", text, loc, 1));
                        else if (placeholder is not ("sldNum" or "dt" or "ftr")) chunks.Add(new ContextChunk("paragraph", text, loc));
                    }
                }
            }
            xml.Read();
        }
    }

    // ── Excel ───────────────────────────────────────────────────────────────────

    internal static void Xlsx(string path, List<ContextChunk> chunks, List<string> notes, CancellationToken ct, CellCaptureBudget? capture = null)
    {
        using var zip = ZipFile.OpenRead(path);
        var rels = Rels(zip, "xl/workbook.xml");
        var shared = SharedStrings(zip, rels.FirstOrDefault(r => r.Type.EndsWith("/sharedStrings", StringComparison.Ordinal))?.Target
                                        ?? "xl/sharedStrings.xml");
        var byId = rels.ToDictionary(r => r.Id, r => r.Target);
        var sheets = new List<(string Name, string Part)>();
        using (var xml = OpenPart(zip, "xl/workbook.xml") ?? throw new ToolException("This Excel file has no workbook part."))
        {
            while (!xml.EOF)
            {
                if (xml.NodeType == XmlNodeType.Element && Is(xml, S, "sheet") && xml.GetAttribute("id", R) is { } rid
                    && byId.TryGetValue(rid, out var target))
                    sheets.Add((xml.GetAttribute("name") ?? target, target));
                xml.Read();
            }
        }
        bool numbers = false;
        foreach (var (name, part) in sheets)
        {
            ct.ThrowIfCancellationRequested();
            numbers |= ReadSheet(zip, part, name, shared, chunks, ct, capture);
            if (chunks.Count > MaxChunks) return;
        }
        if (numbers) notes.Add("Numbers and dates are shown as the file stores them. Excel stores a date as a day count.");
    }

    static List<string> SharedStrings(ZipArchive zip, string part)
    {
        var list = new List<string>();
        using var xml = OpenPart(zip, part);
        if (xml is null) return list;
        var sb = new StringBuilder();
        int phonetic = 0;
        while (!xml.EOF)
        {
            if (xml.NodeType == XmlNodeType.Element && Is(xml, S, "t"))
            {
                var t = xml.ReadElementContentAsString();
                if (phonetic == 0) sb.Append(t);
                continue;
            }
            if (xml.NodeType == XmlNodeType.Element && Is(xml, S, "si")) sb.Clear();
            else if (xml.NodeType == XmlNodeType.Element && Is(xml, S, "rPh") && !xml.IsEmptyElement) phonetic++;
            else if (xml.NodeType == XmlNodeType.EndElement && Is(xml, S, "rPh")) phonetic--;
            else if (xml.NodeType == XmlNodeType.EndElement && Is(xml, S, "si"))
            {
                list.Add(sb.ToString());
                if (list.Count > MaxSharedStrings) throw new ToolException("This workbook has too many text values.");
            }
            xml.Read();
        }
        return list;
    }

    /// <summary>Non-empty rows in groups of 50, each group cited as a cell range on its sheet. Returns whether any cell is a number.</summary>
    static bool ReadSheet(ZipArchive zip, string part, string sheet, List<string> shared, List<ContextChunk> chunks, CancellationToken ct, CellCaptureBudget? capture = null)
    {
        using var xml = OpenPart(zip, part);
        if (xml is null) return false;
        var group = new List<(int Row, SortedDictionary<int, string> Cells)>();
        SortedDictionary<int, string>? row = null;
        int rowNumber = 0, col = 0;
        string? type = null;
        var value = new StringBuilder();
        bool numbers = false;

        void Flush() => SheetChunk(group, sheet, chunks, capture);

        while (!xml.EOF)
        {
            if (xml.NodeType == XmlNodeType.Element && (Is(xml, S, "v") || Is(xml, S, "t")) && row is not null)
            {
                value.Append(xml.ReadElementContentAsString());
                continue;
            }
            if (xml.NodeType == XmlNodeType.Element && Is(xml, S, "row"))
            {
                ct.ThrowIfCancellationRequested();
                rowNumber = int.TryParse(xml.GetAttribute("r"), NumberStyles.None, CultureInfo.InvariantCulture, out var r) ? r : rowNumber + 1;
                row = []; col = 0;
                if (xml.IsEmptyElement) row = null;
            }
            else if (xml.NodeType == XmlNodeType.Element && Is(xml, S, "c") && row is not null)
            {
                col = CellColumn(xml.GetAttribute("r")) ?? col + 1;
                type = xml.GetAttribute("t");
                value.Clear();
                if (xml.IsEmptyElement) { xml.Read(); continue; }
            }
            else if (xml.NodeType == XmlNodeType.EndElement && Is(xml, S, "c") && row is not null)
            {
                var raw = value.ToString();
                var text = type switch
                {
                    "s" => int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var k) && k < shared.Count ? shared[k] : "",
                    "b" => raw == "1" ? "TRUE" : "FALSE",
                    _ => raw,
                };
                if (type is null or "n" && raw.Length > 0) numbers = true;
                text = text.Replace('\n', ' ').Replace('\r', ' ').Trim();
                if (text.Length > 0) row[col] = text;
            }
            else if (xml.NodeType == XmlNodeType.EndElement && Is(xml, S, "row") && row is not null)
            {
                if (row.Count > 0) group.Add((rowNumber, row));
                row = null;
                if (group.Count == SheetRowsPerChunk) Flush();
                if (chunks.Count > MaxChunks) return numbers;
            }
            xml.Read();
        }
        Flush();
        return numbers;
    }

    /// <summary>One group of sheet rows as a table chunk cited by its cell range; clears the group.</summary>
    internal sealed class CellCaptureBudget { public long Cells; public bool Truncated; }

    static void SheetChunk(List<(int Row, SortedDictionary<int, string> Cells)> group, string sheet, List<ContextChunk> chunks, CellCaptureBudget? capture = null)
    {
        if (group.Count == 0) return;
        int min = group.Min(g => g.Cells.Keys.First()), max = group.Max(g => g.Cells.Keys.Last());
        var lines = group.Select(g => string.Join(" | ", Enumerable.Range(min, max - min + 1)
            .Select(c => g.Cells.TryGetValue(c, out var v) ? v : "")).TrimEnd(' ', '|'));
        var range = $"{ColumnName(min)}{group[0].Row}:{ColumnName(max)}{group[^1].Row}";
        IReadOnlyList<IReadOnlyList<string>>? cells = null;
        if (capture is not null)
        {
            long count = (long)group.Count * max;
            if (max > MaxProfileColumns || group[^1].Row > MaxProfileRows || count + capture.Cells > 2_000_000) capture.Truncated = true;
            else
            {
                cells = group.Select(g => (IReadOnlyList<string>)Enumerable.Range(1, max)
                    .Select(c => g.Cells.TryGetValue(c, out var value) ? value : "").ToArray()).ToArray();
                capture.Cells += count;
            }
        }
        chunks.Add(new ContextChunk("table", string.Join("\n", lines), new ChunkLocation(Sheet: sheet, Range: range), Cells: cells));
        group.Clear();
    }

    /// <summary>"C7" → 3; null when the reference has no column letters.</summary>
    internal static int? CellColumn(string? cellRef)
    {
        if (string.IsNullOrEmpty(cellRef)) return null;
        int n = 0, i = 0;
        for (; i < cellRef.Length && char.IsAsciiLetter(cellRef[i]) && i < 3; i++) n = n * 26 + (char.ToUpperInvariant(cellRef[i]) - 'A' + 1);
        return i == 0 ? null : n;
    }

    internal static string ColumnName(int col)
    {
        var sb = new StringBuilder();
        for (; col > 0; col = (col - 1) / 26) sb.Insert(0, (char)('A' + (col - 1) % 26));
        return sb.ToString();
    }
}
