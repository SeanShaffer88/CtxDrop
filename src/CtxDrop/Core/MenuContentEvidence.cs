using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace CtxDrop.Core;

/// <summary>A bounded menu classification hint, not proof that an entire document is valid.</summary>
public sealed record MenuEvidence(bool AllowsContentActions, string? Reason)
{
    internal bool Epub { get; init; }
    internal bool Ebook { get; init; }
    internal bool Comic { get; init; }
    internal bool Playlist { get; init; }
    internal bool Pe { get; init; }
    internal bool ContextBundle { get; init; }
}

/// <summary>Menu-only evidence. Inspection is explicit; filtering performs no I/O and preserves legacy action contracts.</summary>
public static class MenuContentEvidence
{
    const int HeaderBytes = 4096, MaxItems = 5000, MaxZipEntries = 2048, MaxZipDirectoryBytes = 2 * 1024 * 1024;
    static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".avif", ".heic", ".tif", ".tiff"];

    public static IReadOnlyDictionary<string, MenuEvidence> Inspect(IReadOnlyList<InputItem> items) => Inspect(items, CancellationToken.None);

    public static IReadOnlyDictionary<string, MenuEvidence> Inspect(IReadOnlyList<InputItem> items, CancellationToken ct)
    {
        var result = new Dictionary<string, MenuEvidence>(PathIdentity.Comparer);
        var budget = new InspectionBudget(ct);
        for (int i = 0; i < items.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var item = items[i];
            if (result.ContainsKey(item.Path)) continue;
            if (i >= MaxItems) { result[item.Path] = No("The menu inspection file limit was reached."); continue; }
            if (budget.Exhausted) { result[item.Path] = No("The shared menu inspection byte limit was reached."); continue; }
            if (FontMetadata.Supports(item.Ext))
            {
                result[item.Path] = item.HasFontMetadata ? Yes() : No("A supported local font name table was not found.");
                continue;
            }
            if (item.Ext == ".msi")
            {
                result[item.Path] = item.HasMsiHeader ? Yes() : No("A supported local MSI header was not found.");
                continue;
            }
            if (!item.Readable || item.CloudOnly) { result[item.Path] = No("Content was not inspected because this file is unavailable or online-only."); continue; }
            try
            {
                using var input = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.Read, HeaderBytes, FileOptions.RandomAccess);
                var header = new byte[HeaderBytes]; int used = (int)Math.Min(input.Length, header.Length);
                budget.Read(input, header.AsSpan(0, used));
                result[item.Path] = InspectOne(item, input, header.AsSpan(0, used), budget);
                item.IsContextBundle = result[item.Path].ContextBundle;
            }
            catch (InspectionLimitException) { result[item.Path] = No("The shared menu inspection byte limit was reached."); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { result[item.Path] = No("The file could not be inspected within the menu's content limits."); }
        }
        return result;
    }

    /// <summary>Uses only captured facts. Universality is classified by the menu tree, not here.</summary>
    public static bool Allows(DropAction action, InputItem item, MenuEvidence evidence)
    {
        if (ShortcutMetadata.IsShortcutAction(action.Id)) return item.HasShortcutMetadata;
        if (!evidence.AllowsContentActions) return false;
        return action.Id switch
        {
            "ebook.cover" => evidence.Epub,
            "ebook.convert" or "ebook.meta" => evidence.Ebook,
            "comic.extract" => evidence.Comic,
            "playlist.copy" => evidence.Playlist,
            "file.peinfo" => evidence.Pe,
            "context.bundle.search" or "context.bundle.schema" => evidence.ContextBundle,
            _ => true,
        };
    }

    /// <summary>Filters evidence before selection/cardinality checks; returned objects are the original inputs.</summary>
    public static IReadOnlyList<InputItem> Targets(DropAction action, IReadOnlyList<InputItem> items, IReadOnlyDictionary<string, MenuEvidence> evidence) =>
        action.Id == SubtitleEmbedding.ActionId && SubtitleEmbedding.CheckSelection(items) is not null ? [] :
            action.Targets(items.Where(item => evidence.TryGetValue(item.Path, out var facts) && Allows(action, item, facts)));

    static MenuEvidence No(string reason) => new(false, reason);
    static MenuEvidence Yes() => new(true, null);

    static MenuEvidence InspectOne(InputItem item, FileStream input, ReadOnlySpan<byte> header, InspectionBudget budget)
    {
        if (header.StartsWith("PK\u0003\u0004"u8) || header.StartsWith("PK\u0005\u0006"u8)) return ZipEvidence(item, input, header, budget);
        if (header.StartsWith(new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }))
        {
            string? family = CompoundFamily(input, header, budget);
            return family is not null && item.Kind == FileKind.Document && item.Format == family ? Yes()
                : No("This compound container does not establish the claimed Office document family.");
        }
        if (header.StartsWith("MZ"u8))
        {
            bool pe = false;
            if (header.Length >= 64)
            {
                int offset = BinaryPrimitives.ReadInt32LittleEndian(header[60..64]);
                if (offset >= 64 && offset <= 1024 * 1024 && offset + 4L <= input.Length)
                { Span<byte> signature = stackalloc byte[4]; input.Position = offset; budget.Read(input, signature); pe = signature.SequenceEqual("PE\0\0"u8); }
            }
            return pe ? Yes() with { Pe = true } : No("No bounded PE signature was found in this executable container.");
        }
        var sniffed = Detector.Sniff(header, item.Ext);
        if (sniffed is { } detected)
            return detected.Kind == item.Kind && detected.Format == item.Format ? Yes()
                : No("The content signature does not match this contextual file family.");
        // ISO volume identifiers live beyond the ordinary header, but require only six additional bytes.
        if (item.Ext == ".iso" && input.Length >= 32775)
        {
            Span<byte> volume = stackalloc byte[6]; input.Position = 32768;
            budget.Read(input, volume);
            if (volume[0] is 1 or 2 && volume[1..].SequenceEqual("CD001"u8)) return Yes();
        }
        if (header.Length >= 68 && header[60..68].SequenceEqual("BOOKMOBI"u8) && item.Ext is ".mobi" or ".azw" or ".azw3")
            return Yes() with { Ebook = true };
        if (item.Kind == FileKind.Other && (header.StartsWith("PAR1"u8) || header.StartsWith("OTTO"u8) || header.StartsWith("ttcf"u8)
            || header.StartsWith("wOFF"u8) || header.StartsWith("wOF2"u8) || header.StartsWith(new byte[] { 0, 1, 0, 0 }))) return Yes();
        bool text = IsText(header);
        if (text && item.Kind == FileKind.Document && item.Ext is ".fodt" or ".fods" or ".fodp")
        {
            string xml = DecodeText(header);
            string mime = item.Ext switch { ".fodt" => "application/vnd.oasis.opendocument.text", ".fods" => "application/vnd.oasis.opendocument.spreadsheet", _ => "application/vnd.oasis.opendocument.presentation" };
            return xml.Contains("urn:oasis:names:tc:opendocument:xmlns:office:1.0", StringComparison.Ordinal)
                && (xml.Contains("office:mimetype=\"" + mime + "\"", StringComparison.Ordinal) || xml.Contains("office:mimetype='" + mime + "'", StringComparison.Ordinal))
                ? Yes() : No("The flat document header does not establish its claimed OpenDocument family.");
        }
        if (text && item.Kind == FileKind.Text)
        {
            string prefix = DecodeText(header);
            bool playlist = item.Ext is ".m3u" or ".m3u8" && prefix.Split('\n').Any(line => line.Trim().Length > 0 && !line.TrimStart().StartsWith('#'));
            bool fb2 = item.Ext == ".fb2" && prefix.Contains("<FictionBook", StringComparison.Ordinal);
            return Yes() with { Playlist = playlist, Ebook = fb2, ContextBundle = IsContextBundleHeader(header[..Math.Min(header.Length, Detector.HeaderSize)]) };
        }
        return No("No matching content signature or text evidence was found. Safe file operations remain available.");
    }

    static bool IsText(ReadOnlySpan<byte> header)
    {
        if (header.Length == 0) return true;
        if (header.StartsWith(new byte[] { 0xFF, 0xFE, 0, 0 }) || header.StartsWith(new byte[] { 0, 0, 0xFE, 0xFF })
            || header.StartsWith(new byte[] { 0xFF, 0xFE }) || header.StartsWith(new byte[] { 0xFE, 0xFF }))
        {
            try
            {
                Encoding encoding; int skip;
                if (header.StartsWith(new byte[] { 0xFF, 0xFE, 0, 0 })) { encoding = new UTF32Encoding(false, true, true); skip = 4; }
                else if (header.StartsWith(new byte[] { 0, 0, 0xFE, 0xFF })) { encoding = new UTF32Encoding(true, true, true); skip = 4; }
                else { encoding = new UnicodeEncoding(header[0] == 0xFE, true, true); skip = 2; }
                var characters = new char[HeaderBytes];
                encoding.GetDecoder().Convert(header[skip..], characters, flush: header.Length < HeaderBytes, out _, out int used, out _);
                return !characters.AsSpan(0, used).Contains('\0') && characters.AsSpan(0, used).ToArray().All(c => !char.IsControl(c) || c is '\r' or '\n' or '\t' or '\f');
            }
            catch (DecoderFallbackException) { return false; }
        }
        return Detector.LooksLikeText(header);
    }
    static string DecodeText(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith(new byte[] { 0xFF, 0xFE, 0, 0 })) return Encoding.UTF32.GetString(header[4..]);
        if (header.StartsWith(new byte[] { 0, 0, 0xFE, 0xFF })) return new UTF32Encoding(true, true).GetString(header[4..]);
        if (header.StartsWith(new byte[] { 0xFF, 0xFE })) return Encoding.Unicode.GetString(header[2..]);
        if (header.StartsWith(new byte[] { 0xFE, 0xFF })) return Encoding.BigEndianUnicode.GetString(header[2..]);
        return Encoding.UTF8.GetString(header).TrimStart('\uFEFF');
    }

    internal static bool IsContextBundleHeader(ReadOnlySpan<byte> header)
    {
        header = header[..Math.Min(header.Length, Detector.HeaderSize)];
        if (header.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) header = header[3..];
        while (!header.IsEmpty && header[0] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') header = header[1..];
        if (header.IsEmpty || header[0] != (byte)'{') return false;
        try
        {
            var reader = new Utf8JsonReader(header, isFinalBlock: false, state: default);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return false;
            while (reader.Read())
                if (reader.CurrentDepth == 1 && reader.TokenType == JsonTokenType.PropertyName && reader.ValueTextEquals("schema"))
                    return reader.Read() && reader.TokenType == JsonTokenType.String && reader.ValueTextEquals(CtxDrop.Domain.ContextBundles.Schema);
        }
        catch (JsonException) { }
        return false;
    }

    static MenuEvidence ZipEvidence(InputItem item, FileStream input, ReadOnlySpan<byte> header, InspectionBudget budget)
    {
        var names = ZipNames(input, budget);
        if (names is null) return No("The ZIP directory exceeds the bounded menu inspection limits or cannot be read.");
        bool contentTypes = names.Contains("[Content_Types].xml"), manifest = names.Contains("META-INF/manifest.xml");
        string? family = contentTypes && names.Contains("word/document.xml") ? "word"
            : contentTypes && names.Contains("xl/workbook.xml") ? "sheet"
            : contentTypes && names.Contains("ppt/presentation.xml") ? "slides" : null;
        string? mime = StoredMime(header);
        if (family is null && manifest && names.Contains("content.xml"))
            family = mime switch
            {
                "application/vnd.oasis.opendocument.text" or "application/vnd.oasis.opendocument.text-template" => "word",
                "application/vnd.oasis.opendocument.spreadsheet" or "application/vnd.oasis.opendocument.spreadsheet-template" => "sheet",
                "application/vnd.oasis.opendocument.presentation" or "application/vnd.oasis.opendocument.presentation-template" => "slides",
                _ => null,
            };
        bool epub = mime == "application/epub+zip" && names.Contains("META-INF/container.xml");
        bool comic = names.Any(name => ImageExtensions.Contains(Path.GetExtension(name).ToLowerInvariant()));
        bool matches = item.Kind != FileKind.Document || family == item.Format;
        // A claimed Office family must be established; a ZIP renamed to DOCX does not suffice.
        if (!matches || item.Kind == FileKind.Document && family is null)
            return No("The ZIP structure does not establish the claimed Office document family.");
        if (item.Ext == ".epub" && !epub) return No("This ZIP does not establish an EPUB container.");
        return Yes() with { Epub = epub, Ebook = epub, Comic = comic };
    }

    static string? StoredMime(ReadOnlySpan<byte> header)
    {
        if (header.Length < 30 || !header.StartsWith("PK\u0003\u0004"u8) || BinaryPrimitives.ReadUInt16LittleEndian(header[8..10]) != 0) return null;
        int size = BinaryPrimitives.ReadInt32LittleEndian(header[22..26]), nameLength = BinaryPrimitives.ReadUInt16LittleEndian(header[26..28]);
        int extra = BinaryPrimitives.ReadUInt16LittleEndian(header[28..30]), start = 30 + nameLength + extra;
        if (size is < 1 or > 128 || nameLength != 8 || start + size > header.Length || !header.Slice(30, 8).SequenceEqual("mimetype"u8)) return null;
        return Encoding.ASCII.GetString(header.Slice(start, size));
    }

    // Parse only bounded central-directory names. No archive library parses or inflates unbounded metadata first.
    static HashSet<string>? ZipNames(FileStream input, InspectionBudget budget)
    {
        int length = (int)Math.Min(65557, input.Length);
        if (length < 22) return null;
        var tail = new byte[length]; long tailStart = input.Length - length; input.Position = tailStart; budget.Read(input, tail);
        int end = -1;
        for (int i = tail.Length - 22; i >= 0; i--)
            if (tail.AsSpan(i, 4).SequenceEqual("PK\u0005\u0006"u8) && i + 22 + BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(i + 20, 2)) == tail.Length) { end = i; break; }
        if (end < 0) return null;
        var e = tail.AsSpan(end);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(e[10..12]);
        uint size = BinaryPrimitives.ReadUInt32LittleEndian(e[12..16]), offset = BinaryPrimitives.ReadUInt32LittleEndian(e[16..20]);
        if (count > MaxZipEntries || BinaryPrimitives.ReadUInt16LittleEndian(e[4..6]) != 0 || BinaryPrimitives.ReadUInt16LittleEndian(e[6..8]) != 0
            || BinaryPrimitives.ReadUInt16LittleEndian(e[8..10]) != count || size > MaxZipDirectoryBytes || (long)offset + size > tailStart + end) return null;
        var names = new HashSet<string>(StringComparer.Ordinal); input.Position = offset;
        long directoryEnd = (long)offset + size; int totalNames = 0;
        var entry = new byte[46];
        for (int i = 0; i < count; i++)
        {
            if (input.Position + entry.Length > directoryEnd) return null;
            budget.Read(input, entry);
            if (!entry.AsSpan(0, 4).SequenceEqual("PK\u0001\u0002"u8)) return null;
            int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(entry.AsSpan(28, 2));
            int extra = BinaryPrimitives.ReadUInt16LittleEndian(entry.AsSpan(30, 2)), comment = BinaryPrimitives.ReadUInt16LittleEndian(entry.AsSpan(32, 2));
            if (nameLength > 4096 || (totalNames += nameLength) > 512 * 1024 || input.Position + nameLength + extra + comment > directoryEnd) return null;
            var name = new byte[nameLength]; budget.Read(input, name);
            names.Add(Encoding.UTF8.GetString(name).Replace('\\', '/'));
            input.Position += extra + comment;
        }
        return input.Position == directoryEnd ? names : null;
    }

    static string? CompoundFamily(FileStream input, ReadOnlySpan<byte> header, InspectionBudget budget)
    {
        if (header.Length < 512 || BinaryPrimitives.ReadUInt16LittleEndian(header[28..30]) != 0xFFFE) return null;
        int shift = BinaryPrimitives.ReadUInt16LittleEndian(header[30..32]);
        if (shift is not (9 or 12)) return null;
        int sectorSize = 1 << shift, sector = BinaryPrimitives.ReadInt32LittleEndian(header[48..52]);
        var directory = new byte[sectorSize]; var fat = new byte[sectorSize]; var visited = new HashSet<int>();
        for (int depth = 0; depth < 8 && sector >= 0 && visited.Add(sector); depth++)
        {
            long offset = ((long)sector + 1) * sectorSize;
            if (offset + sectorSize > input.Length) return null;
            input.Position = offset; budget.Read(input, directory);
            for (int index = 0; index < sectorSize; index += 128)
            {
                int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(directory.AsSpan(index + 64, 2));
                if (directory[index + 66] != 2 || nameLength is < 2 or > 64 || (nameLength & 1) != 0) continue;
                string name = Encoding.Unicode.GetString(directory, index, nameLength - 2);
                if (name == "WordDocument") return "word";
                if (name is "Workbook" or "Book") return "sheet";
                if (name == "PowerPoint Document") return "slides";
            }
            int fatIndex = sector / (sectorSize / 4);
            if (fatIndex >= 109) return null;
            int fatSector = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(76 + fatIndex * 4, 4));
            long fatOffset = ((long)fatSector + 1) * sectorSize;
            if (fatSector < 0 || fatOffset + sectorSize > input.Length) return null;
            input.Position = fatOffset; budget.Read(input, fat);
            sector = BinaryPrimitives.ReadInt32LittleEndian(fat.AsSpan(sector % (sectorSize / 4) * 4, 4));
        }
        return null;
    }
    sealed class InspectionLimitException : IOException { }
    sealed class InspectionBudget(CancellationToken ct)
    {
        long bytes;
        public bool Exhausted { get; private set; }
        public void Read(FileStream input, Span<byte> target)
        {
            ct.ThrowIfCancellationRequested();
            if (target.Length > 32L * 1024 * 1024 - bytes) { Exhausted = true; throw new InspectionLimitException(); }
            bytes += target.Length;
            input.ReadExactly(target);
        }
    }
}
