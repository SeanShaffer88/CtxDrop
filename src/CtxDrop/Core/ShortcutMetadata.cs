using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace CtxDrop.Core;

/// <summary>Reads bounded local shortcut metadata only. Never asks Windows or a URI handler to resolve a target.</summary>
internal static class ShortcutMetadata
{
    internal const string UrlAction = "file.url.metadata", LinkAction = "file.lnk.metadata";
    internal const int MaxUrlBytes = 4096, LinkHeaderBytes = 76;
    static readonly byte[] ShellLinkClass = new Guid("00021401-0000-0000-c000-000000000046").ToByteArray();
    static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    static readonly Encoding Utf16Le = new UnicodeEncoding(false, false, true);
    static readonly Encoding Utf16Be = new UnicodeEncoding(true, false, true);

    internal static bool IsShortcutExtension(string ext) => ext is ".url" or ".lnk";
    internal static bool IsShortcutAction(string id) => id is UrlAction or LinkAction;

    internal static bool HasEvidence(string path, string ext)
    {
        if (!IsShortcutExtension(ext)) return false;
        try { return Read(path, ext, CancellationToken.None) is not null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return false; }
    }

    internal static object? Read(string path, string ext, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsShortcutExtension(ext) || !IsLocalOrdinarySource(path)) return null;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1);
        long size = stream.Length;
        if (ext == ".lnk")
        {
            if (size < LinkHeaderBytes) return null;
            Span<byte> header = stackalloc byte[LinkHeaderBytes];
            stream.ReadExactly(header);
            return ShellLinkHeader(header, size);
        }
        if (size <= 0 || size > MaxUrlBytes) return null;
        var bytes = new byte[(int)size];
        stream.ReadExactly(bytes);
        ct.ThrowIfCancellationRequested();
        // Refuse a growing input rather than reporting on an incomplete or over-limit copy.
        return stream.ReadByte() < 0 ? InternetShortcut(bytes) : null;
    }

    // No UNC/device source, mapped network drive, online placeholder, or reparse traversal for this reader.
    // Walk from the root downward, so checking an ordinary child never intentionally crosses a linked parent.
    internal static bool IsLocalOrdinarySource(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal)
            || path.StartsWith("//", StringComparison.Ordinal)) return false;
        string full = Path.GetFullPath(path);
        string? root = Path.GetPathRoot(full);
        if (string.IsNullOrEmpty(root) || (OperatingSystem.IsWindows()
            && (root.Length != 3 || root[1] != ':' || new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram))))
            return false;
        const FileAttributes special = FileAttributes.ReparsePoint | FileAttributes.Device;
        string current = root;
        var attributes = FileAttributes.Directory;
        foreach (string component in full[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, component);
            attributes = File.GetAttributes(current);
            if ((attributes & special) != 0 || Detector.IsCloudOnly(attributes)) return false;
        }
        return (attributes & FileAttributes.Directory) == 0;
    }

    static object? ShellLinkHeader(ReadOnlySpan<byte> header, long totalBytes)
    {
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != LinkHeaderBytes
            || !header.Slice(4, 16).SequenceEqual(ShellLinkClass)
            || header[66..].IndexOfAnyExcept((byte)0) >= 0) return null;
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(header[20..]);
        // Cheap lower bounds only. We deliberately never read or validate the optional body.
        int optionalMinimum = (flags & 0x01u) != 0 ? 4 : 0; // IDListSize plus terminal ID
        if ((flags & 0x02u) != 0) optionalMinimum += 28; // shortest LinkInfo header
        optionalMinimum += 2 * BitOperations.PopCount(flags & 0x7Cu); // counts for StringData
        if (totalBytes < LinkHeaderBytes + optionalMinimum) return null;
        return new
        {
            schema = "ctxdrop.shortcut-metadata/1",
            kind = "shell_link",
            header_bytes = LinkHeaderBytes,
            link_flags = $"0x{flags:X8}",
            stored_file_attributes = $"0x{BinaryPrimitives.ReadUInt32LittleEndian(header[24..]):X8}",
            stored_target_size_hint = BinaryPrimitives.ReadUInt32LittleEndian(header[52..]),
            stored_show_command = BinaryPrimitives.ReadUInt32LittleEndian(header[60..]),
            body_omitted = true,
        };
    }

    static object? InternetShortcut(ReadOnlySpan<byte> bytes)
    {
        string text;
        try
        {
            if (bytes.StartsWith("\uFEFF"u8)) text = Utf8.GetString(bytes[3..]);
            else if (bytes.StartsWith(new byte[] { 0xFF, 0xFE })) text = Utf16Le.GetString(bytes[2..]);
            else if (bytes.StartsWith(new byte[] { 0xFE, 0xFF })) text = Utf16Be.GetString(bytes[2..]);
            else text = Utf8.GetString(bytes);
        }
        catch (DecoderFallbackException) { return null; }
        if (text.Any(c => char.IsControl(c) && c is not ('\t' or '\r' or '\n'))) return null;

        bool seenSection = false, inShortcut = false, omittedFields = false;
        string? target = null;
        foreach (string row in text.Split('\n'))
        {
            string line = row.Trim();
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line[0] == '[')
            {
                if (line[^1] != ']') return null;
                inShortcut = line.Equals("[InternetShortcut]", StringComparison.OrdinalIgnoreCase);
                if (inShortcut && seenSection) return null;
                if (inShortcut) seenSection = true;
                else omittedFields = true;
                continue;
            }
            int eq = line.IndexOf('=');
            if (inShortcut && eq > 0 && line.AsSpan(0, eq).Trim().Equals("URL", StringComparison.OrdinalIgnoreCase))
            {
                if (target is not null) return null;
                target = line[(eq + 1)..].Trim();
            }
            else omittedFields = true;
        }
        // Validate only syntax, not existence. Reject ambiguous Windows paths, not treat them as URLs.
        if (string.IsNullOrEmpty(target) || target.Contains('\\') || !Uri.TryCreate(target, UriKind.Absolute, out var uri)
            || !uri.IsWellFormedOriginalString()) return null;
        return new
        {
            schema = "ctxdrop.shortcut-metadata/1",
            kind = "internet_shortcut",
            // Host names, userinfo and even a custom scheme could contain private values.
            scheme = uri.Scheme is "http" or "https" or "file" or "ftp" or "mailto" ? uri.Scheme : "other",
            origin_omitted = true,
            url_details_omitted = true,
            other_fields_omitted = omittedFields,
        };
    }
}
