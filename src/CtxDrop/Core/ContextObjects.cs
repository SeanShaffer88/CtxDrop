using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;

namespace CtxDrop.Core;

/// <summary>Where a chunk came from inside its file. Only the fields that apply are set.</summary>
public sealed record ChunkLocation(int? LineStart = null, int? LineEnd = null, int? Paragraph = null,
    int? Table = null, int? Row = null, int? RowStart = null, int? RowEnd = null, string? EntryPath = null,
    int? Page = null, int? Slide = null, string? Sheet = null, string? Range = null, PixelBox? Box = null,
    long? StartMs = null, long? EndMs = null, int? Track = null);

/// <summary>A rectangle in image pixels: left, top, width, height.</summary>
public sealed record PixelBox(int X, int Y, int W, int H);

/// <summary>
/// One part of a file: its type, its text and its location. <see cref="Level"/> is set for headings only.
/// <see cref="Tier"/> is "ocr" when the text was read from pixels; null means the file's own text.
/// </summary>
public sealed record ContextChunk(string Type, string Text, ChunkLocation Loc, int? Level = null, string? Tier = null,
    IReadOnlyList<IReadOnlyList<string>>? Cells = null)
{
    /// <summary>Retains the original five-argument binary constructor for context consumers.</summary>
    public ContextChunk(string type, string text, ChunkLocation loc, int? level, string? tier) : this(type, text, loc, level, tier, null) { }
    public void Deconstruct(out string type, out string text, out ChunkLocation loc, out int? level, out string? tier)
    { type = Type; text = Text; loc = Loc; level = Level; tier = Tier; }
}

/// <summary>
/// A dropped file as a structured context object (schema <c>ctxdrop.context/1</c>): the file's identity and a list of
/// chunks, each with a location that points back into the file. The same file always gives the same object.
/// </summary>
public sealed record ContextObject(string Sha256, string Name, string Format, string Kind, long Size,
    string Extractor, IReadOnlyList<ContextChunk> Chunks, bool Truncated, IReadOnlyList<string> Notes);

/// <summary>
/// Builds context objects with local, deterministic parsers only: plain text and code, Markdown, CSV/TSV,
/// Word (.docx) and ZIP archives. Nothing goes to a network or to a model. The chunk types are
/// heading, paragraph, list, table, code and entry; the extractor name says which parser made them.
/// </summary>
public static partial class ContextObjects
{
    public const string Schema = "ctxdrop.context/1";
    public const int MaxChunks = 20_000;
    const int CsvRowsPerChunk = 50;
    const long MaxXmlBytes = 64L * 1024 * 1024;
    const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    static readonly HashSet<string> MarkdownExts = new(StringComparer.OrdinalIgnoreCase) { ".md", ".markdown", ".mdown", ".mkd" };
    static readonly HashSet<string> CodeExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".py", ".js", ".mjs", ".ts", ".tsx", ".jsx", ".java", ".kt", ".go", ".rs", ".c", ".h", ".cpp", ".hpp", ".rb", ".php",
        ".swift", ".lua", ".sh", ".ps1", ".psm1", ".bat", ".cmd", ".sql", ".json", ".jsonc", ".yaml", ".yml", ".toml", ".xml",
        ".ini", ".cfg", ".conf", ".css", ".scss", ".html", ".htm", ".gd", ".gradle",
    };
    static readonly HashSet<string> WordExts = new(StringComparer.OrdinalIgnoreCase) { ".docx", ".docm", ".dotx", ".dotm" };

    /// <summary>Whether CtxDrop has an extractor for this file. A PDF also needs Poppler when it is read.</summary>
    public static bool Supports(InputItem i) =>
        i.Kind == FileKind.Text
        || (i.Kind == FileKind.Document && (WordExts.Contains(i.Ext) || IsOdf(i.Ext) || SlideExts.Contains(i.Ext) || SheetExts.Contains(i.Ext) || i.Format == "pdf"))
        || (i.Kind == FileKind.Archive && i.Format == "zip") || IsListedArchive(i)
        || (i.Kind == FileKind.Image && OcrImageExts.Contains(i.Ext))
        || IsMedia(i) || i.Ext is ".parquet" or ".rtf" or ".html" or ".htm";

    public static Task<ContextObject> ExtractAsync(InputItem item, Settings settings, CancellationToken ct) => ExtractCoreAsync(item, settings, null, ct);

    static async Task<ContextObject> ExtractCoreAsync(InputItem item, Settings settings, ContextExtractionOptions? options, CancellationToken ct)
    {
        var sha = await HashAsync(item.Path, ct).ConfigureAwait(false);
        var chunks = new List<ContextChunk>();
        var notes = new List<string>();
        var cellCapture = options?.AnalyzeData == true ? new CellCaptureBudget() : null;
        string extractor;
        if (item.Kind == FileKind.Archive && item.Format == "zip") { extractor = "zip"; Zip(item.Path, chunks, notes, ct); }
        else if (IsListedArchive(item)) { extractor = "archive"; Archive(item.Path, chunks, notes, ct); }
        else if (item.Kind == FileKind.Document && WordExts.Contains(item.Ext)) { extractor = "docx"; Docx(item.Path, chunks, notes, ct); }
        else if (item.Kind == FileKind.Document && IsOdf(item.Ext)) { extractor = OdsExts.Contains(item.Ext) ? "ods" : OdpExts.Contains(item.Ext) ? "odp" : "odt"; Odf(item.Path, item.Ext, chunks, notes, ct, cellCapture); }
        else if (item.Kind == FileKind.Document && SlideExts.Contains(item.Ext)) { extractor = "pptx"; Pptx(item.Path, chunks, ct); }
        else if (item.Kind == FileKind.Document && SheetExts.Contains(item.Ext)) { extractor = "xlsx"; Xlsx(item.Path, chunks, notes, ct, cellCapture); }
        else if (item.Kind == FileKind.Document && item.Format == "pdf")
        {
            extractor = "pdf";
            if (options is null) await PdfAsync(item.Path, settings, chunks, notes, ct).ConfigureAwait(false);
            else
            {
                var emptyPages = PdfLayout(item.Path, chunks, notes, ct,options.IncludePdfFormValues);
                if (emptyPages.Count > 0) await OcrPdfPagesAsync(item.Path, emptyPages, settings, chunks, notes, ct).ConfigureAwait(false);
            }
        }
        else if (item.Kind == FileKind.Image && OcrImageExts.Contains(item.Ext)) { extractor = "image"; await ImageAsync(item.Path, settings, chunks, notes, ct).ConfigureAwait(false); }
        else if (IsMedia(item))
        {
            extractor = "media";
            await MediaAsync(item, settings, chunks, notes, ct).ConfigureAwait(false);
            if (options?.Speech == true) notes.RemoveAll(n => n.StartsWith("There is no transcript of the speech.", StringComparison.Ordinal));
            if (options?.Speech == true || options?.Silence == true) await SpeechAsync(item, settings, options, chunks, notes, ct).ConfigureAwait(false);
            if (options?.VideoFrames == true && item.Kind == FileKind.Video) await VideoFramesAsync(item, settings, options, chunks, notes, ct).ConfigureAwait(false);
        }
        else if (item.Ext == ".parquet") { extractor = "parquet"; await ParquetDataAsync(item.Path, chunks, notes, ct).ConfigureAwait(false); }
        else if (item.Ext == ".rtf" || options is not null && item.Ext is ".html" or ".htm")
        { extractor = "rich-document"; await RichDocumentAsync(item, settings, chunks, notes, ct).ConfigureAwait(false); }
        else if (item.Kind == FileKind.Text)
        {
            var text = TextOps.Decode(await TextOps.ReadFileAsync(item.Path, ct).ConfigureAwait(false)).Text;
            extractor = TextChunks(text, item.Ext, chunks, notes, options, ct);
        }
        else
            throw new ToolException($"CtxDrop does not have a context extractor for {item.Name} yet.");

        if (options?.AnalyzeData == true && item.Kind == FileKind.Document && (SheetExts.Contains(item.Ext) || OdsExts.Contains(item.Ext)))
            SheetProfiles(chunks, notes, ct);
        if (cellCapture?.Truncated == true) notes.Add("Sheet profiles reached the 2 million cell, 256 column or 100000 row capture limit. Raw cited rows remain available.");
        bool truncated = chunks.Count > MaxChunks;
        if (truncated)
        {
            chunks.RemoveRange(MaxChunks, chunks.Count - MaxChunks);
            notes.Add($"Only the first {MaxChunks} chunks are kept.");
        }
        var format = item.Format.Length > 0 ? item.Format : item.Ext.TrimStart('.');
        return new ContextObject(sha, item.Name, format, item.Kind.ToString().ToLowerInvariant(), item.Size, extractor, chunks, truncated, notes);
    }

    static string TextChunks(string text, string extension, List<ContextChunk> chunks, List<string> notes,
        ContextExtractionOptions? options, CancellationToken ct)
    {
        string extractor;
        if (MarkdownExts.Contains(extension)) { extractor = "markdown"; Markdown(text, chunks); }
        else if (SubtitleExts.Contains(extension)) { extractor = "subtitles"; SubtitleCues(text, null, chunks); }
        else if (extension is ".csv" or ".tsv")
        {
            extractor = "csv"; Csv(text, extension == ".tsv" ? '\t' : ',', chunks);
            if (options?.AnalyzeData == true) DataProfile(DataOps.ParseCsv(text, extension == ".tsv" ? '\t' : ',').Select(r => r.ToArray()).ToArray(), chunks, notes, ct);
        }
        else if (extension == ".json" && options?.AnalyzeData == true) { extractor = "json"; JsonData(text, chunks, notes, ct); }
        else if (CodeExts.Contains(extension))
        {
            extractor = "code"; Blocks(text, "code", chunks);
            if (options?.AnalyzeCode == true) CodeSummary(text, extension, chunks, notes, ct);
        }
        else { extractor = "text"; Blocks(text, "paragraph", chunks); }
        return extractor;
    }

    internal static ContextObject ExtractTextSnapshot(string name, byte[] bytes, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var chunks = new List<ContextChunk>();
        var notes = new List<string>();
        string extension = Path.GetExtension(name).ToLowerInvariant();
        var extractor = TextChunks(TextOps.Decode(bytes).Text, extension, chunks, notes, null, ct);
        bool truncated = chunks.Count > MaxChunks;
        if (truncated)
        {
            chunks.RemoveRange(MaxChunks, chunks.Count - MaxChunks);
            notes.Add($"Only the first {MaxChunks} chunks are kept.");
        }
        ct.ThrowIfCancellationRequested();
        return new ContextObject(Convert.ToHexStringLower(SHA256.HashData(bytes)), name, "text",
            "text", bytes.LongLength, extractor, chunks, truncated, notes);
    }

    static async Task<string> HashAsync(string path, CancellationToken ct)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false));
    }

    // ── Plain text and code ─────────────────────────────────────────────────────

    static string[] Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    /// <summary>Blocks of lines between blank lines, each with its line range.</summary>
    internal static void Blocks(string text, string type, List<ContextChunk> chunks)
    {
        var lines = Lines(text);
        int start = -1;
        for (int i = 0; i <= lines.Length; i++)
        {
            bool blank = i == lines.Length || lines[i].Trim().Length == 0;
            if (!blank && start < 0) start = i;
            if (blank && start >= 0)
            {
                chunks.Add(new ContextChunk(type, string.Join("\n", lines[start..i]).TrimEnd(), new ChunkLocation(LineStart: start + 1, LineEnd: i)));
                start = -1;
                if (chunks.Count > MaxChunks) return;
            }
        }
    }

    // ── Markdown ────────────────────────────────────────────────────────────────

    static readonly Regex Heading = new(@"^ {0,3}(#{1,6})[ \t]+(.*?)[ \t]*#*[ \t]*$", RegexOptions.CultureInvariant);
    static readonly Regex ListItem = new(@"^\s*([-*+]|\d{1,9}[.)])[ \t]+", RegexOptions.CultureInvariant);
    static readonly Regex Fence = new(@"^ {0,3}(`{3,}|~{3,})", RegexOptions.CultureInvariant);
    static readonly Regex TableRule = new(@"^\s*\|?\s*:?-{3,}:?\s*(\|\s*:?-{3,}:?\s*)*\|?\s*$", RegexOptions.CultureInvariant);

    internal static void Markdown(string text, List<ContextChunk> chunks)
    {
        var lines = Lines(text);
        int i = 0;
        void Add(string type, int from, int to, string body, int? level = null) =>
            chunks.Add(new ContextChunk(type, body, new ChunkLocation(LineStart: from + 1, LineEnd: to + 1), level));

        while (i < lines.Length && chunks.Count <= MaxChunks)
        {
            var line = lines[i];
            if (line.Trim().Length == 0) { i++; continue; }

            if (Fence.Match(line) is { Success: true } f)
            {
                var mark = f.Groups[1].Value;
                int start = i++;
                while (i < lines.Length && !lines[i].TrimStart().StartsWith(mark, StringComparison.Ordinal)) i++;
                int end = Math.Min(i, lines.Length - 1);
                Add("code", start, end, string.Join("\n", lines[(start + 1)..Math.Min(i, lines.Length)]));
                i++;
                continue;
            }
            if (Heading.Match(line) is { Success: true } h)
            {
                Add("heading", i, i, h.Groups[2].Value, h.Groups[1].Length);
                i++;
                continue;
            }
            if (line.TrimStart().StartsWith('|') && i + 1 < lines.Length && TableRule.IsMatch(lines[i + 1]))
            {
                int start = i;
                var rows = new List<string> { Cells(line) };
                i += 2;
                while (i < lines.Length && lines[i].TrimStart().StartsWith('|')) rows.Add(Cells(lines[i++]));
                Add("table", start, i - 1, string.Join("\n", rows));
                continue;
            }
            if (ListItem.IsMatch(line))
            {
                int start = i++;
                while (i < lines.Length && lines[i].Trim().Length > 0
                       && (ListItem.IsMatch(lines[i]) || char.IsWhiteSpace(lines[i][0])) && !Fence.IsMatch(lines[i])) i++;
                Add("list", start, i - 1, string.Join("\n", lines[start..i].Select(l => l.TrimEnd())));
                continue;
            }
            {
                int start = i++;
                while (i < lines.Length && lines[i].Trim().Length > 0 && !Heading.IsMatch(lines[i]) && !Fence.IsMatch(lines[i])
                       && !ListItem.IsMatch(lines[i]) && !lines[i].TrimStart().StartsWith('|')) i++;
                Add("paragraph", start, i - 1, string.Join(" ", lines[start..i].Select(l => l.Trim())));
            }
        }
    }

    static string Cells(string row) =>
        string.Join(" | ", row.Trim().Trim('|').Split('|').Select(c => c.Trim()));

    // ── CSV / TSV ───────────────────────────────────────────────────────────────

    internal static void Csv(string text, char delim, List<ContextChunk> chunks)
    {
        var rows = DataOps.ParseCsv(text, delim);
        if (rows.Count == 0) return;
        var header = string.Join(" | ", rows[0]);
        for (int r = 1; r < rows.Count && chunks.Count <= MaxChunks; r += CsvRowsPerChunk)
        {
            int end = Math.Min(rows.Count, r + CsvRowsPerChunk);
            var body = new StringBuilder(header);
            for (int k = r; k < end; k++) body.Append('\n').Append(string.Join(" | ", rows[k]));
            chunks.Add(new ContextChunk("table", body.ToString(), new ChunkLocation(RowStart: r, RowEnd: end - 1)));
        }
        if (rows.Count == 1) chunks.Add(new ContextChunk("table", header, new ChunkLocation(RowStart: 0, RowEnd: 0)));
    }

    // ── Word (.docx) ────────────────────────────────────────────────────────────

    internal static void Docx(string path, List<ContextChunk> chunks, List<string> notes, CancellationToken ct)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry("word/document.xml") ?? throw new ToolException("This Word file has no document part.");
        if (entry.Length > MaxXmlBytes) throw new ToolException("The document text is too large.");
        using var stream = entry.Open();
        using var xml = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, MaxCharactersInDocument = MaxXmlBytes,
        });

        int paragraph = 0, table = 0, tableDepth = 0, row = 0;
        var text = new StringBuilder();
        string? style = null;
        int? outline = null;
        bool numbered = false;
        var cells = new List<string>();
        var cell = new StringBuilder();
        var comments = WordComments(zip);
        var pending = new List<(string Type, string Text)>();   // comments and tracked changes of the current paragraph
        TrackedChange? change = null;
        bool anyChange = false;

        xml.MoveToContent();
        while (!xml.EOF)
        {
            ct.ThrowIfCancellationRequested();
            if (xml.NamespaceURI != W) { xml.Read(); continue; }
            // ReadElementContentAsString moves past the element, so the loop must not read again after it.
            // Deleted text (delText) is not part of the paragraph; it is kept only in the change record.
            if (xml.NodeType == XmlNodeType.Element && xml.LocalName is "t" or "delText")
            {
                bool deleted = xml.LocalName == "delText";
                var s = xml.ReadElementContentAsString();
                if (!deleted) text.Append(s);
                change?.Text.Append(s);
                continue;
            }
            if (xml.NodeType == XmlNodeType.Element)
            {
                switch (xml.LocalName)
                {
                    case "ins" or "del" when !xml.IsEmptyElement && change is null:
                        change = new TrackedChange(xml.LocalName == "ins" ? "inserted" : "deleted", xml.GetAttribute("author", W) ?? "", new StringBuilder());
                        break;
                    case "commentReference":
                        if (xml.GetAttribute("id", W) is { } cid && comments.TryGetValue(cid, out var c))
                            pending.Add(("comment", c.Author.Length > 0 ? $"{c.Author}: {c.Text}" : c.Text));
                        break;
                    case "tbl":
                        if (++tableDepth == 1) { table++; row = 0; }
                        break;
                    case "tr" when tableDepth == 1:
                        cells.Clear();
                        break;
                    case "tc" when tableDepth == 1:
                        cell.Clear();
                        break;
                    case "p":
                        text.Clear(); style = null; outline = null; numbered = false;
                        if (xml.IsEmptyElement) EndParagraph();
                        break;
                    case "pStyle": style = xml.GetAttribute("val", W); break;
                    case "outlineLvl": outline = int.TryParse(xml.GetAttribute("val", W), NumberStyles.None, CultureInfo.InvariantCulture, out var o) ? o : null; break;
                    case "numPr": numbered = true; break;
                    case "tab": text.Append('\t'); break;
                    case "br" or "cr": text.Append('\n'); break;
                }
            }
            else if (xml.NodeType == XmlNodeType.EndElement)
            {
                switch (xml.LocalName)
                {
                    case "ins" or "del" when change is { } ch && (xml.LocalName == "ins") == (ch.Kind == "inserted"):
                        var changed = ch.Text.ToString().Trim();
                        if (changed.Length > 0)
                        {
                            pending.Add(("change", (ch.Author.Length > 0 ? ch.Author + " " : "") + $"{ch.Kind}: \"{changed}\""));
                            anyChange = true;
                        }
                        change = null;
                        break;
                    case "p": EndParagraph(); break;
                    case "tc" when tableDepth == 1: cells.Add(cell.ToString().Trim()); break;
                    case "tr" when tableDepth == 1:
                        row++;
                        if (cells.Any(c => c.Length > 0))
                            chunks.Add(new ContextChunk("table", string.Join(" | ", cells), new ChunkLocation(Table: table, Row: row)));
                        break;
                    case "tbl": tableDepth--; break;
                }
            }
            if (chunks.Count > MaxChunks) return;
            xml.Read();
        }
        if (anyChange) notes.Add("The text includes tracked insertions and leaves out tracked deletions. Each change is also a \"change\" chunk.");

        void EndParagraph()
        {
            var t = text.ToString().Trim();
            text.Clear();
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
                {
                    if (HeadingLevel(style, outline) is { } level) chunks.Add(new ContextChunk("heading", t, loc, level));
                    else chunks.Add(new ContextChunk(numbered ? "list" : "paragraph", t, loc));
                }
            }
            foreach (var (type, value) in pending) chunks.Add(new ContextChunk(type, value, loc));
            pending.Clear();
        }
    }

    sealed record TrackedChange(string Kind, string Author, StringBuilder Text);

    /// <summary>The comments part: id → (author, text). Empty when the file has no comments.</summary>
    static Dictionary<string, (string Author, string Text)> WordComments(ZipArchive zip)
    {
        var map = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        var target = Rels(zip, "word/document.xml").FirstOrDefault(r => r.Type.EndsWith("/comments", StringComparison.Ordinal))?.Target ?? "word/comments.xml";
        using var xml = OpenPart(zip, target);
        if (xml is null) return map;
        string? id = null, author = null;
        var body = new StringBuilder();
        var para = new StringBuilder();
        while (!xml.EOF)
        {
            if (xml.NodeType == XmlNodeType.Element && xml.NamespaceURI == W && xml.LocalName == "t") { para.Append(xml.ReadElementContentAsString()); continue; }
            if (xml.NamespaceURI == W)
            {
                if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "comment")
                { id = xml.GetAttribute("id", W); author = xml.GetAttribute("author", W); body.Clear(); }
                else if (xml.NodeType == XmlNodeType.EndElement && xml.LocalName == "p" && para.Length > 0)
                { body.Append(body.Length > 0 ? " " : "").Append(para.ToString().Trim()); para.Clear(); }
                else if (xml.NodeType == XmlNodeType.EndElement && xml.LocalName == "comment" && id is not null)
                { map[id] = (author ?? "", body.ToString()); id = null; }
            }
            xml.Read();
        }
        return map;
    }

    /// <summary>"Title" → 1, "Heading2" → 2; or the paragraph's outline level (0-based in the file).</summary>
    internal static int? HeadingLevel(string? style, int? outline)
    {
        if (style is not null)
        {
            if (style.Equals("Title", StringComparison.OrdinalIgnoreCase)) return 1;
            if (style.StartsWith("Heading", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(style.AsSpan(7), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 9)
                return n;
        }
        return outline is >= 0 and <= 8 ? outline + 1 : null;
    }

    // ── ZIP ─────────────────────────────────────────────────────────────────────

    internal static void Zip(string path, List<ContextChunk> chunks, List<string> notes, CancellationToken ct)
    {
        using var zip = ZipFile.OpenRead(path);
        foreach (var e in zip.Entries.OrderBy(e => e.FullName, StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            if (e.FullName.EndsWith('/')) continue;
            chunks.Add(new ContextChunk("entry",
                string.Create(CultureInfo.InvariantCulture, $"{e.FullName} ({e.Length} bytes, CRC-32 {e.Crc32:x8})"),
                new ChunkLocation(EntryPath: e.FullName)));
            if (chunks.Count > MaxChunks) return;
        }
        notes.Add("The files inside the archive are listed, not opened.");
    }

    // ── Output ──────────────────────────────────────────────────────────────────

    public static JsonObject ToJson(ContextObject o) => new()
    {
        ["schema"] = Schema,
        ["file"] = new JsonObject
        {
            ["id"] = "sha256:" + o.Sha256, ["name"] = o.Name, ["format"] = o.Format, ["kind"] = o.Kind, ["size"] = o.Size,
        },
        ["extractor"] = o.Extractor,
        ["tier"] = ContextTier(o),
        ["truncated"] = o.Truncated,
        ["notes"] = new JsonArray([.. o.Notes.Select(n => (JsonNode?)JsonValue.Create(n))]),
        ["chunks"] = new JsonArray([.. o.Chunks.Select((c, n) => (JsonNode?)ChunkJson(c, n + 1))]),
    };

    static string ContextTier(ContextObject context)
    {
        if (context.Chunks.Any(c => c.Tier is not (null or "ocr")))
            return string.Join('+', context.Chunks.Select(c => c.Tier ?? "text").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        return context.Chunks.Any(c => c.Tier == "ocr")
            ? context.Chunks.Any(c => c.Tier is null && c.Type != "details") ? "text+ocr" : "ocr" : "text";
    }

    static JsonObject ChunkJson(ContextChunk c, int n)
    {
        var j = new JsonObject { ["id"] = "c" + n.ToString(CultureInfo.InvariantCulture), ["type"] = c.Type };
        if (c.Level is { } level) j["level"] = level;
        if (c.Tier is { } tier) j["tier"] = tier;
        j["text"] = c.Text;
        if (c.Cells is not null) j["cells"] = new JsonArray([.. c.Cells.Select(row => (JsonNode)new JsonArray([.. row.Select(cell => (JsonNode?)JsonValue.Create(cell))]))]);
        var loc = new JsonObject();
        var l = c.Loc;
        if (l.LineStart is { } ls) { loc["line_start"] = ls; loc["line_end"] = l.LineEnd ?? ls; }
        if (l.Paragraph is { } p) loc["paragraph"] = p;
        if (l.Table is { } t) loc["table"] = t;
        if (l.Row is { } r) loc["row"] = r;
        if (l.RowStart is { } rs) { loc["row_start"] = rs; loc["row_end"] = l.RowEnd ?? rs; }
        if (l.EntryPath is { } e) loc["path"] = e;
        if (l.Page is { } pg) loc["page"] = pg;
        if (l.Slide is { } sl) loc["slide"] = sl;
        if (l.Sheet is { } sh) loc["sheet"] = sh;
        if (l.Range is { } rg) loc["range"] = rg;
        if (l.Track is { } tr) loc["track"] = tr;
        if (l.StartMs is { } ms) { loc["time_start"] = ms / 1000.0; loc["time_end"] = (l.EndMs ?? ms) / 1000.0; }
        if (l.Box is { } bx) loc["box"] = new JsonObject { ["x"] = bx.X, ["y"] = bx.Y, ["w"] = bx.W, ["h"] = bx.H };
        j["loc"] = loc;
        return j;
    }

    /// <summary>A short, readable citation: "lines 3–5", "paragraph 12", "table 2, row 4", "rows 1–50", "a/b.txt".</summary>
    public static string Cite(ChunkLocation l) => l switch
    {
        { StartMs: { } s, Track: { } tr } => $"subtitle track {tr}, {Clock(s)}–{Clock(l.EndMs ?? s)}",
        { StartMs: { } s } => $"{Clock(s)}–{Clock(l.EndMs ?? s)}",
        { LineStart: { } a, LineEnd: { } b } when a != b => $"lines {a}–{b}",
        { LineStart: { } a } => $"line {a}",
        { Slide: { } s, Row: { } r } => $"slide {s}, table row {r}",
        { Slide: { } s } => $"slide {s}",
        { Page: { } p } => $"page {p}",
        { Sheet: { } sh, Range: { } rg } => $"{sh}!{rg}",
        { Table: { } t, Row: { } r } => $"table {t}, row {r}",
        { Paragraph: { } p } => $"paragraph {p}",
        { RowStart: { } a, RowEnd: { } b } when a != b => $"rows {a}–{b}",
        { RowStart: { } a } => $"row {a}",
        { EntryPath: { } e } => e,
        { Box: { } b } => $"at {b.X},{b.Y} ({b.W}×{b.H} px)",
        _ => "whole file",
    };

    /// <summary>The same object as Markdown: headings stay headings, and every other chunk ends with its citation.</summary>
    public static string ToMarkdown(ContextObject o)
    {
        var sb = new StringBuilder();
        sb.Append("<!-- ").Append(Schema).Append(" · sha256:").Append(o.Sha256).Append(" · extractor: ").Append(o.Extractor).Append(" -->\n");
        sb.Append("# ").Append(o.Name).Append("\n\n");
        foreach (var n in o.Notes) sb.Append("> ").Append(n).Append("\n\n");
        foreach (var c in o.Chunks)
        {
            var cite = Cite(c.Loc);
            switch (c.Type)
            {
                case "heading":
                    sb.Append(new string('#', Math.Min(6, (c.Level ?? 1) + 1))).Append(' ').Append(c.Text).Append(" <!-- ").Append(cite).Append(" -->\n\n");
                    break;
                case "code":
                    // The fence is longer than any run of backticks inside the code, so the code cannot end it early.
                    var fence = new string('`', Math.Max(3, LongestRun(c.Text, '`') + 1));
                    sb.Append(fence).Append('\n').Append(c.Text).Append('\n').Append(fence).Append("\n*(").Append(cite).Append(")*\n\n");
                    break;
                case "list" when !ListItem.IsMatch(c.Text):
                    // A Word list item is one paragraph with no marker in its text.
                    sb.Append("- ").Append(c.Text).Append("\n*(").Append(cite).Append(")*\n\n");
                    break;
                case "comment" or "change" or "notes":
                    // Quoted and labeled, so they do not read as the document's own text.
                    var label = c.Type switch { "comment" => "Comment", "change" => "Change", _ => "Speaker notes" };
                    sb.Append("> **").Append(label).Append(":** ").Append(c.Text.Replace("\n", "\n> ")).Append("\n*(").Append(cite).Append(")*\n\n");
                    break;
                default:
                    sb.Append(c.Text).Append("\n*(").Append(cite).Append(")*\n\n");
                    break;
            }
        }
        return sb.ToString().TrimEnd() + "\n";
    }

    static int LongestRun(string s, char ch)
    {
        int best = 0, run = 0;
        foreach (var c in s) { run = c == ch ? run + 1 : 0; best = Math.Max(best, run); }
        return best;
    }
}
