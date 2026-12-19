using System.Buffers.Binary;
using System.Text;

namespace CtxDrop.Core;

/// <summary>Reads local SFNT names only. Never loads a font into a renderer or changes Windows font settings.</summary>
internal static class FontMetadata
{
    internal const string ActionId = "file.font.metadata";
    const int MaxFontBytes = 64 * 1024 * 1024, MaxTables = 128, MaxNameBytes = 64 * 1024;
    const int MaxRecords = 512, MaxLanguageTags = 64, MaxStringBytes = 512;
    static readonly Encoding Utf16Be = new UnicodeEncoding(true, false, true);

    internal sealed record Report(string schema, string format, string? family, string? style);

    internal static bool Supports(string ext) => ext is ".ttf" or ".otf";

    internal static Report? Read(string path, string ext, CancellationToken ct, out bool ordinary)
    {
        ordinary = false;
        ct.ThrowIfCancellationRequested();
        try
        {
            if (!Supports(ext) || !ShortcutMetadata.IsLocalOrdinarySource(path)) return null;
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.RandomAccess);
            ordinary = true;
            long length = input.Length;
            if (length < 12 || length > MaxFontBytes) return null;
            Span<byte> header = stackalloc byte[12];
            input.ReadExactly(header);
            uint flavor = U32(header);
            if (ext == ".ttf" ? flavor != 0x00010000 : flavor != 0x4F54544F) return null;
            int tables = U16(header[4..]), end = 12 + 16 * tables;
            if (tables is < 1 or > MaxTables || end > length) return null;
            Span<byte> directory = stackalloc byte[16 * tables];
            input.ReadExactly(directory);
            uint nameOffset = 0, nameSize = 0;
            for (int i = 0; i < tables; i++)
            {
                var entry = directory.Slice(i * 16, 16);
                uint offset = U32(entry[8..]), size = U32(entry[12..]);
                if (size != 0 && (offset < end || (ulong)offset + size > (ulong)length)) return null;
                if (!entry[..4].SequenceEqual("name"u8)) continue;
                if (nameOffset != 0 || size is < 6 or > MaxNameBytes) return null;
                nameOffset = offset;
                nameSize = size;
            }
            if (nameOffset == 0) return null;
            ct.ThrowIfCancellationRequested();
            var names = new byte[(int)nameSize];
            input.Position = nameOffset;
            input.ReadExactly(names);
            return ParseNames(names, ext[1..], ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return null; }
    }

    static Report? ParseNames(ReadOnlySpan<byte> table, string format, CancellationToken ct)
    {
        int version = U16(table), count = U16(table[2..]), storage = U16(table[4..]);
        int recordsEnd = 6 + 12 * count;
        if (version is not (0 or 1) || count is < 1 or > MaxRecords || recordsEnd > storage || storage > table.Length)
            return null;
        int languages = 0;
        if (version == 1)
        {
            if (storage - recordsEnd < 2) return null;
            languages = U16(table[recordsEnd..]);
            if (languages > MaxLanguageTags || recordsEnd + 2 + 4 * languages > storage) return null;
            for (int i = 0; i < languages; i++)
            {
                var language = table.Slice(recordsEnd + 2 + 4 * i, 4);
                if (!InBounds(table, storage, U16(language[2..]), U16(language))) return null;
            }
        }

        string? family = null, style = null;
        int familyRank = -1, styleRank = -1;
        for (int i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var r = table.Slice(6 + 12 * i, 12);
            int platform = U16(r), encoding = U16(r[2..]), language = U16(r[4..]), name = U16(r[6..]);
            int size = U16(r[8..]), offset = U16(r[10..]);
            if (!InBounds(table, storage, offset, size) || (language >= 0x8000 && language - 0x8000 >= languages)) return null;
            if (name is not (1 or 2 or 16 or 17) || size < 2 || size > MaxStringBytes || size % 2 != 0) continue;
            if (platform != 0 && !(platform == 3 && encoding is 1 or 10)) continue;
            int rank = (name is 16 or 17 ? 4 : 0)
                + (platform == 3 && (language & 0x03FF) == 9 ? 2 : platform == 0 ? 1 : 0);
            bool isFamily = name is 1 or 16;
            if (rank <= (isFamily ? familyRank : styleRank)) continue;
            string value;
            try { value = Utf16Be.GetString(table.Slice(storage + offset, size)).Trim(); }
            catch (DecoderFallbackException) { continue; }
            if (value.Length == 0 || value.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format)) continue;
            if (isFamily) { family = value; familyRank = rank; }
            else { style = value; styleRank = rank; }
        }
        return family is null && style is null ? null : new("ctxdrop.font-metadata/1", format, family, style);
    }

    static bool InBounds(ReadOnlySpan<byte> table, int storage, int offset, int length) =>
        storage + offset + length <= table.Length;

    static ushort U16(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16BigEndian(bytes);
    static uint U32(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt32BigEndian(bytes);
}
