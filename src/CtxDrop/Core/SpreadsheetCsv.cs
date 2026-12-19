using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace CtxDrop.Core;

/// <summary>Offline, value-only conversion for one visible worksheet.</summary>
internal static partial class SpreadsheetCsv
{
    internal const long MaxArchiveBytes = 32L * 1024 * 1024;
    private const int MaxRows = Handlers.DelimitedMaxRows, MaxColumns = Handlers.DelimitedMaxColumns, MaxCells = Handlers.DelimitedMaxCells;
    private const int MaxCellChars = 32_767, MaxExpandedText = 16 * 1024 * 1024;
    private const int MaxWorksheetBytes = 96 * 1024 * 1024;
    private const string Sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string DocRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string WorkbookType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml";
    private const string WorksheetType = "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml";
    private const string StringsType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml";
    private static readonly XNamespace S = Sheet, R = Rel, D = DocRel, T = Types;

    internal static void Write(string path, IReadOnlyList<string[]> rows, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        long cells = 0, text = 0;
        if (rows.Count > MaxRows) throw Invalid("Too many rows for CSV to Excel.");
        int[] widths = new int[rows.Count == 0 ? 0 : Math.Min(MaxColumns, rows.Max(r => r.Length))];
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            if (row.Length > MaxColumns || (cells += row.Length) > MaxCells)
                throw Invalid("Too many cells for CSV to Excel.");
            for (int column = 0; column < row.Length; column++)
            {
                var value = row[column];
                if (value.Length > MaxCellChars || (text += value.Length) > MaxExpandedText)
                    throw Invalid("A CSV cell or the total cell text is too long for Excel.");
                XmlConvert.VerifyXmlChars(value);
                widths[column] = Math.Max(widths[column], CellWidth(value));
            }
        }

        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Create);
        WritePart("[Content_Types].xml",
            $"<Types xmlns='{Types}'><Default Extension='rels' ContentType='application/vnd.openxmlformats-package.relationships+xml'/><Override PartName='/xl/workbook.xml' ContentType='{WorkbookType}'/><Override PartName='/xl/worksheets/sheet1.xml' ContentType='{WorksheetType}'/></Types>");
        WritePart("_rels/.rels",
            $"<Relationships xmlns='{Rel}'><Relationship Id='rId1' Type='{DocRel}/officeDocument' Target='xl/workbook.xml'/></Relationships>");
        WritePart("xl/workbook.xml",
            $"<workbook xmlns='{Sheet}' xmlns:r='{DocRel}'><sheets><sheet name='Sheet1' sheetId='1' r:id='rId1'/></sheets></workbook>");
        WritePart("xl/_rels/workbook.xml.rels",
            $"<Relationships xmlns='{Rel}'><Relationship Id='rId1' Type='{DocRel}/worksheet' Target='worksheets/sheet1.xml'/></Relationships>");

        using var worksheet = zip.CreateEntry("xl/worksheets/sheet1.xml").Open();
        using var xml = XmlWriter.Create(worksheet, new XmlWriterSettings { Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize });
        xml.WriteStartElement("worksheet", Sheet);
        if (widths.Length > 0)
        {
            xml.WriteStartElement("cols", Sheet);
            for (int i = 0; i < widths.Length; i++)
            {
                var index = (i + 1).ToString(CultureInfo.InvariantCulture);
                xml.WriteStartElement("col", Sheet);
                xml.WriteAttributeString("min", index);
                xml.WriteAttributeString("max", index);
                xml.WriteAttributeString("width", widths[i].ToString(CultureInfo.InvariantCulture));
                xml.WriteAttributeString("customWidth", "1");
                xml.WriteEndElement();
            }
            xml.WriteEndElement();
        }
        xml.WriteStartElement("sheetData", Sheet);
        for (int r = 0; r < rows.Count; r++)
        {
            ct.ThrowIfCancellationRequested();
            string rowNumber = (r + 1).ToString(CultureInfo.InvariantCulture);
            xml.WriteStartElement("row", Sheet);
            xml.WriteAttributeString("r", rowNumber);
            for (int c = 0; c < rows[r].Length; c++)
            {
                xml.WriteStartElement("c", Sheet);
                xml.WriteAttributeString("r", ColumnName(c + 1) + rowNumber);
                xml.WriteAttributeString("t", "inlineStr");
                xml.WriteStartElement("is", Sheet);
                xml.WriteStartElement("t", Sheet);
                xml.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve");
                xml.WriteString(EscapedText().Replace(rows[r][c], m => "_x005F_" + m.Value[1..]));
                xml.WriteEndElement(); xml.WriteEndElement(); xml.WriteEndElement();
            }
            xml.WriteEndElement();
        }
        xml.WriteEndElement(); xml.WriteEndElement();

        void WritePart(string name, string value)
        {
            using var stream = zip.CreateEntry(name).Open();
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.Write(value);
        }
    }

    // Use a bounded width hint. This is display-only; it must never trim cell content.
    static int CellWidth(string text)
    {
        int longest = 0, width = 0;
        foreach (char ch in text)
        {
            if (ch is '\r' or '\n')
            {
                longest = Math.Max(longest, width);
                width = 0;
            }
            else width += ch == '\t' ? 4 : ch >= '\u2E80' ? 2 : 1;
            if (width >= 46) return 50;
        }
        return Math.Clamp(Math.Max(longest, width) + 4, 12, 50);
    }

    internal static IReadOnlyList<string[]> Read(string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length > MaxArchiveBytes) throw Invalid("Use an Excel workbook that is 32 MiB or smaller.");
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        var parts = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        long relBytes = 0;
        var relationships = new Dictionary<string, XElement>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (parts.Count >= 512 || !parts.TryAdd(entry.FullName, entry))
                throw Invalid("The workbook contains too many parts or duplicate part names.");
            if (!entry.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)) continue;
            if ((relBytes += entry.Length) > 2 * 1024 * 1024) throw Invalid("Too much workbook relationship data.");
            var root = Load(entry, 512 * 1024);
            if (root.Name != R + "Relationships" || root.Elements().Any(x => x.Name != R + "Relationship" ||
                (string?)x.Attribute("TargetMode") is not (null or "Internal")))
                throw Invalid("External workbook links or invalid relationship data are not supported.");
            relationships.Add(entry.FullName, root);
        }

        var content = Load(Part("[Content_Types].xml"), 512 * 1024);
        if (content.Name != T + "Types") throw Invalid("Invalid Excel content types.");
        var packageRels = ResolveRelationships("_rels/.rels");
        string workbook = Target("", SingleRelationship(packageRels, DocRel + "/officeDocument"));
        RequireType(workbook, WorkbookType);
        var wb = Load(Part(workbook), 512 * 1024);
        if (wb.Name != S + "workbook" || wb.Element(S + "externalReferences") is not null)
            throw Invalid("Invalid Excel workbook or workbook with external references.");
        var sheets = wb.Elements(S + "sheets").SelectMany(el => el.Elements()).ToArray();
        if (sheets.Length != 1 || sheets[0].Name != S + "sheet" || (string?)sheets[0].Attribute("state") is not (null or "visible"))
            throw Invalid("Export requires one visible worksheet. Save the desired sheet in a separate workbook.");
        var sheetId = (string?)sheets[0].Attribute(D + "id") ?? throw Invalid("Missing worksheet relationship.");
        int slash = workbook.LastIndexOf('/') + 1;
        string workbookFolder = workbook[..slash];
        var wbRels = ResolveRelationships(workbookFolder + "_rels/" + workbook[slash..] + ".rels");
        var matching = wbRels.Elements().Where(e => (string?)e.Attribute("Id") == sheetId && (string?)e.Attribute("Type") == DocRel + "/worksheet").Take(2).ToArray();
        if (matching.Length != 1) throw Invalid("Missing or ambiguous worksheet relationship.");
        string worksheet = Target(workbookFolder, matching[0]);
        RequireType(worksheet, WorksheetType);
        string[] strings = [];
        var stringRelations = wbRels.Elements().Where(e => (string?)e.Attribute("Type") == DocRel + "/sharedStrings").Take(2).ToArray();
        if (stringRelations.Length > 1) throw Invalid("Ambiguous shared string table.");
        if (stringRelations.Length == 1)
        {
            string shared = Target(workbookFolder, stringRelations[0]);
            RequireType(shared, StringsType);
            using var tableStream = Open(Part(shared), MaxExpandedText);
            using var table = CreateReader(tableStream, MaxExpandedText);
            if (table.MoveToContent() != XmlNodeType.Element || table.LocalName != "sst" || table.NamespaceURI != Sheet)
                throw Invalid("Invalid Excel shared strings.");
            var list = new List<string>();
            while (table.Read())
            {
                ct.ThrowIfCancellationRequested();
                if (table.NodeType != XmlNodeType.Element || table.Depth != 1) continue;
                if (table.LocalName != "si" || table.NamespaceURI != Sheet || list.Count >= MaxCells)
                    throw Invalid("Invalid or oversized Excel shared strings.");
                using var subtree = table.ReadSubtree();
                list.Add(ReadString(XElement.Load(subtree, LoadOptions.PreserveWhitespace)));
            }
            strings = list.ToArray();
        }

        var rows = new List<string[]>();
        int previous = 0; long count = 0, chars = 0;
        using var sheetStream = Open(Part(worksheet), MaxWorksheetBytes);
        using var reader = CreateReader(sheetStream, MaxWorksheetBytes);
        if (reader.MoveToContent() != XmlNodeType.Element || reader.LocalName != "worksheet" || reader.NamespaceURI != Sheet)
            throw Invalid("Invalid Excel worksheet.");
        bool foundData = false, inData = false;
        while (reader.Read())
        {
            ct.ThrowIfCancellationRequested();
            if (reader.Depth == 1 && reader.NodeType == XmlNodeType.EndElement) inData = false;
            if (reader.NodeType != XmlNodeType.Element || reader.NamespaceURI != Sheet) continue;
            if (reader.Depth == 1 && reader.LocalName == "sheetData")
            {
                if (foundData) throw Invalid("Duplicate Excel sheet data.");
                foundData = true;
                inData = !reader.IsEmptyElement;
            }
            if (reader.LocalName == "mergeCell" || reader.LocalName == "col" && Flag(reader.GetAttribute("hidden")) ||
                reader.LocalName == "sheetFormatPr" && Flag(reader.GetAttribute("zeroHeight")))
                throw Invalid("Unmerge cells and unhide columns and default-hidden rows before exporting.");
            if (!inData || reader.Depth != 2 || reader.LocalName != "row") continue;
            if (Flag(reader.GetAttribute("hidden"))) throw Invalid("Unhide rows before exporting.");
            int rowNumber = reader.GetAttribute("r") is string reference
                ? Positive(reference, MaxRows, "row")
                : previous + 1;
            if (rowNumber <= previous || rowNumber > MaxRows) throw Invalid("Invalid or oversized Excel row number.");
            while (rows.Count + 1 < rowNumber) rows.Add([]);
            previous = rowNumber;
            var row = new List<string>();
            using (var rowXml = reader.ReadSubtree())
            {
                rowXml.Read();
                while (rowXml.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    if (rowXml.Depth != 1 || rowXml.NodeType != XmlNodeType.Element) continue;
                    if (rowXml.LocalName != "c" || rowXml.NamespaceURI != Sheet) continue;
                    int col = rowXml.GetAttribute("r") is string cellRef ? Column(cellRef, rowNumber) : row.Count + 1;
                    if (col <= row.Count || col > MaxColumns || (count += col - row.Count) > MaxCells)
                        throw Invalid("Invalid or oversized Excel cell position.");
                    while (row.Count + 1 < col) row.Add("");
                    using var cell = rowXml.ReadSubtree();
                    var value = ReadCell(XElement.Load(cell, LoadOptions.PreserveWhitespace), strings);
                    if ((chars += value.Length) > MaxExpandedText)
                        throw Invalid("The total Excel cell text is too large for CSV.");
                    row.Add(value);
                }
            }
            rows.Add(row.ToArray());
        }
        if (!foundData) throw Invalid("Missing Excel worksheet data.");
        // Keep the rows rectangular, as required by many CSV readers.
        int width = rows.Count == 0 ? 0 : Math.Max(1, rows.Max(row => row.Length));
        if ((long)width * rows.Count > MaxCells) throw Invalid("The worksheet is too sparse to export as a CSV grid.");
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].Length == width) continue;
            ct.ThrowIfCancellationRequested();
            var row = rows[i];
            int length = row.Length;
            Array.Resize(ref row, width);
            Array.Fill(row, "", length, width - length);
            rows[i] = row;
        }
        return rows;

        ZipArchiveEntry Part(string name) =>
            parts.TryGetValue(name, out var entry) && entry.FullName == name ? entry : throw Invalid("Missing Excel package part: " + name);
        XElement ResolveRelationships(string name) =>
            relationships.TryGetValue(name, out var root) ? root : throw Invalid("Missing Excel package relationships.");
        void RequireType(string name, string type)
        {
            var overrides = content.Elements(T + "Override").Where(e => (string?)e.Attribute("PartName") == "/" + name).Take(2).ToArray();
            if (overrides.Length != 1 || (string?)overrides[0].Attribute("ContentType") != type)
                throw Invalid("Unsupported or invalid Excel package part type.");
        }
    }

    private static XElement SingleRelationship(XElement root, string type)
    {
        var matches = root.Elements(R + "Relationship").Where(e => (string?)e.Attribute("Type") == type).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : throw Invalid("Missing or ambiguous Excel package relationship.");
    }

    private static string Target(string folder, XElement relationship)
    {
        string target = (string?)relationship.Attribute("Target") ?? throw Invalid("Missing Excel package target.");
        string part = target.StartsWith('/') ? target[1..] : folder + target;
        if (part.Length is 0 or > 512 || part.Split('/').Any(p => p is "" or "." or ".." ||
            p.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '.' or '-'))))
            throw Invalid("Unsupported or invalid Excel package target.");
        return part;
    }

    private static Stream Open(ZipArchiveEntry part, int maxBytes)
    {
        if (part.Length > maxBytes) throw Invalid("An Excel XML part exceeds the size limit.");
        return part.Open();
    }

    private static XmlReader CreateReader(Stream stream, int maxChars) =>
        XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
            MaxCharactersInDocument = maxChars, MaxCharactersFromEntities = 1024,
        });

    private static XElement Load(ZipArchiveEntry entry, int max)
    {
        using var stream = Open(entry, max);
        using var reader = CreateReader(stream, max);
        return XElement.Load(reader);
    }

    private static string ReadCell(XElement cell, string[] strings)
    {
        string? type = (string?)cell.Attribute("t");
        var values = cell.Elements(S + "v").Take(2).ToArray();
        var inline = cell.Elements(S + "is").Take(2).ToArray();
        bool formula = cell.Element(S + "f") is not null;
        if (values.Length > 1 || inline.Length > 1 || values.Length == 1 && (inline.Length != 0 || values[0].HasElements))
            throw Invalid("Ambiguous worksheet cell values.");
        if (type == "inlineStr" && !formula)
            return inline.Length == 1 ? ReadString(inline[0]) : throw Invalid("Missing inline Excel text.");
        if (inline.Length != 0) throw Invalid("Unexpected inline Excel text.");
        if (values.Length == 0)
            return formula ? throw Invalid("A formula has no cached value. Recalculate the workbook before exporting.") : "";
        string value = values[0].Value;
        if (formula && value.Length == 0 && type != "str")
            throw Invalid("A formula has no cached value. Recalculate the workbook before exporting.");
        return type switch
        {
            "s" when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int index) &&
                index >= 0 && index < strings.Length => strings[index],
            "str" => Decode(value),
            "b" when value == "1" => "TRUE",
            "b" when value == "0" => "FALSE",
            "e" => throw Invalid("A worksheet cell contains an Excel error value."),
            "d" when IsoDate().IsMatch(value) && DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _) => value,
            null or "n" when value.Length == 0 => "",
            null or "n" when double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
                && double.IsFinite(number) => value,
            _ => throw Invalid("Unsupported or invalid worksheet cell value."),
        };
    }

    private static string ReadString(XElement container)
    {
        var text = new StringBuilder();
        foreach (var child in container.Elements())
        {
            if (child.Name == S + "t") text.Append(Decode(child.Value));
            if (child.Name == S + "r" && child.Element(S + "t") is { } run) text.Append(Decode(run.Value));
            if (text.Length > MaxCellChars) throw Invalid("Excel cell text is too long.");
        }
        return text.ToString();
    }

    private static string Decode(string value)
    {
        if (value.Length > MaxCellChars * 7) throw Invalid("Excel cell text is too long.");
        string text = EscapedText().Replace(value, m => ((char)int.Parse(m.Value.AsSpan(2, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString());
        if (text.Length > MaxCellChars || text.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
            throw Invalid("Excel cell text contains unsupported characters or is too long.");
        return XmlConvert.VerifyXmlChars(text);
    }

    [GeneratedRegex("_x[0-9A-Fa-f]{4}_", RegexOptions.CultureInvariant)]
    private static partial Regex EscapedText();
    [GeneratedRegex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}(?:T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]+)?(?:Z|[+-][0-9]{2}:[0-9]{2})?)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex IsoDate();

    private static bool Flag(string? value) => value switch
    {
        "1" or "true" => true,
        null or "0" or "false" => false,
        _ => throw Invalid("Invalid Excel hidden flag."),
    };
    private static int Positive(string value, int maximum, string label) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number is > 0 && number <= maximum
            ? number : throw Invalid("Invalid or oversized Excel " + label + ".");

    private static int Column(string reference, int row)
    {
        int col = 0, index = 0;
        while (index < reference.Length && reference[index] is >= 'A' and <= 'Z')
        {
            if (index >= 3) throw Invalid("Invalid Excel column.");
            col = col * 26 + reference[index++] - 'A' + 1;
        }
        if (index == 0 || Positive(reference[index..], MaxRows, "cell row") != row)
            throw Invalid("Excel cell reference does not match its row.");
        return col;
    }

    private static string ColumnName(int col)
    {
        Span<char> buffer = stackalloc char[3];
        int at = buffer.Length;
        while (col != 0)
        {
            col--;
            buffer[--at] = (char)('A' + col % 26);
            col /= 26;
        }
        return buffer[at..].ToString();
    }

    private static InvalidDataException Invalid(string message) => new(message);
}
