using System.Globalization;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace CtxDrop.Core;

/// <summary>
/// Archive listings beyond ZIP: 7z, RAR, TAR and compressed TAR (.tar.gz, .tgz, .tar.bz2, .tar.xz), and single
/// .gz files, read with SharpCompress (MIT, managed code). Only the headers are read: entries are listed with their
/// size and, where the format has one, their CRC-32; no entry is extracted or written to disk.
/// </summary>
public static partial class ContextObjects
{
    static readonly HashSet<string> ListedArchiveFormats = new(StringComparer.Ordinal) { "7z", "rar", "tar", "gzip", "bzip2", "xz" };

    static bool IsListedArchive(InputItem i) => i.Kind == FileKind.Archive && ListedArchiveFormats.Contains(i.Format);

    internal static void Archive(string path, List<ContextChunk> chunks, List<string> notes, CancellationToken ct)
    {
        var entries = new List<(string Path, long Size, long Crc, bool Encrypted)>();
        var options = new ReaderOptions { LeaveStreamOpen = false };
        try
        {
            try
            {
                // Random access first: 7z and RAR need it, and it reads only the headers.
                using var archive = ArchiveFactory.OpenArchive(path, options);
                foreach (var e in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!e.IsDirectory && e.Key is { Length: > 0 } key) entries.Add((key, e.Size, e.Crc, e.IsEncrypted));
                    if (entries.Count > MaxChunks) break;
                }
            }
            catch (Exception ex) when (ex is ArchiveOperationException or InvalidOperationException or InvalidFormatException)
            {
                // Compressed TAR streams (.tar.bz2, .tar.xz) open only as forward readers.
                entries.Clear();
                using var reader = ReaderFactory.OpenReader(path, options);
                while (reader.MoveToNextEntry())
                {
                    ct.ThrowIfCancellationRequested();
                    var e = reader.Entry;
                    if (!e.IsDirectory && e.Key is { Length: > 0 } key) entries.Add((key, e.Size, e.Crc, e.IsEncrypted));
                    if (entries.Count > MaxChunks) break;
                }
            }
        }
        catch (Exception ex) when (ex is CryptographicException or ArchiveException or ArchiveOperationException or InvalidFormatException or IncompleteArchiveException
                                       or NotSupportedException or InvalidOperationException or IOException)
        {
            throw new ToolException(ex is CryptographicException
                ? "This archive is protected with a password. CtxDrop cannot read its file list."
                : $"CtxDrop cannot read the file list of this archive: {ex.Message}");
        }

        int encrypted = 0;
        foreach (var (key, size, crc, isEncrypted) in entries.OrderBy(e => e.Path, StringComparer.Ordinal))
        {
            var text = crc != 0
                ? string.Create(CultureInfo.InvariantCulture, $"{key} ({size} bytes, CRC-32 {crc & 0xFFFFFFFF:x8})")
                : string.Create(CultureInfo.InvariantCulture, $"{key} ({size} bytes)");
            if (isEncrypted) encrypted++;
            chunks.Add(new ContextChunk("entry", text, new ChunkLocation(EntryPath: key)));
        }
        notes.Add("The files inside the archive are listed, not opened.");
        if (encrypted > 0) notes.Add($"{encrypted} of the files are protected with a password.");
    }
}
