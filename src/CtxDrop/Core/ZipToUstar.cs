using System.Buffers.Binary;
using System.Formats.Tar;
using System.IO.Compression;

namespace CtxDrop.Core;

/// <summary>Streams bounded ZIP contents through memory into USTAR, never as loose files.</summary>
internal static class ZipToUstar
{
    internal const long InputLimit = 128L * 1024 * 1024;
    internal const long PayloadLimit = 120L * 1024 * 1024;
    internal const int MemberLimit = 16 * 1024 * 1024;
    internal const int EntryLimit = 2000;
    const int CentralLimit = 2 * 1024 * 1024;
    const int ExpansionRatio = 200;
    const int EocdSize = 22;

    internal sealed record Member(ZipArchiveEntry Entry, string Name, bool Directory, int Length);

    internal static bool Accepts(InputItem input) => input.Readable && !input.CloudOnly && input.Ext == ".zip" &&
        input.Kind == FileKind.Archive && input.Format == "zip" && input.Size is >= EocdSize and <= InputLimit;

    internal static async Task Run(JobContext c, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var token = deadline.Token;
        try
        {
            await using var source = new FileStream(c.Item.Path, FileMode.Open, FileAccess.Read, FileShare.Read,
                65536, FileOptions.Asynchronous);
            int count = ValidateCentralDirectory(source, InputLimit, EntryLimit, token);
            source.Position = 0;
            using var zip = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
            var members = ValidateMembers(zip, count, PayloadLimit, MemberLimit, token);
            token.ThrowIfCancellationRequested();

            var output = c.NewOutput(".tar", "_converted");
            const int block = 512;
            long size = members.Sum(m => block + ((long)m.Length + block - 1) / block * block) + 2 * block;
            if (size > OutputPlanner.ExtractBudget(output.TempPath))
                throw new ToolException("Not enough free space to convert the archive. No TAR was saved.");
            await using (var target = new FileStream(output.TempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                65536, FileOptions.Asynchronous))
            {
                await WriteAsync(target, members, token).ConfigureAwait(false);
                await target.FlushAsync(token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            c.Message = "Converted to uncompressed USTAR. ZIP metadata was not copied.";
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ToolException("Archive conversion reached its time limit. No TAR was saved.");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
        {
            throw new ToolException("Cannot read this supported ZIP archive or write the TAR. No TAR was saved.");
        }
    }

    // Check the bounded, ordinary central directory before ZipArchive materializes entries.
    // This slice deliberately excludes ZIP64, split archives, and global ZIP comments.
    internal static int ValidateCentralDirectory(Stream source, long inputLimit, int entryLimit, CancellationToken ct, List<int>? compressionMethods = null)
    {
        ct.ThrowIfCancellationRequested();
        if (source.Length < EocdSize || source.Length > inputLimit)
            throw new ToolException("Use a ZIP up to 128 MiB.");
        Span<byte> end = stackalloc byte[EocdSize];
        source.Seek(-EocdSize, SeekOrigin.End);
        source.ReadExactly(end);
        if (!end[..4].SequenceEqual("PK\u0005\u0006"u8) || U16(end[4..]) != 0 ||
            U16(end[6..]) != 0 || U16(end[20..]) != 0)
            throw new ToolException("Split ZIPs, trailing content, and ZIP archive comments are not supported.");
        int count = U16(end[10..]);
        long offset = U32(end[16..]);
        long size = U32(end[12..]);
        if (count < 1 || count > entryLimit || U16(end[8..]) != count ||
            size > CentralLimit || offset + size != source.Length - EocdSize)
            throw new ToolException("The ZIP central directory is empty, invalid, or exceeds the supported limits.");

        source.Position = offset;
        Span<byte> header = stackalloc byte[46];
        Span<byte> local = stackalloc byte[30];
        Span<byte> descriptor = stackalloc byte[12];
        long previousEnd = 0;
        for (int i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (source.Position + header.Length > offset + size) throw new InvalidDataException();
            source.ReadExactly(header);
            if (!header[..4].SequenceEqual("PK\u0001\u0002"u8) || U16(header[34..]) != 0 ||
                U16(header[6..]) is < 10 or > 20 ||
                U32(header[20..]) == uint.MaxValue || U32(header[24..]) == uint.MaxValue || U32(header[42..]) >= offset)
                throw new InvalidDataException();
            int flags = U16(header[8..]);
            int method = U16(header[10..]);
            // Deflate level, descriptor, and UTF-8 are ordinary supported ZIP flags.
            if ((flags & ~(0x0006 | 0x0008 | 0x0800)) != 0 || method is not (0 or 8))
                throw new ToolException("Only unencrypted stored or deflated ZIP entries are supported.");
            int nameLength = U16(header[28..]);
            int extraLength = U16(header[30..]);
            int commentLength = U16(header[32..]);
            if (nameLength is < 1 or > 100 || source.Position + nameLength + extraLength + commentLength > offset + size)
                throw new ToolException("Use ZIP names with 1 to 100 ASCII bytes and ordinary central-directory records.");
            var name = new byte[nameLength];
            source.ReadExactly(name);
            if (name.Any(b => b is < 32 or > 126)) throw new InvalidDataException();
            ValidateExtraFields(source, extraLength, ct);
            source.Seek(commentLength, SeekOrigin.Current);
            long next = source.Position;
            long localOffset = U32(header[42..]);
            if (localOffset != previousEnd) throw new InvalidDataException();
            source.Position = localOffset;
            source.ReadExactly(local);
            if (!local[..4].SequenceEqual("PK\u0003\u0004"u8) ||
                U16(local[4..]) != U16(header[6..]) || U16(local[6..]) != flags ||
                U16(local[8..]) != method || !local[10..14].SequenceEqual(header[12..16]) ||
                U16(local[26..]) != nameLength)
                throw new InvalidDataException();
            var localName = new byte[nameLength];
            source.ReadExactly(localName);
            if (!name.AsSpan().SequenceEqual(localName)) throw new InvalidDataException();
            int localExtra = U16(local[28..]);
            if (source.Position + localExtra > offset) throw new InvalidDataException();
            ValidateExtraFields(source, localExtra, ct);
            long payloadEnd = source.Position + U32(header[20..]);
            if (payloadEnd > offset) throw new InvalidDataException();
            if ((flags & 8) == 0)
            {
                if (!local[14..26].SequenceEqual(header[16..28])) throw new InvalidDataException();
                previousEnd = payloadEnd;
            }
            else
            {
                // A descriptor may have a signature, but its CRC and sizes must match the directory.
                source.Position = payloadEnd;
                source.ReadExactly(descriptor[..4]);
                if (descriptor[..4].SequenceEqual("PK\u0007\u0008"u8)) source.ReadExactly(descriptor);
                else source.ReadExactly(descriptor[4..]);
                if (!descriptor.SequenceEqual(header[16..28]) || source.Position > offset)
                    throw new InvalidDataException();
                if (local[14..26].IndexOfAnyExcept((byte)0) >= 0 &&
                    !local[14..26].SequenceEqual(header[16..28])) throw new InvalidDataException();
                previousEnd = source.Position;
            }
            compressionMethods?.Add(method);
            source.Position = next;
        }
        if (source.Position != offset + size || previousEnd != offset) throw new InvalidDataException();
        return count;
    }

    // Allow only conventional timestamp and UID/GID metadata that cannot supply a
    // different filename, file kind or size. Metadata is ignored, not emitted.
    static void ValidateExtraFields(Stream source, int length, CancellationToken ct)
    {
        Span<byte> field = stackalloc byte[4];
        while (length > 0)
        {
            ct.ThrowIfCancellationRequested();
            if (length < field.Length) throw new InvalidDataException();
            source.ReadExactly(field);
            int bytes = U16(field[2..]);
            if (U16(field) is not (0x000a or 0x5455 or 0x7875))
                throw new ToolException("This ZIP uses unsupported extra metadata. No TAR was saved.");
            length -= field.Length;
            if (bytes > length) throw new InvalidDataException();
            source.Seek(bytes, SeekOrigin.Current);
            length -= bytes;
        }
    }

    internal static Member[] ValidateMembers(ZipArchive zip, int expected, long payloadLimit, int memberLimit, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (zip.Entries.Count != expected) throw new InvalidDataException();
        var names = new ArchiveMemberNames();
        var members = new List<Member>(expected);
        long sum = 0;
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            string raw = entry.FullName;
            if (raw.Length is < 1 or > 100 || raw.Any(c => c > 127))
                throw new ToolException("Only ASCII ZIP names up to 100 bytes are supported for USTAR.");
            bool directory = raw.EndsWith('/');
            int attrs = entry.ExternalAttributes;
            int unixKind = (attrs >>> 16) & 0xF000;
            if ((attrs & (int)(FileAttributes.ReparsePoint | FileAttributes.Device | FileAttributes.Offline)) != 0 ||
                (unixKind != 0 && unixKind != (directory ? 0x4000 : 0x8000)) ||
                (!directory && (attrs & (int)FileAttributes.Directory) != 0))
                throw new ToolException("Only ordinary ZIP files and directories are supported. Links and special files were not converted.");
            if (entry.Length < 0 || entry.CompressedLength < 0 || entry.CompressedLength > InputLimit ||
                (directory && (entry.Length != 0 || entry.Crc32 != 0)) || entry.Length > memberLimit ||
                entry.Length > payloadLimit - sum || entry.Length > entry.CompressedLength * ExpansionRatio)
                throw new ToolException("The ZIP exceeds the supported entry, payload, or expansion limit.");
            sum += entry.Length;
            members.Add(new(entry, names.Check(raw, directory), directory, (int)entry.Length));
        }
        return [.. members];
    }

    static async Task WriteAsync(Stream target, Member[] members, CancellationToken ct)
    {
        using var tar = new TarWriter(target, TarEntryFormat.Ustar, leaveOpen: true);
        foreach (var m in members)
        {
            ct.ThrowIfCancellationRequested();
            // Hold at most one validated member in memory. TarWriter sees an exact seekable length.
            var data = new byte[m.Length];
            await using (var input = m.Entry.Open())
            {
                var crc = new Crc32();
                for (int at = 0; at < data.Length;)
                {
                    int read = await input.ReadAsync(data.AsMemory(at, Math.Min(65536, data.Length - at)), ct).ConfigureAwait(false);
                    if (read == 0) throw new InvalidDataException();
                    crc.Append(data.AsSpan(at, read));
                    at += read;
                }
                var extra = new byte[1];
                if (await input.ReadAsync(extra, ct).ConfigureAwait(false) != 0 || crc.Value != m.Entry.Crc32)
                    throw new InvalidDataException();
            }
            using var payload = new MemoryStream(data, writable: false);
            var entry = new UstarTarEntry(m.Directory ? TarEntryType.Directory : TarEntryType.RegularFile,
                m.Directory ? m.Name + "/" : m.Name)
            {
                ModificationTime = DateTimeOffset.UnixEpoch,
                Uid = 0,
                Gid = 0,
                UserName = "",
                GroupName = "",
                Mode = m.Directory ? (UnixFileMode)493 : (UnixFileMode)420,
            };
            if (!m.Directory) entry.DataStream = payload;
            await tar.WriteEntryAsync(entry, ct).ConfigureAwait(false);
        }
    }

    static int U16(ReadOnlySpan<byte> b) => BinaryPrimitives.ReadUInt16LittleEndian(b);
    static uint U32(ReadOnlySpan<byte> b) => BinaryPrimitives.ReadUInt32LittleEndian(b);
}
