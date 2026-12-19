using System.Text;

namespace CtxDrop.Core;

internal enum PdfOcrHint { Unknown, TextLayer, Recommend, MissingTools }

/// <summary>Small allow-listed PDF profile for an advisory signal. It does not decode
/// streams, resolve filters or load PDF objects with a general-purpose parser.</summary>
internal static class BoundedPdfScan
{
    const int MaxObjects = 64;
    const int MaxTokens = 4_096;
    const int MaxContent = 2_048;
    internal static readonly TimeSpan Budget = TimeSpan.FromMilliseconds(250);

    internal readonly record struct Observation(string Path, FileIdentity Identity, FileFingerprint Fingerprint,
        PdfScanStatus Status);

    internal static IReadOnlyDictionary<string, PdfScanStatus> Inspect(IReadOnlyList<InputItem> selection, CancellationToken ct)
    {
        var result = new Dictionary<string, PdfScanStatus>(PathIdentity.Comparer);
        if (!OperatingSystem.IsWindows() || selection.Count is <= 0 or > PdfScanEvidence.MaxSelection ||
            selection.Any(i => !IsSelectedPdf(i))) return result;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(Budget);
        var observations = new List<Observation>();
        foreach (var item in selection)
        {
            result[item.Path] = PdfScanStatus.Unknown;
            if (deadline.IsCancellationRequested) break;
            try
            {
                if (TryObserve(item.Path, deadline.Token) is { } observed)
                    observations.Add(observed);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { break; }
        }

        foreach (var observed in observations)
        {
            if (deadline.IsCancellationRequested) break;
            try
            {
                // Do not recommend based on an observation for a replaced or changed file.
                if (IsCurrent(observed)) result[observed.Path] = observed.Status;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { }
        }
        ct.ThrowIfCancellationRequested();
        return result;
    }

    internal static bool IsCurrent(Observation observed)
    {
        using var pin = Open(observed.Path);
        return pin.Identity() == observed.Identity && pin.Fingerprint() == observed.Fingerprint;
    }

    internal static PdfOcrHint Hint(ActionMenuLeaf leaf, IReadOnlyList<InputItem> selection,
        IReadOnlyDictionary<string, PdfScanStatus> observations)
    {
        if (PdfScanEvidence.ShouldRecommend(leaf, selection, observations)) return PdfOcrHint.Recommend;
        if (leaf.Action.Id != "doc.pdf.ocr" || selection.Count is <= 0 or > PdfScanEvidence.MaxSelection ||
            leaf.Targets.Count != selection.Count || !selection.All(item =>
                leaf.Targets.Any(target => PathIdentity.Comparer.Equals(target.Path, item.Path))))
            return PdfOcrHint.Unknown;
        if (selection.All(item => observations.GetValueOrDefault(item.Path) == PdfScanStatus.TextLayer))
            return PdfOcrHint.TextLayer;
        if (!leaf.Enabled && selection.All(item => observations.GetValueOrDefault(item.Path) == PdfScanStatus.Scanned))
            return PdfOcrHint.MissingTools;
        return PdfOcrHint.Unknown;
    }

    internal static bool IsSelectedPdf(InputItem i) =>
        i is { Readable: true, CloudOnly: false, Root: null, Kind: FileKind.Document, Format: "pdf", Ext: ".pdf" }
        && i.Size is > 0 and <= PdfScanEvidence.MaxInputBytes;

    internal static Observation? TryObserve(string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var pin = Open(path);
        var identity = pin.Identity();
        var fingerprint = pin.Fingerprint();
        if (fingerprint.Size is <= 0 or > PdfScanEvidence.MaxInputBytes) return null;
        byte[] bytes = new byte[(int)fingerprint.Size];
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (file.Length != bytes.Length) return null;
            file.ReadExactly(bytes);
        }
        ct.ThrowIfCancellationRequested();
        var status = Analyze(bytes, ct);
        return status != PdfScanStatus.Unknown && pin.Fingerprint() == fingerprint ? new(path, identity, fingerprint, status) : null;
    }

    static WindowsRestoreHandle Open(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.Length > 259 ||
            !Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase) ||
            MutationPathPolicy.System.Check(path) is not null)
            throw new IOException("The PDF is not an ordinary local file.");
        return WindowsRestoreHandle.Open(path, forRemoval: false, requireLocalContent: true);
    }

    internal static PdfScanStatus Analyze(byte[] bytes, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (bytes.Length is < 100 or > PdfScanEvidence.MaxInputBytes ||
            !bytes.AsSpan().StartsWith("%PDF-1."u8) || bytes[7] is < (byte)'0' or > (byte)'7' ||
            bytes[8] is not (10 or 13)) return PdfScanStatus.Unknown;
        try
        {
            var budget = new TokenBudget(ct);
            var tail = bytes.AsSpan(Math.Max(0, bytes.Length - 256));
            int startXref = tail.LastIndexOf("startxref"u8);
            if (startXref < 0) return PdfScanStatus.Unknown;
            int tailAt = bytes.Length - tail.Length + startXref;
            var terminal = new Reader(bytes, tailAt + "startxref".Length, bytes.Length, budget);
            int xrefAt = terminal.Integer();
            terminal.RawEof();
            if (xrefAt < 9 || xrefAt >= tailAt) return PdfScanStatus.Unknown;
            var xref = new Reader(bytes, xrefAt, tailAt, budget);
            xref.Expect("xref");
            if (xref.Integer() != 0) return PdfScanStatus.Unknown;
            int count = xref.Integer();
            if (count is < 4 or > MaxObjects) return PdfScanStatus.Unknown;
            if (xref.Integer() != 0 || xref.Integer() != 65535) return PdfScanStatus.Unknown;
            xref.Expect("f");
            var offsets = new List<(int Id, int Offset)>();
            for (int i = 1; i < count; i++)
            {
                int offset = xref.Integer();
                if (offset < 9 || offset >= xrefAt || xref.Integer() != 0) return PdfScanStatus.Unknown;
                xref.Expect("n");
                offsets.Add((i, offset));
            }
            xref.Expect("trailer");
            var trailer = xref.Dictionary();
            if (!Fields(trailer, "Root", "Size") || Num(trailer, "Size") != count || !xref.End())
                return PdfScanStatus.Unknown;
            offsets.Sort((a, b) => a.Offset.CompareTo(b.Offset));
            if (!new Reader(bytes, 8, offsets[0].Offset, budget).End()) throw Bad();
            var objects = new Dictionary<int, Part>();
            for (int i = 0; i < offsets.Count; i++)
            {
                var (id, offset) = offsets[i];
                int end = i == offsets.Count - 1 ? xrefAt : offsets[i + 1].Offset;
                var objectReader = new Reader(bytes, offset, end, budget);
                if (objectReader.Integer() != id || objectReader.Integer() != 0) throw Bad();
                objectReader.Expect("obj");
                var dictionary = objectReader.Dictionary();
                int streamStart = 0, streamLength = 0;
                string endWord = objectReader.Token();
                if (endWord == "stream")
                {
                    streamLength = Length(dictionary, "Length");
                    streamStart = objectReader.SkipStream(streamLength);
                    endWord = objectReader.Token();
                }
                if (endWord != "endobj" || !objectReader.End()) throw Bad();
                objects.Add(id, new(dictionary, streamStart, streamLength));
            }
            Part PartFor(int id) => objects.TryGetValue(id, out var value) ? value : throw Bad();
            Map Object(int id)
            {
                var part = PartFor(id);
                return part.Start == 0 ? part.Dict : throw Bad();
            }

            var root = Object(Ref(trailer, "Root"));
            if (!Fields(root, "Type", "Pages") || Name(root, "Type") != "Catalog") throw Bad();
            int pagesId = Ref(root, "Pages");
            var pages = Object(pagesId);
            if (!Fields(pages, "Type", "Kids", "Count") || Name(pages, "Type") != "Pages") throw Bad();
            var kids = List(pages, "Kids");
            if (kids.Count is <= 0 or > PdfScanEvidence.MaxPages || Num(pages, "Count") != kids.Count) throw Bad();
            var observed = new List<PdfScanPage>();
            var pageIds = new HashSet<int>();
            foreach (var kid in kids)
            {
                if (kid is not RefId pageRef || !pageIds.Add(pageRef.Id)) throw Bad();
                var page = Object(pageRef.Id);
                if (!Fields(page, "Type", "Parent", "MediaBox", "Resources", "Contents") ||
                    Name(page, "Type") != "Page" || Ref(page, "Parent") != pagesId) throw Bad();
                var box = List(page, "MediaBox");
                if (box.Count != 4 || box[0] is not 0d || box[1] is not 0d ||
                    box[2] is not double width || box[3] is not double height ||
                    width is < 1 or > 2_000 || height is < 1 or > 2_000) throw Bad();
                var resources = MapFor(page, "Resources");
                var contents = PartFor(Ref(page, "Contents"));
                if (!Fields(contents.Dict, "Length") || contents.Start <= 0 ||
                    contents.Length is <= 0 or > MaxContent) throw Bad();
                var commands = new Reader(bytes, contents.Start, contents.Start + contents.Length, budget);
                string op = commands.Token();
                if (op == "q")
                {
                    double w = commands.Number(), y = commands.Number(), x = commands.Number(), h = commands.Number(),
                        left = commands.Number(), bottom = commands.Number();
                    commands.Expect("cm");
                    string key = commands.NameToken();
                    commands.Expect("Do");
                    commands.Expect("Q");
                    if (x != 0 || y != 0 || w <= 0 || h <= 0 || !commands.End() || !Fields(resources, "XObject"))
                        throw Bad();
                    var xObjects = MapFor(resources, "XObject");
                    if (xObjects.Count != 1) throw Bad();
                    var image = PartFor(Ref(xObjects, key));
                    if (!Fields(image.Dict, "Type", "Subtype", "Width", "Height", "ColorSpace", "BitsPerComponent", "Length") ||
                        Name(image.Dict, "Type") != "XObject" || Name(image.Dict, "Subtype") != "Image" ||
                        Num(image.Dict, "BitsPerComponent") != 8 || image.Start == 0)
                        throw Bad();
                    int px = Length(image.Dict, "Width"), py = Length(image.Dict, "Height");
                    int channels = Name(image.Dict, "ColorSpace") switch { "DeviceGray" => 1, "DeviceRGB" => 3, _ => throw Bad() };
                    if ((long)px * py * channels != image.Length) throw Bad();
                    observed.Add(new(PdfPageTextEvidence.Absent,
                        PdfScanEvidence.IsPageSizedRaster(width, height, left, bottom, left + w, bottom + h, px, py)));
                }
                else if (op == "BT")
                {
                    string key = commands.NameToken();
                    if (commands.Number() <= 0) throw Bad();
                    commands.Expect("Tf");
                    commands.Number(); commands.Number();
                    commands.Expect("Td");
                    if (!commands.Literal().Any(char.IsAsciiLetterOrDigit)) throw Bad();
                    commands.Expect("Tj"); commands.Expect("ET");
                    if (!commands.End() || !Fields(resources, "Font")) throw Bad();
                    var fonts = MapFor(resources, "Font");
                    var font = Object(Ref(fonts, key));
                    if (!Fields(font, "Type", "Subtype", "BaseFont") || Name(font, "Type") != "Font" ||
                        Name(font, "Subtype") != "Type1" || Name(font, "BaseFont") != "Helvetica") throw Bad();
                    observed.Add(new(PdfPageTextEvidence.Present, false));
                }
                else throw Bad();
            }
            return PdfScanEvidence.Classify(bytes.Length, kids.Count, false, true, observed);
        }
        catch (InvalidDataException) { return PdfScanStatus.Unknown; }
    }

    sealed record Part(Map Dict, int Start, int Length);
    sealed record RefId(int Id);
    sealed record PdfName(string Value);
    sealed class Map : Dictionary<string, object>;
    static InvalidDataException Bad() => new();
    static bool Fields(Map map, params string[] names) => map.Count == names.Length && names.All(map.ContainsKey);
    static object Read(Map map, string key) => map.TryGetValue(key, out var value) ? value : throw Bad();
    static double Num(Map map, string key) => Read(map, key) is double d ? d : throw Bad();
    static int Length(Map map, string key)
    {
        double d = Num(map, key);
        return d is >= 0 and <= PdfScanEvidence.MaxInputBytes && d == Math.Truncate(d) ? (int)d : throw Bad();
    }
    static string Name(Map map, string key) => Read(map, key) is PdfName n ? n.Value : throw Bad();
    static int Ref(Map map, string key) => Read(map, key) is RefId r ? r.Id : throw Bad();
    static Map MapFor(Map map, string key) => Read(map, key) as Map ?? throw Bad();
    static List<object> List(Map map, string key) => Read(map, key) as List<object> ?? throw Bad();

    sealed class TokenBudget(CancellationToken ct)
    {
        int tokens;
        public void Check() => ct.ThrowIfCancellationRequested();
        public void Token()
        {
            Check();
            if (++tokens > MaxTokens) throw Bad();
        }
    }

    sealed class Reader(byte[] bytes, int cursor, int end, TokenBudget budget)
    {
        static bool Space(byte b) => b is 9 or 10 or 12 or 13 or 32;
        static bool Delimiter(byte b) => Space(b) || b is (byte)'/' or (byte)'(' or (byte)')' or
            (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'%';

        void Skip()
        {
            while (cursor < end)
            {
                if ((cursor & 255) == 0) budget.Check();
                if (Space(bytes[cursor])) { cursor++; continue; }
                if (bytes[cursor] != '%') return;
                int line = 0;
                while (cursor < end && bytes[cursor] is not (10 or 13))
                {
                    if (++line > 512) throw Bad();
                    cursor++;
                }
            }
        }

        public bool End() { Skip(); return cursor == end; }
        bool Next(string token)
        {
            Skip();
            if (cursor + token.Length > end) return false;
            for (int i = 0; i < token.Length; i++) if (bytes[cursor + i] != token[i]) return false;
            return true;
        }

        public string Token()
        {
            budget.Token();
            Skip();
            int start = cursor;
            if (cursor >= end) throw Bad();
            if (bytes[cursor] is (byte)'[' or (byte)']' or (byte)'(' or (byte)')') cursor++;
            else if (Next("<<") || Next(">>")) cursor += 2;
            else
            {
                if (bytes[cursor] == '/') cursor++;
                while (cursor < end && !Delimiter(bytes[cursor]))
                {
                    if (bytes[cursor] is < 33 or > 126 || cursor - start >= 64) throw Bad();
                    cursor++;
                }
            }
            if (cursor == start) throw Bad();
            return Encoding.ASCII.GetString(bytes, start, cursor - start);
        }

        public void Expect(string token) { if (Token() != token) throw Bad(); }
        public int Integer() => int.TryParse(Token(), NumberStyles.None, CultureInfo.InvariantCulture, out int value)
            ? value : throw Bad();
        public double Number() => ParseNumber(Token());
        static double ParseNumber(string text) => double.TryParse(text, NumberStyles.AllowLeadingSign |
            NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)
            ? value : throw Bad();
        public string NameToken() => NameToken(Token());
        static string NameToken(string text) => text.StartsWith('/') && text.Length > 1 &&
            text.AsSpan(1).ToArray().All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.')
            ? text[1..] : throw Bad();

        public string Literal()
        {
            Expect("(");
            int start = cursor;
            while (cursor < end && bytes[cursor] != ')')
            {
                if (bytes[cursor] is < 32 or > 126 or (byte)'(' or (byte)'\\' || cursor - start > 256)
                    throw Bad();
                cursor++;
            }
            if (cursor >= end) throw Bad();
            return Encoding.ASCII.GetString(bytes, start, cursor++ - start);
        }

        public Map Dictionary() => Value(0) as Map ?? throw Bad();
        object Value(int depth)
        {
            if (depth > 7) throw Bad();
            var word = Token();
            if (word == "<<")
            {
                var map = new Map();
                while (!Next(">>"))
                    if (map.Count >= 16 || !map.TryAdd(NameToken(), Value(depth + 1))) throw Bad();
                Expect(">>");
                return map;
            }
            if (word == "[")
            {
                var items = new List<object>();
                while (!Next("]"))
                {
                    if (items.Count == 16) throw Bad();
                    items.Add(Value(depth + 1));
                }
                Expect("]");
                return items;
            }
            if (word.StartsWith('/')) return new PdfName(NameToken(word));
            double d = ParseNumber(word);
            if (d is > 0 and < MaxObjects && d == Math.Truncate(d) && Next("0"))
            {
                int save = cursor;
                var gen = Token();
                if (gen == "0" && Next("R"))
                {
                    Expect("R");
                    return new RefId((int)d);
                }
                cursor = save;
            }
            return d;
        }

        public int SkipStream(int size)
        {
            if (cursor < end && bytes[cursor] == 13) cursor++;
            if (cursor >= end || bytes[cursor++] != 10 || size > end - cursor) throw Bad();
            int start = cursor;
            cursor += size;
            Expect("endstream");
            return start;
        }

        public void RawEof()
        {
            // Only whitespace and the final EOF marker. Do not accept an appended revision.
            while (cursor < end && Space(bytes[cursor])) cursor++;
            if (cursor + 5 > end || !bytes.AsSpan(cursor, 5).SequenceEqual("%%EOF"u8)) throw Bad();
            cursor += 5;
            while (cursor < end && Space(bytes[cursor])) cursor++;
            if (cursor != end) throw Bad();
        }
    }
}
