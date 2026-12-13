using System.Buffers.Binary;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace CtxDrop.Core;

/// <summary>
/// The photo details image actions carry from the source to a result: when it was taken, the camera and
/// lens, exposure, author, copyright and caption. Left out on purpose: GPS location, maker notes and serial numbers
/// (they can identify a person or a device), the embedded thumbnail (it would show the old picture), sizes (they
/// change), and orientation (it's already applied to the pixels, so writing it again would turn the photo twice).
///
/// Containers: JPEG and TIFF hold the details natively through GDI+. PNG holds them in an <c>eXIf</c> chunk and
/// WebP in an <c>EXIF</c> chunk; both chunks carry a TIFF block, which <see cref="BuildTiff"/> writes and
/// <see cref="ParseTiff"/> reads. HEIC/AVIF photos are decoded by FFmpeg, which drops their details, so theirs
/// are read straight out of the file's Exif item (an ISO-BMFF <c>meta</c> box) by <see cref="ReadIsobmffExif"/>.
/// The per-format split follows the rule editors like PhotoDemon use: a format only ever gets the metadata
/// form it can actually hold, and a detail that doesn't fit the target is left out rather than mangled.
/// </summary>
public static partial class PhotoInfo
{
    public static readonly IReadOnlySet<int> Kept = new HashSet<int>
    {
        0x010E, // ImageDescription
        0x010F, // Make
        0x0110, // Model
        0x0132, // DateTime (modified)
        0x013B, // Artist
        0x8298, // Copyright
        0x829A, // ExposureTime
        0x829D, // FNumber
        0x8822, // ExposureProgram
        0x8827, // ISO
        0x9003, // DateTimeOriginal (taken)
        0x9004, // DateTimeDigitized
        0x9010, 0x9011, 0x9012, // OffsetTime, OffsetTimeOriginal, OffsetTimeDigitized (time zone)
        0x9204, // ExposureBias
        0x9207, // MeteringMode
        0x9209, // Flash
        0x920A, // FocalLength
        0x9290, 0x9291, 0x9292, // SubSecTime*
        0xA402, // ExposureMode
        0xA403, // WhiteBalance
        0xA405, // FocalLengthIn35mmFilm
        0xA406, // SceneCaptureType
        0xA433, // LensMake
        0xA434, // LensModel
    };

    /// <summary>The kept tags that live in the EXIF sub-IFD rather than IFD0 when a TIFF block is written.</summary>
    static readonly IReadOnlySet<int> ExifIfdTags = new HashSet<int>
    {
        0x829A, 0x829D, 0x8822, 0x8827, 0x9003, 0x9004, 0x9010, 0x9011, 0x9012,
        0x9204, 0x9207, 0x9209, 0x920A, 0x9290, 0x9291, 0x9292,
        0xA402, 0xA403, 0xA405, 0xA406, 0xA433, 0xA434,
    };

    const int ExifIfdPointer = 0x8769;

    /// <summary>
    /// The kept details of an image file. GDI+ reads JPEG/TIFF (and whatever else it can open) itself; the
    /// details of PNG, WebP, HEIC and AVIF files are read from their containers, since GDI+ either can't open
    /// those or doesn't surface their EXIF. Empty when there are none or the file can't be read.
    /// </summary>
    public static IReadOnlyList<PropertyItem> Read(string path)
    {
        var items = ReadGdi(path);
        byte[]? tiff = null;
        try
        {
            tiff = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".jpg" or ".jpeg" => JpegExif(File.ReadAllBytes(path)), // GDI+ doesn't surface the lens tags
                ".png" => PngExif(File.ReadAllBytes(path)),
                ".webp" => WebpExif(File.ReadAllBytes(path)),
                ".heic" or ".heif" or ".avif" => ReadIsobmffExif(path),
                _ => null,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        if (tiff is null) return items;
        var have = items.Select(p => p.Id).ToHashSet();
        return [.. items, .. ParseTiff(tiff).Where(p => have.Add(p.Id))];
    }

    /// <summary>
    /// The same read, with an ffprobe fallback for HEIC/HEIF/AVIF: tags the container
    /// read didn't surface (some writers keep them only as format tags) are filled in
    /// from ffprobe, which ships beside FFmpeg. The container read wins on duplicates.
    /// </summary>
    public static IReadOnlyList<PropertyItem> Read(string path, string? ffmpegPath)
    {
        var items = Read(path);
        if (ffmpegPath is null || Path.GetExtension(path).ToLowerInvariant() is not (".heic" or ".heif" or ".avif"))
            return items;
        var have = items.Select(p => p.Id).ToHashSet();
        return [.. items, .. ReadWithFfprobe(path, ffmpegPath).Where(p => have.Add(p.Id))];
    }

    static IReadOnlyList<PropertyItem> ReadGdi(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var img = Image.FromStream(fs, useEmbeddedColorManagement: false, validateImageData: false);
            return [.. img.PropertyItems.Where(p => Kept.Contains(p.Id))];
        }
        catch (Exception ex) when (ex is ArgumentException or OutOfMemoryException or ExternalException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    static IReadOnlyList<PropertyItem> ReadWithFfprobe(string path, string ffmpegPath)
    {
        try
        {
            var probe = FfmpegLocator.FindProbe(new Settings(), ffmpegPath);
            if (probe is null) return [];
            var psi = new ProcessStartInfo(probe)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(probe)!,
            };
            psi.ArgumentList.Add("-v"); psi.ArgumentList.Add("error");
            psi.ArgumentList.Add("-show_entries");
            const string keys = "make,model,camera_make,camera_model,com.apple.quicktime.make,com.apple.quicktime.model,creation_time,date_time_original,date_time,com.apple.quicktime.creationdate,date,artist,comment,description,copyright,lens_model";
            psi.ArgumentList.Add($"format_tags={keys}:stream_tags={keys}");
            psi.ArgumentList.Add("-of"); psi.ArgumentList.Add("json");
            psi.ArgumentList.Add(path);
            using var process = Process.Start(psi);
            if (process is null) return [];
            var stdout = ReadLimitedAsync(process.StandardOutput, 64 * 1024);
            var stderr = DrainAsync(process.StandardError);
            if (!process.WaitForExit(5000))
            {
                try { process.Kill(true); } catch (InvalidOperationException) { }
                process.WaitForExit();
                Task.WhenAll(stdout, stderr).GetAwaiter().GetResult();
                return [];
            }
            Task.WhenAll(stdout, stderr).GetAwaiter().GetResult();
            var json = stdout.GetAwaiter().GetResult();
            return process.ExitCode == 0 && json is not null ? ParseProbeJson(json) : [];
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    static async Task<string?> ReadLimitedAsync(StreamReader reader, int maxChars)
    {
        var output = new System.Text.StringBuilder(Math.Min(maxChars, 4096));
        var buffer = new char[4096];
        bool tooLarge = false;
        int n;
        while ((n = await reader.ReadAsync(buffer).ConfigureAwait(false)) > 0)
        {
            int keep = Math.Min(n, maxChars - output.Length);
            if (keep > 0) output.Append(buffer, 0, keep);
            if (keep < n) tooLarge = true;
        }
        return tooLarge ? null : output.ToString();
    }

    static async Task DrainAsync(StreamReader reader)
    {
        var buffer = new char[2048];
        while (await reader.ReadAsync(buffer).ConfigureAwait(false) > 0) { }
    }

    internal static IReadOnlyList<PropertyItem> ParseProbeJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void ReadTags(JsonElement node)
        {
            if (node.ValueKind != JsonValueKind.Object) return;
            if (node.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Object)
                foreach (var tag in tags.EnumerateObject())
                    if (tag.Value.ValueKind == JsonValueKind.String) values[tag.Name] = tag.Value.GetString() ?? "";
        }
        ReadTags(doc.RootElement);
        if (doc.RootElement.TryGetProperty("format", out var format)) ReadTags(format);
        if (doc.RootElement.TryGetProperty("streams", out var streams) && streams.ValueKind == JsonValueKind.Array)
            foreach (var stream in streams.EnumerateArray()) ReadTags(stream);

        var result = new List<PropertyItem>();
        foreach (var (name, id) in new[]
        {
            ("make", 0x010F), ("camera_make", 0x010F), ("com.apple.quicktime.make", 0x010F),
            ("model", 0x0110), ("camera_model", 0x0110), ("com.apple.quicktime.model", 0x0110),
            ("description", 0x010E), ("comment", 0x010E), ("artist", 0x013B),
            ("copyright", 0x8298), ("lens_model", 0xA434),
        })
            if (values.TryGetValue(name, out var text) && !result.Any(p => p.Id == id)) AddAscii(result, id, text);

        foreach (var key in new[] { "date_time_original", "creation_time", "com.apple.quicktime.creationdate", "date_time", "date" })
            if (values.TryGetValue(key, out var date) && ToExifDate(date) is { } exif)
            {
                bool modified = key == "date_time";
                AddAscii(result, modified ? 0x0132 : 0x9003, exif.Date);
                if (exif.Offset is { } offset) AddAscii(result, modified ? 0x9010 : 0x9011, offset);
                break;
            }
        return result;
    }

    static void AddAscii(List<PropertyItem> items, int id, string text)
    {
        text = new string(text.Where(c => !char.IsControl(c)).Take(512).ToArray()).Trim();
        if (text.Length == 0) return;
        var value = (PropertyItem)RuntimeHelpers.GetUninitializedObject(typeof(PropertyItem));
        value.Id = id;
        value.Type = 2;
        value.Value = System.Text.Encoding.ASCII.GetBytes(text + "\0");
        value.Len = value.Value.Length;
        items.Add(value);
    }

    /// <summary>
    /// An EXIF date ("2025:03:04 12:13:14") and, when the value names its time zone, the EXIF offset ("+00:00").
    /// The clock time is kept exactly as written, never converted to this computer's time zone: EXIF dates are
    /// the time where the photo was taken, and the offset tag says which zone that was.
    /// </summary>
    internal static (string Date, string? Offset)? ToExifDate(string value)
    {
        value = value.Trim();
        if (value.Length >= 19 && value[4] == ':' && value[7] == ':') return (value[..19], null); // already EXIF
        if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
            return null;
        var text = date.ToString("yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture); // the clock time as written
        bool zoned = ZoneSuffix().IsMatch(value);
        var offset = date.Offset;
        return (text, zoned ? $"{(offset < TimeSpan.Zero ? '-' : '+')}{offset:hh\\:mm}" : null);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"(?:Z|[+-]\d{2}:?\d{2})$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex ZoneSuffix();

    /// <summary>Puts the details on an image about to be saved; the JPEG and TIFF encoders write them out.</summary>
    public static void Apply(Image img, IReadOnlyList<PropertyItem>? items)
    {
        if (items is null) return;
        foreach (var p in items)
        {
            try { img.SetPropertyItem(p); }
            catch (Exception ex) when (ex is ArgumentException or ExternalException) { } // one odd tag mustn't fail the save
        }
    }

    static PropertyItem MakeItem(int id, short type, byte[] value)
    {
        // PropertyItem has no public constructor; GDI+ hands them out. This is how one is made without it.
        var p = (PropertyItem)RuntimeHelpers.GetUninitializedObject(typeof(PropertyItem));
        p.Id = id;
        p.Type = type;
        p.Len = value.Length;
        p.Value = value;
        return p;
    }

    // ── TIFF blocks (what JPEG APP1, PNG eXIf, WebP EXIF and the HEIC Exif item all carry) ───────────

    static int TypeSize(int type) => type switch
    {
        1 or 2 or 6 or 7 => 1,   // BYTE, ASCII, SBYTE, UNDEFINED
        3 or 8 => 2,             // SHORT, SSHORT
        4 or 9 or 11 => 4,       // LONG, SLONG, FLOAT
        5 or 10 or 12 => 8,      // RATIONAL, SRATIONAL, DOUBLE
        _ => 0,
    };

    /// <summary>
    /// The kept details as a standalone little-endian TIFF block: IFD0 tags in IFD0, the rest behind the
    /// EXIF-IFD pointer, values longer than 4 bytes in an overflow area after their IFD. Tags whose value
    /// length doesn't match their type are left out rather than written corrupt.
    /// </summary>
    public static byte[] BuildTiff(IReadOnlyList<PropertyItem> items)
    {
        var usable = items.Where(p => Kept.Contains(p.Id) && p.Value is { Length: > 0 } v
                                      && TypeSize(p.Type) > 0 && v.Length % TypeSize(p.Type) == 0)
                          .GroupBy(p => p.Id).Select(g => g.First()).ToList();
        var ifd0 = usable.Where(p => !ExifIfdTags.Contains(p.Id)).OrderBy(p => p.Id).ToList();
        var exif = usable.Where(p => ExifIfdTags.Contains(p.Id)).OrderBy(p => p.Id).ToList();

        static int IfdSize(int entries) => 2 + entries * 12 + 4;
        static int Overflow(IEnumerable<PropertyItem> tags) => tags.Sum(p => p.Value!.Length > 4 ? p.Value.Length + (p.Value.Length & 1) : 0);

        int ifd0Offset = 8;
        int ifd0Entries = ifd0.Count + (exif.Count > 0 ? 1 : 0);
        int exifOffset = ifd0Offset + IfdSize(ifd0Entries) + Overflow(ifd0);
        int total = (exif.Count > 0 ? exifOffset + IfdSize(exif.Count) + Overflow(exif) : exifOffset);

        var block = new byte[total];
        var w = block.AsSpan();
        w[0] = (byte)'I'; w[1] = (byte)'I';
        BinaryPrimitives.WriteUInt16LittleEndian(w[2..], 42);
        BinaryPrimitives.WriteUInt32LittleEndian(w[4..], (uint)ifd0Offset);
        WriteIfd(w, ifd0, ifd0Offset, exif.Count > 0 ? (uint)exifOffset : null);
        if (exif.Count > 0) WriteIfd(w, exif, exifOffset, null);
        return block;

        // Writes one IFD at `offset`.
        static void WriteIfd(Span<byte> w, List<PropertyItem> tags, int offset, uint? exifPointer)
        {
            var all = tags.Select(p => (Tag: p.Id, p.Type, p.Value)).ToList();
            if (exifPointer is uint ptr)
            {
                all.Add((ExifIfdPointer, (short)4, BitConverter.GetBytes(ptr)));
                all = [.. all.OrderBy(e => e.Tag)];
            }
            BinaryPrimitives.WriteUInt16LittleEndian(w[offset..], (ushort)all.Count);
            int data = offset + 2 + all.Count * 12 + 4;
            for (int i = 0; i < all.Count; i++)
            {
                var (tag, type, value) = all[i];
                var e = w[(offset + 2 + i * 12)..];
                BinaryPrimitives.WriteUInt16LittleEndian(e, (ushort)tag);
                BinaryPrimitives.WriteUInt16LittleEndian(e[2..], (ushort)type);
                BinaryPrimitives.WriteUInt32LittleEndian(e[4..], (uint)(value!.Length / TypeSize(type)));
                if (value.Length <= 4) value.CopyTo(e[8..]);
                else
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(e[8..], (uint)data);
                    value.CopyTo(w[data..]);
                    data += value.Length + (value.Length & 1); // offsets stay even
                }
            }
            BinaryPrimitives.WriteUInt32LittleEndian(w[(offset + 2 + all.Count * 12)..], 0); // no next IFD
        }
    }

    /// <summary>
    /// The kept details out of a TIFF block (either byte order). The GPS and interoperability sub-IFDs are
    /// never followed, so location tags can't come back even when the block carries them.
    /// </summary>
    public static List<PropertyItem> ParseTiff(ReadOnlySpan<byte> tiff)
    {
        var found = new List<PropertyItem>();
        try
        {
            if (tiff.Length < 8) return found;
            bool le = tiff[0] == 'I' && tiff[1] == 'I';
            if (!le && !(tiff[0] == 'M' && tiff[1] == 'M')) return found;
            if (U16(tiff[2..], le) != 42) return found;
            ReadIfd(tiff, le, U32(tiff[4..], le), topLevel: true, found);
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException) { }
        return found;
    }

    static ushort U16(ReadOnlySpan<byte> s, bool le) =>
        le ? BinaryPrimitives.ReadUInt16LittleEndian(s) : BinaryPrimitives.ReadUInt16BigEndian(s);

    static uint U32(ReadOnlySpan<byte> s, bool le) =>
        le ? BinaryPrimitives.ReadUInt32LittleEndian(s) : BinaryPrimitives.ReadUInt32BigEndian(s);

    static void ReadIfd(ReadOnlySpan<byte> tiff, bool le, uint offset, bool topLevel, List<PropertyItem> found)
    {
        if (offset + 2 > (uint)tiff.Length) return;
        int count = U16(tiff[(int)offset..], le);
        for (int i = 0; i < count; i++)
        {
            int at = (int)offset + 2 + i * 12;
            if (at + 12 > tiff.Length) return;
            var e = tiff[at..];
            int tag = U16(e, le), type = U16(e[2..], le);
            int size = TypeSize(type);
            if (size == 0) continue;
            long bytes = (long)U32(e[4..], le) * size;
            if (bytes > tiff.Length) continue;
            byte[] value;
            if (bytes <= 4) value = e.Slice(8, (int)bytes).ToArray();
            else
            {
                uint vo = U32(e[8..], le);
                if (vo + bytes > tiff.Length) continue;
                value = tiff.Slice((int)vo, (int)bytes).ToArray();
            }
            if (!le) ToLittleEndian(value, type); // PropertyItem values and BuildTiff are little-endian
            if (topLevel && tag == ExifIfdPointer && bytes >= 4)
                ReadIfd(tiff, le, U32(value, true), topLevel: false, found);
            else if (Kept.Contains(tag))
                found.Add(MakeItem(tag, (short)type, value));
        }
    }

    static void ToLittleEndian(Span<byte> value, int type)
    {
        int unit = type switch { 3 or 8 => 2, 4 or 5 or 9 or 10 or 11 => 4, 12 => 8, _ => 1 };
        if (unit > 1) for (int i = 0; i + unit <= value.Length; i += unit) value.Slice(i, unit).Reverse();
    }

    // ── JPEG APP1 ────────────────────────────────────────────────────────────────────────────────────

    static ReadOnlySpan<byte> ExifHeader => "Exif\0\0"u8;

    /// <summary>The TIFF block of a JPEG's Exif segment, or null when it has none.</summary>
    public static byte[]? JpegExif(ReadOnlySpan<byte> jpeg)
    {
        if (jpeg.Length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8) return null;
        for (int i = 2; i + 4 <= jpeg.Length && jpeg[i] == 0xFF && jpeg[i + 1] != 0xDA;)
        {
            int length = BinaryPrimitives.ReadUInt16BigEndian(jpeg[(i + 2)..]);
            if (length < 2 || i + 2 + length > jpeg.Length) return null;
            var data = jpeg.Slice(i + 4, length - 2);
            if (jpeg[i + 1] == 0xE1 && data.StartsWith(ExifHeader)) return data[ExifHeader.Length..].ToArray();
            i += 2 + length;
        }
        return null;
    }

    /// <summary>A JPEG with its Exif segment replaced by <paramref name="tiff"/> (GDI+ drops some tags when it saves).
    /// Returns the JPEG unchanged when the block can't be placed.</summary>
    public static byte[] JpegWithExif(byte[] jpeg, byte[] tiff)
    {
        int length = 2 + ExifHeader.Length + tiff.Length;
        if (length > 0xFFFF || jpeg.Length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8) return jpeg;
        using var result = new MemoryStream();
        result.Write(jpeg, 0, 2);
        bool placed = false;
        int i = 2;
        while (i + 4 <= jpeg.Length && jpeg[i] == 0xFF && jpeg[i + 1] != 0xDA)
        {
            int size = BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(i + 2));
            if (size < 2 || i + 2 + size > jpeg.Length) return jpeg;
            if (jpeg[i + 1] != 0xE0) Place();
            if (!(jpeg[i + 1] == 0xE1 && jpeg.AsSpan(i + 4, size - 2).StartsWith(ExifHeader))) result.Write(jpeg, i, 2 + size);
            i += 2 + size;
        }
        Place();
        result.Write(jpeg, i, jpeg.Length - i);
        return result.ToArray();

        void Place()
        {
            if (placed) return;
            placed = true;
            result.Write([0xFF, 0xE1, (byte)(length >> 8), (byte)length]);
            result.Write(ExifHeader);
            result.Write(tiff);
        }
    }

    // ── PNG eXIf ─────────────────────────────────────────────────────────────────────────────────────

    static readonly byte[] PngSig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Every chunk of a PNG as (type, data offset, total length), or null when it isn't one.</summary>
    static List<(string Type, int At, int Total)>? PngChunks(ReadOnlySpan<byte> png)
    {
        if (png.Length < 8 || !png[..8].SequenceEqual(PngSig)) return null;
        var chunks = new List<(string, int, int)>();
        int i = 8;
        while (i + 12 <= png.Length)
        {
            uint len = BinaryPrimitives.ReadUInt32BigEndian(png[i..]);
            long total = 12L + len;
            if (len > png.Length || i + total > png.Length) return null;
            var type = System.Text.Encoding.ASCII.GetString(png.Slice(i + 4, 4));
            chunks.Add((type, i, (int)total));
            i += (int)total;
            if (type == "IEND") break;
        }
        return chunks;
    }

    static byte[] PngChunk(string type, ReadOnlySpan<byte> data)
    {
        var chunk = new byte[12 + data.Length];
        BinaryPrimitives.WriteUInt32BigEndian(chunk, (uint)data.Length);
        System.Text.Encoding.ASCII.GetBytes(type, chunk.AsSpan(4));
        data.CopyTo(chunk.AsSpan(8));
        var crc = new Crc32();
        crc.Append(chunk.AsSpan(4, 4 + data.Length));
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8 + data.Length), crc.Value);
        return chunk;
    }

    /// <summary>The TIFF block in a PNG's eXIf chunk, or null when the PNG carries none.</summary>
    public static byte[]? PngExif(ReadOnlySpan<byte> png)
    {
        if (PngChunks(png) is not { } chunks) return null;
        foreach (var (type, at, total) in chunks)
            if (type == "eXIf") return png.Slice(at + 8, total - 12).ToArray();
        return null;
    }

    /// <summary>The PNG with its photo details replaced by <paramref name="tiff"/> (an eXIf chunk before the first IDAT).</summary>
    public static byte[] PngWithExif(ReadOnlySpan<byte> png, byte[] tiff)
    {
        if (PngChunks(png) is not { } chunks) throw new ToolException("Not a valid PNG file.");
        var insert = PngChunk("eXIf", tiff);
        var o = new MemoryStream(png.Length + insert.Length);
        o.Write(png[..8]);
        bool placed = false;
        foreach (var (type, at, total) in chunks)
        {
            if (type == "eXIf") continue; // replaced below
            if (!placed && type == "IDAT") { o.Write(insert); placed = true; }
            o.Write(png.Slice(at, total));
        }
        if (!placed) throw new ToolException("Not a valid PNG file."); // no image data at all
        return o.ToArray();
    }

    // ── WebP EXIF ────────────────────────────────────────────────────────────────────────────────

    /// <summary>Every chunk of a WebP as (type, data offset, data length), or null when it isn't one.</summary>
    static List<(string Type, int At, int Len)>? WebpChunks(ReadOnlySpan<byte> webp)
    {
        if (webp.Length < 12 || !webp[..4].SequenceEqual("RIFF"u8) || !webp.Slice(8, 4).SequenceEqual("WEBP"u8)) return null;
        var chunks = new List<(string, int, int)>();
        int i = 12;
        while (i + 8 <= webp.Length)
        {
            var type = System.Text.Encoding.ASCII.GetString(webp.Slice(i, 4));
            int len = (int)BinaryPrimitives.ReadUInt32LittleEndian(webp[(i + 4)..]);
            if (len < 0 || i + 8 + len > webp.Length) return null;
            chunks.Add((type, i + 8, len));
            i += 8 + len + (len & 1);
        }
        return chunks;
    }

    /// <summary>The TIFF block in a WebP's EXIF chunk, or null when the WebP carries none.</summary>
    public static byte[]? WebpExif(ReadOnlySpan<byte> webp)
    {
        if (WebpChunks(webp) is not { } chunks) return null;
        foreach (var (type, at, len) in chunks)
            if (type == "EXIF") return webp.Slice(at, len).ToArray();
        return null;
    }

    /// <summary>
    /// The WebP with its photo details replaced by <paramref name="tiff"/>: an EXIF chunk at the end and the
    /// EXIF flag set in VP8X, which is created (from the VP8/VP8L header's canvas size) when the file has none.
    /// </summary>
    public static byte[] WebpWithExif(ReadOnlySpan<byte> webp, byte[] tiff)
    {
        if (WebpChunks(webp) is not { } chunks) throw new ToolException("Not a valid WebP file.");
        var o = new MemoryStream(webp.Length + tiff.Length + 30);
        o.Write(webp[..12]); // RIFF size is patched at the end

        var vp8x = chunks.FirstOrDefault(c => c.Type == "VP8X");
        if (vp8x.Type is null)
        {
            var (w, h) = WebpCanvasSize(webp, chunks);
            var data = new byte[10];
            data[0] = 0x08; // EXIF present
            WriteU24(data.AsSpan(4), w - 1);
            WriteU24(data.AsSpan(7), h - 1);
            WriteWebpChunk(o, "VP8X", data);
        }
        foreach (var (type, at, len) in chunks)
        {
            if (type == "EXIF") continue; // replaced below
            if (type == "VP8X")
            {
                var data = webp.Slice(at, len).ToArray();
                if (data.Length > 0) data[0] |= 0x08;
                WriteWebpChunk(o, type, data);
            }
            else WriteWebpChunk(o, type, webp.Slice(at, len));
        }
        WriteWebpChunk(o, "EXIF", tiff);

        var result = o.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4), (uint)(result.Length - 8));
        return result;

        static void WriteU24(Span<byte> s, int v)
        {
            s[0] = (byte)v; s[1] = (byte)(v >> 8); s[2] = (byte)(v >> 16);
        }

        static void WriteWebpChunk(Stream o, string type, ReadOnlySpan<byte> data)
        {
            Span<byte> head = stackalloc byte[8];
            System.Text.Encoding.ASCII.GetBytes(type, head);
            BinaryPrimitives.WriteUInt32LittleEndian(head[4..], (uint)data.Length);
            o.Write(head);
            o.Write(data);
            if ((data.Length & 1) == 1) o.WriteByte(0);
        }
    }

    static (int W, int H) WebpCanvasSize(ReadOnlySpan<byte> webp, List<(string Type, int At, int Len)> chunks)
    {
        foreach (var (type, at, len) in chunks)
        {
            var d = webp.Slice(at, len);
            if (type == "VP8 " && len >= 10 && d[3] == 0x9D && d[4] == 0x01 && d[5] == 0x2A)
                return (BinaryPrimitives.ReadUInt16LittleEndian(d[6..]) & 0x3FFF,
                        BinaryPrimitives.ReadUInt16LittleEndian(d[8..]) & 0x3FFF);
            if (type == "VP8L" && len >= 5 && d[0] == 0x2F)
            {
                uint bits = BinaryPrimitives.ReadUInt32LittleEndian(d[1..]);
                return ((int)(bits & 0x3FFF) + 1, (int)((bits >> 14) & 0x3FFF) + 1);
            }
        }
        throw new ToolException("Not a valid WebP file.");
    }

    // ── HEIC/AVIF (ISO-BMFF): the Exif item inside the meta box ──────────────────────────────────

    /// <summary>
    /// The TIFF block of a HEIC/AVIF file's Exif item, found through the <c>meta</c> box's item info
    /// (<c>iinf</c>) and item locations (<c>iloc</c>) — the pixels are never touched. Null when the file
    /// has no Exif item or its layout isn't the plain file-offset kind.
    /// </summary>
    public static byte[]? ReadIsobmffExif(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            foreach (var (type, at, size) in Boxes(fs, 0, fs.Length))
            {
                if (type != "meta") continue;
                // meta is a full box: 4 bytes of version/flags before its children.
                int? exifId = null;
                var extents = new Dictionary<int, List<(long Off, long Len)>>();
                foreach (var (child, cat, csize) in Boxes(fs, at + 4, size - 4))
                {
                    if (child == "iinf") exifId = ReadItemInfo(fs, cat, csize);
                    else if (child == "iloc") extents = ReadItemLocations(fs, cat, csize);
                }
                if (exifId is not int id || !extents.TryGetValue(id, out var parts)) return null;
                using var data = new MemoryStream();
                foreach (var (off, len) in parts)
                {
                    if (off < 0 || len < 0 || off + len > fs.Length) return null;
                    fs.Position = off;
                    var buf = new byte[len];
                    fs.ReadExactly(buf);
                    data.Write(buf);
                }
                var item = data.ToArray();
                if (item.Length < 4) return null;
                long tiffAt = BinaryPrimitives.ReadUInt32BigEndian(item);
                return tiffAt < item.Length ? item.AsSpan((int)tiffAt).ToArray() : null;
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The child boxes of a region as (type, content offset, content size); the region is walked by size.</summary>
    static IEnumerable<(string Type, long At, long Size)> Boxes(Stream s, long start, long length)
    {
        long i = start, end = start + length;
        var head = new byte[16];
        while (i + 8 <= end)
        {
            s.Position = i;
            s.ReadExactly(head, 0, 8);
            uint size32 = BinaryPrimitives.ReadUInt32BigEndian(head);
            var type = System.Text.Encoding.ASCII.GetString(head, 4, 4);
            long header = 8, size = size32;
            if (size32 == 1)
            {
                s.ReadExactly(head, 8, 8);
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(head.AsSpan(8));
                header = 16;
            }
            else if (size32 == 0) size = end - i; // runs to the end of the region
            if (size < header || i + size > end) yield break;
            yield return (type, i + header, size - header);
            i += size;
        }
    }

    static int? ReadItemInfo(Stream s, long at, long size)
    {
        var b = ReadBox(s, at, size);
        if (b.Length < 6) return null;
        int version = b[0];
        // infe entries are boxes inside iinf, after its header (4 full-box bytes + the count).
        int header = version == 0 ? 6 : 8;
        using var inner = new MemoryStream(b);
        foreach (var (type, eat, esize) in Boxes(inner, header, b.Length - header))
        {
            if (type != "infe" || esize < 8) continue;
            var e = ReadBox(inner, eat, esize);
            if (e.Length < 12 || e[0] < 2) continue; // only v2+ names an item type
            int id = BinaryPrimitives.ReadUInt16BigEndian(e.AsSpan(4));
            if (System.Text.Encoding.ASCII.GetString(e, 8, 4) == "Exif") return id;
        }
        return null;
    }

    static Dictionary<int, List<(long Off, long Len)>> ReadItemLocations(Stream s, long at, long size)
    {
        var map = new Dictionary<int, List<(long, long)>>();
        var b = ReadBox(s, at, size);
        if (b.Length < 8) return map;
        int version = b[0];
        int offsetSize = b[4] >> 4, lengthSize = b[4] & 0xF;
        int baseSize = b[5] >> 4, indexSize = version >= 1 ? b[5] & 0xF : 0;
        var r = new ByteReader(b, 6);
        int count = version < 2 ? r.U16() : (int)r.U32();
        for (int n = 0; n < count && !r.Done; n++)
        {
            int id = r.U16();
            // Construction method 0 = offsets into this file; 1 (idat box) and 2 (free space) share the
            // same record layout but point elsewhere, so their extents are walked and then set aside.
            bool fileOffsets = version < 1 || r.U16() == 0;
            r.U16(); // data reference index (0 = this file)
            long baseOffset = r.Take(baseSize);
            int extents = r.U16();
            var parts = new List<(long, long)>();
            for (int e = 0; e < extents; e++)
            {
                if (version >= 1 && indexSize > 0) r.Take(indexSize);
                long off = r.Take(offsetSize), len = r.Take(lengthSize);
                parts.Add((baseOffset + off, len));
            }
            if (fileOffsets) map[id] = parts;
        }
        return map;
    }

    static byte[] ReadBox(Stream s, long at, long size)
    {
        if (size < 0 || size > 64 * 1024 * 1024) return [];
        s.Position = at;
        var b = new byte[size];
        s.ReadExactly(b);
        return b;
    }

    /// <summary>Big-endian cursor over a box's bytes; running off the end just stops (Done) instead of throwing.</summary>
    sealed class ByteReader(byte[] b, int at)
    {
        int _at = at;
        public bool Done => _at >= b.Length;
        public long Take(int n)
        {
            long v = 0;
            for (int i = 0; i < n; i++) v = (v << 8) | (uint)(_at < b.Length ? b[_at++] : 0);
            return v;
        }
        public int U16() => (int)Take(2);
        public uint U32() => (uint)Take(4);
    }
}
