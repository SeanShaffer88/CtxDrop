using System.Text;

namespace CtxDrop.Core;

/// <summary>
/// Classifies files by content first (magic bytes), then by extension. Content wins because
/// misnamed files are common (a .png that's really a JPEG, extensionless downloads).
/// </summary>
public static class Detector
{
    public const int HeaderSize = 512;


    static readonly HashSet<string> ZipBasedDocs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".epub", ".jar", ".apk", ".aab", ".nupkg", ".vsix", ".appx", ".msix", ".xpi", ".kmz", ".3mf", ".whl",
    };

    /// <summary>Office documents LibreOffice opens, by family: "word", "sheet" or "slides".</summary>
    public static readonly Dictionary<string, string> OfficeFormats = new(StringComparer.OrdinalIgnoreCase)
    {
        [".docx"] = "word", [".docm"] = "word", [".dotx"] = "word", [".doc"] = "word", [".dot"] = "word",
        [".odt"] = "word", [".ott"] = "word", [".rtf"] = "word", [".wpd"] = "word", [".wps"] = "word", [".fodt"] = "word",
        [".xlsx"] = "sheet", [".xlsm"] = "sheet", [".xltx"] = "sheet", [".xls"] = "sheet", [".xlt"] = "sheet",
        [".ods"] = "sheet", [".ots"] = "sheet", [".fods"] = "sheet",
        [".pptx"] = "slides", [".pptm"] = "slides", [".ppsx"] = "slides", [".potx"] = "slides", [".ppt"] = "slides",
        [".pps"] = "slides", [".odp"] = "slides", [".otp"] = "slides", [".fodp"] = "slides",
    };

    // Static fields initialize in textual order: this one reads OfficeFormats, so it comes after it.
    static readonly Dictionary<string, (FileKind Kind, string Format)> ByExt = BuildExtMap();

    static Dictionary<string, (FileKind, string)> BuildExtMap()
    {
        var d = new Dictionary<string, (FileKind, string)>(StringComparer.OrdinalIgnoreCase);
        void Add(FileKind k, string fmt, params string[] exts) { foreach (var e in exts) d[e] = (k, fmt); }

        Add(FileKind.Video, "mp4", ".mp4", ".m4v", ".3gp", ".3g2");
        Add(FileKind.Video, "mov", ".mov", ".qt");
        Add(FileKind.Video, "mkv", ".mkv");
        Add(FileKind.Video, "webm", ".webm");
        Add(FileKind.Video, "avi", ".avi");
        Add(FileKind.Video, "asf", ".wmv", ".asf");
        Add(FileKind.Video, "flv", ".flv");
        Add(FileKind.Video, "mpeg", ".mpg", ".mpeg", ".m2v", ".vob");
        Add(FileKind.Video, "mpegts", ".m2ts", ".mts");
        Add(FileKind.Video, "ogg", ".ogv");

        Add(FileKind.Image, "png", ".png", ".apng");
        Add(FileKind.Image, "jpeg", ".jpg", ".jpeg", ".jfif", ".jpe");
        Add(FileKind.Image, "gif", ".gif");
        Add(FileKind.Image, "bmp", ".bmp", ".dib");
        Add(FileKind.Image, "tiff", ".tif", ".tiff");
        Add(FileKind.Image, "webp", ".webp");
        Add(FileKind.Image, "heic", ".heic", ".heif");
        Add(FileKind.Image, "avif", ".avif");
        Add(FileKind.Image, "ico", ".ico");

        Add(FileKind.Audio, "mp3", ".mp3");
        Add(FileKind.Audio, "wav", ".wav");
        Add(FileKind.Audio, "flac", ".flac");
        Add(FileKind.Audio, "ogg", ".ogg", ".oga", ".opus");
        Add(FileKind.Audio, "m4a", ".m4a", ".m4b");
        Add(FileKind.Audio, "aac", ".aac");
        Add(FileKind.Audio, "asf", ".wma");
        Add(FileKind.Audio, "aiff", ".aif", ".aiff");
        Add(FileKind.Audio, "mka", ".mka", ".weba");

        Add(FileKind.Archive, "zip", ".zip");
        Add(FileKind.Archive, "7z", ".7z");
        Add(FileKind.Archive, "rar", ".rar");
        Add(FileKind.Archive, "gzip", ".gz", ".tgz");
        Add(FileKind.Archive, "tar", ".tar");
        Add(FileKind.Archive, "bzip2", ".bz2");
        Add(FileKind.Archive, "xz", ".xz");
        Add(FileKind.Archive, "iso", ".iso");

        foreach (var (e, fmt) in OfficeFormats) Add(FileKind.Document, fmt, e);
        Add(FileKind.Document, "pdf", ".pdf");

        Add(FileKind.Text, "text",
            ".txt", ".md", ".markdown", ".json", ".jsonc", ".jsonl", ".xml", ".csv", ".tsv", ".log", ".ini", ".cfg", ".conf",
            ".yaml", ".yml", ".toml", ".cs", ".csproj", ".sln", ".js", ".mjs", ".jsx", ".tsx", ".py", ".rb", ".go",
            ".rs", ".java", ".kt", ".c", ".h", ".cpp", ".hpp", ".cc", ".lua", ".sh", ".ps1", ".psm1", ".bat",
            ".cmd", ".sql", ".html", ".htm", ".css", ".scss", ".svg", ".srt", ".vtt", ".ass", ".gitignore", ".env");
        return d;
    }

    // Windows file attributes that mark a file whose data isn't on this PC. Reading even its first bytes would
    // download it, and CtxDrop works offline only, so such a file is never opened.
    const int Offline = 0x1000, RecallOnOpen = 0x40000, RecallOnDataAccess = 0x400000;

    public const string NotOnThisComputer = "CtxDrop works offline only. Download the file first, then drop it again.";

    public static bool IsCloudOnly(FileAttributes a) => ((int)a & (Offline | RecallOnOpen | RecallOnDataAccess)) != 0;

    public static void Classify(InputItem item)
    {
        item.IsContextBundle = false;
        item.HasSqliteHeader = false;
        item.HasParquetHeader = false;
        item.HasShortcutMetadata = false;
        item.HasFontMetadata = false;
        item.HasCodeStructure = false;
        var ext = item.Ext;
        if (FontMetadata.Supports(ext))
        {
            item.HasFontMetadata = FontMetadata.Read(item.Path, ext, CancellationToken.None, out bool ordinaryFont) is not null;
            item.Kind = FileKind.Other;
            item.Format = ext[1..];
            if (!ordinaryFont)
            {
                item.Readable = false;
                item.Note = "CtxDrop cannot read this font as an ordinary local file.";
            }
            return;
        }
        item.HasMsiHeader = false;
        if (ext == ".msi" && OperatingSystem.IsWindows())
        {
            item.HasMsiHeader = MsiPackageSummary.TryProbe(item.Path, out _, out bool ordinary);
            if (!ordinary)
            {
                item.Readable = false;
                item.Note = "CtxDrop cannot read this MSI as an ordinary local file.";
            }
            item.Kind = FileKind.Other;
            item.Format = "msi";
            return;
        }
        FileAttributes attrs = 0;
        try { attrs = File.GetAttributes(item.Path); } // metadata only; doesn't download anything
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        if (IsCloudOnly(attrs))
        {
            item.CloudOnly = true;
            item.Readable = false; // no action may open it
            (item.Kind, item.Format) = ByExt.TryGetValue(ext, out var known) ? known : (FileKind.Other, ext.TrimStart('.'));
            item.Note = "This file is not on this computer. " + NotOnThisComputer;
            return;
        }

        var buf = new byte[HeaderSize];
        int n = 0;
        try
        {
            using var fs = new FileStream(item.Path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.None);
            n = ReadFully(fs, buf);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            item.Readable = false;
            item.Note = "CtxDrop cannot read this file (locked or access denied)";
        }

        var head = buf.AsSpan(0, n);
        item.IsContextBundle = MenuContentEvidence.IsContextBundleHeader(head);
        item.HasSqliteHeader = head.Length >= 100 && head.StartsWith("SQLite format 3\0"u8);
        item.HasParquetHeader = ext == ".parquet" && head.StartsWith("PAR1"u8);
        var sniffed = n > 0 ? Sniff(head, ext) : null;
        bool hasExt = ByExt.TryGetValue(ext, out var byExt);

        if (sniffed is { } s)
        {
            item.Kind = s.Kind;
            item.Format = s.Format;
            if (hasExt && (byExt.Kind != s.Kind || (s.Kind == FileKind.Image && byExt.Format != s.Format)))
                item.Note = $"Content is {s.Format.ToUpperInvariant()} despite the {ext} extension";
        }
        else if (hasExt)
        {
            item.Kind = byExt.Kind;
            item.Format = byExt.Format;
        }
        else if (n > 0 && LooksLikeText(head))
        {
            item.Kind = FileKind.Text;
            item.Format = "text";
        }
        else
        {
            item.Kind = FileKind.Other;
            item.Format = ext.TrimStart('.');
        }

        item.HasCodeStructure = CodeStructure.IsCandidate(head, item);
        if (item.Size == 0) item.Note = "Empty file";
        item.HasShortcutMetadata = item.Readable && ShortcutMetadata.HasEvidence(item.Path, ext);
        if (item.Format == "gif" && item.Readable && item.Size > 0) item.Animated = GifIsAnimated(item.Path);
    }

    public static (FileKind Kind, string Format)? Sniff(ReadOnlySpan<byte> h, string ext)
    {
        if (h.Length < 2) return null;
        if (ext == ".parquet" && h.StartsWith("PAR1"u8)) return (FileKind.Other, "parquet");

        if (At(h, 0, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return (FileKind.Image, "png");
        if (At(h, 0, [0xFF, 0xD8, 0xFF])) return (FileKind.Image, "jpeg");
        if (At(h, 0, "GIF87a"u8) || At(h, 0, "GIF89a"u8)) return (FileKind.Image, "gif");
        if (At(h, 0, [0x49, 0x49, 0x2A, 0x00]) || At(h, 0, [0x4D, 0x4D, 0x00, 0x2A])) return (FileKind.Image, "tiff");
        if (At(h, 0, "BM"u8) && h.Length >= 18)
        {
            uint dib = BitConverter.ToUInt32(h.Slice(14, 4));
            if (dib is 12 or 40 or 52 or 56 or 64 or 108 or 124) return (FileKind.Image, "bmp");
        }
        if (At(h, 0, [0x00, 0x00, 0x01, 0x00]) && ext == ".ico") return (FileKind.Image, "ico");

        if (At(h, 0, "RIFF"u8) && h.Length >= 12)
        {
            if (At(h, 8, "WEBP"u8)) return (FileKind.Image, "webp");
            if (At(h, 8, "WAVE"u8)) return (FileKind.Audio, "wav");
            if (At(h, 8, "AVI "u8)) return (FileKind.Video, "avi");
        }

        if (h.Length >= 12 && At(h, 4, "ftyp"u8))
        {
            var brand = Encoding.ASCII.GetString(h.Slice(8, 4));
            var compat = h.Slice(8, Math.Min(h.Length - 8, 56));
            switch (brand)
            {
                case "avif" or "avis":
                    return (FileKind.Image, "avif");
                case "mif1" or "msf1":
                    return compat.IndexOf("avif"u8) >= 0 ? (FileKind.Image, "avif") : (FileKind.Image, "heic");
                case "heic" or "heix" or "hevc" or "hevx" or "heim" or "heis":
                    return (FileKind.Image, "heic");
                case "M4A " or "M4B " or "M4P ":
                    return (FileKind.Audio, "m4a");
                case "qt  ":
                    return (FileKind.Video, "mov");
            }
            if (ext is ".m4a" or ".m4b") return (FileKind.Audio, "m4a");
            return (FileKind.Video, "mp4");
        }

        if (At(h, 0, [0x1A, 0x45, 0xDF, 0xA3]))
        {
            if (ext is ".mka" or ".weba") return (FileKind.Audio, "mka");
            if (ext == ".webm" || h.IndexOf("webm"u8) >= 0) return (FileKind.Video, "webm");
            return (FileKind.Video, "mkv");
        }

        if (At(h, 0, "OggS"u8))
            return ext == ".ogv" || h.IndexOf("theora"u8) >= 0 ? (FileKind.Video, "ogg") : (FileKind.Audio, "ogg");
        if (At(h, 0, "fLaC"u8)) return (FileKind.Audio, "flac");
        if (At(h, 0, "ID3"u8)) return (FileKind.Audio, "mp3");
        if (At(h, 0, "FORM"u8) && h.Length >= 12 && (At(h, 8, "AIFF"u8) || At(h, 8, "AIFC"u8))) return (FileKind.Audio, "aiff");
        if (At(h, 0, [0x30, 0x26, 0xB2, 0x75, 0x8E, 0x66, 0xCF, 0x11]))
            return ext == ".wma" ? (FileKind.Audio, "asf") : (FileKind.Video, "asf");
        if (At(h, 0, "FLV"u8)) return (FileKind.Video, "flv");
        if (At(h, 0, [0x00, 0x00, 0x01, 0xBA]) || At(h, 0, [0x00, 0x00, 0x01, 0xB3])) return (FileKind.Video, "mpeg");
        if (h.Length > 376 && h[0] == 0x47 && h[188] == 0x47 && h[376] == 0x47) return (FileKind.Video, "mpegts");

        if (At(h, 0, [0x50, 0x4B, 0x03, 0x04]) || At(h, 0, [0x50, 0x4B, 0x05, 0x06]))
            return OfficeFormats.TryGetValue(ext, out var zf) ? (FileKind.Document, zf)
                : ZipBasedDocs.Contains(ext) ? (FileKind.Other, "zipdoc") : (FileKind.Archive, "zip");
        // OLE2 compound file: legacy .doc/.xls/.ppt (also .msi and others, left as Other).
        if (At(h, 0, [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]))
            return OfficeFormats.TryGetValue(ext, out var of) ? (FileKind.Document, of) : (FileKind.Other, "ole");
        if (At(h, 0, @"{\rtf"u8)) return (FileKind.Document, "word");
        if (At(h, 0, [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C])) return (FileKind.Archive, "7z");
        if (At(h, 0, [0x52, 0x61, 0x72, 0x21, 0x1A, 0x07])) return (FileKind.Archive, "rar");
        if (At(h, 0, [0x1F, 0x8B])) return (FileKind.Archive, "gzip");
        if (At(h, 0, "BZh"u8)) return (FileKind.Archive, "bzip2");
        if (At(h, 0, [0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00])) return (FileKind.Archive, "xz");
        if (h.Length > 262 && At(h, 257, "ustar"u8)) return (FileKind.Archive, "tar");

        if (At(h, 0, "%PDF"u8)) return (FileKind.Document, "pdf");
        if (At(h, 0, "SQLite format 3\0"u8)) return (FileKind.Other, "sqlite");
        if (At(h, 0, "MZ"u8)) return (FileKind.Other, "exe");

        // Weak signatures last: raw ADTS AAC and MPEG audio frames.
        if (h[0] == 0xFF && (h[1] & 0xF6) == 0xF0) return (FileKind.Audio, "aac");
        if (h[0] == 0xFF && (h[1] & 0xE0) == 0xE0 && ext is ".mp3" or "") return (FileKind.Audio, "mp3");

        return null;
    }

    public static bool LooksLikeText(ReadOnlySpan<byte> h)
    {
        if (h.Length >= 2 && ((h[0] == 0xFF && h[1] == 0xFE) || (h[0] == 0xFE && h[1] == 0xFF))) return true;
        int control = 0;
        foreach (var b in h)
        {
            if (b == 0) return false;
            if (b < 0x09 || (b > 0x0D && b < 0x20)) control++;
        }
        return control <= h.Length / 50;
    }

    /// <summary>Walks GIF blocks without decoding pixels; true when there is more than one frame.</summary>
    public static bool GifIsAnimated(string path)
    {
        try
        {
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096);
            return GifIsAnimated(s);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public static bool GifIsAnimated(Stream s)
    {
        var hdr = new byte[13];
        if (ReadFully(s, hdr) < 13) return false;
        int flags = hdr[10];
        if ((flags & 0x80) != 0) s.Seek(3L * (1 << ((flags & 7) + 1)), SeekOrigin.Current);

        int frames = 0;
        while (true)
        {
            int b = s.ReadByte();
            switch (b)
            {
                case 0x21: // extension
                    if (s.ReadByte() < 0 || !SkipSubBlocks(s)) return false;
                    break;
                case 0x2C: // image descriptor
                    if (++frames > 1) return true;
                    var desc = new byte[9];
                    if (ReadFully(s, desc) < 9) return false;
                    if ((desc[8] & 0x80) != 0) s.Seek(3L * (1 << ((desc[8] & 7) + 1)), SeekOrigin.Current);
                    if (s.ReadByte() < 0 || !SkipSubBlocks(s)) return false; // LZW min code size + data
                    break;
                default: // 0x3B trailer, EOF, or garbage
                    return false;
            }
        }
    }

    static bool SkipSubBlocks(Stream s)
    {
        while (true)
        {
            int n = s.ReadByte();
            if (n < 0) return false;
            if (n == 0) return true;
            s.Seek(n, SeekOrigin.Current);
        }
    }

    static bool At(ReadOnlySpan<byte> h, int offset, ReadOnlySpan<byte> sig) =>
        h.Length >= offset + sig.Length && h.Slice(offset, sig.Length).SequenceEqual(sig);

    static int ReadFully(Stream s, byte[] buf)
    {
        int total = 0;
        while (total < buf.Length)
        {
            int r = s.Read(buf, total, buf.Length - total);
            if (r <= 0) break;
            total += r;
        }
        return total;
    }
}
