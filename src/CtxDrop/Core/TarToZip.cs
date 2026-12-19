using System.Formats.Tar;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace CtxDrop.Core;

/// <summary>Streams a narrow USTAR subset directly into a new ZIP. No input entry is a filesystem path.</summary>
internal static class TarToZip
{
    internal const long InputLimit = 128L * 1024 * 1024;
    internal const long PayloadLimit = 120L * 1024 * 1024;
    internal const int EntryLimit = 2_000;
    const int Block = 512;
    static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal sealed record Member(string Name, bool Directory, long Length);
    sealed record Seen(string Name, bool Directory, bool Explicit);

    internal static bool Accepts(InputItem input) => input.Readable && input.Ext == ".tar" &&
        input.Kind == FileKind.Archive && input.Format == "tar" && input.Size <= InputLimit;

    internal static async Task Run(JobContext c, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var token = deadline.Token;
        try
        {
            await using var source = new FileStream(c.Item.Path, FileMode.Open, FileAccess.Read, FileShare.Read,
                65536, FileOptions.Asynchronous);
            var members = await ValidateAsync(source, InputLimit, PayloadLimit, EntryLimit, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var output = c.NewOutputIn(c.Item.Dir, c.Item.Stem + "_converted", ".zip");
            // Uncompressed payload plus conservative local/central ZIP headers and deflate overhead.
            long estimate = members.Sum(m => m.Length + 2048) + 1024 * 1024;
            if (estimate > OutputPlanner.ExtractBudget(output.TempPath))
                throw new ToolException("Not enough free space to convert the archive. No ZIP was saved.");
            await using (var file = new FileStream(output.TempPath, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 65536, FileOptions.Asynchronous))
            {
                await WriteAsync(source, file, members, token).ConfigureAwait(false);
                await file.FlushAsync(token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            c.Message = "Converted to ZIP. Archive metadata was not copied.";
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ToolException("Archive conversion reached its time limit. No ZIP was saved.");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or DecoderFallbackException
                                    or ArgumentException or UnauthorizedAccessException)
        {
            throw new ToolException("Cannot read this standard USTAR archive or write the ZIP. No ZIP was saved.");
        }
    }

    // TarReader normally accepts extension headers. Check the physical record types and
    // lengths first so it never interprets PAX, GNU, sparse, or other extension records.
    internal static async Task<Member[]> ValidateAsync(Stream source, long inputLimit, long payloadLimit,
        int entryLimit, CancellationToken ct)
    {
        if (source.Length > inputLimit || source.Length < Block * 2 || source.Length % Block != 0)
            throw new ToolException("Use a complete uncompressed USTAR archive up to 128 MiB.");
        var members = new List<Member>();
        var seen = new Dictionary<string, Seen>(StringComparer.OrdinalIgnoreCase);
        byte[] header = new byte[Block];
        long total = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            await source.ReadExactlyAsync(header, ct).ConfigureAwait(false);
            if (Array.TrueForAll(header, b => b == 0))
            {
                // Require the second end marker and do not hide concatenated or trailing content.
                long remaining = source.Length - source.Position;
                if (remaining < Block) throw new InvalidDataException();
                byte[] tail = new byte[32768];
                while (remaining > 0)
                {
                    var count = (int)Math.Min(tail.Length, remaining);
                    await source.ReadExactlyAsync(tail.AsMemory(0, count), ct).ConfigureAwait(false);
                    if (tail.AsSpan(0, count).ContainsAnyExcept((byte)0)) throw new InvalidDataException();
                    remaining -= count;
                }
                return [.. members];
            }
            if (members.Count >= entryLimit) throw new ToolException("The archive has too many entries. No ZIP was saved.");
            if (!header.AsSpan(257, 6).SequenceEqual("ustar\0"u8) ||
                !header.AsSpan(263, 2).SequenceEqual("00"u8) ||
                (header[156] != (byte)'0' && header[156] != 0 && header[156] != (byte)'5') ||
                header.AsSpan(157, 100).ContainsAnyExcept((byte)0))
                throw new ToolException("Only standard USTAR regular files and directories are supported. No ZIP was saved.");

            long checksum = 0;
            for (int i = 0; i < Block; i++) checksum += i is >= 148 and < 156 ? 32 : header[i];
            if (Octal(header.AsSpan(148, 8)) != checksum) throw new InvalidDataException();
            long length = Octal(header.AsSpan(124, 12));
            bool directory = header[156] == (byte)'5';
            if ((directory && length != 0) || length > payloadLimit - total)
                throw new ToolException("The archive exceeds the supported payload limit or has invalid directory data.");
            total += length;
            var shortName = ReadString(header.AsSpan(0, 100));
            var prefix = ReadString(header.AsSpan(345, 155));
            var raw = prefix.Length == 0 ? shortName : prefix + "/" + shortName;
            if (shortName.Length == 0) throw new InvalidDataException();
            var name = CheckName(raw, directory, seen);
            members.Add(new(name, directory, length));
            long payloadBlocks = (length + Block - 1) / Block * Block;
            if (payloadBlocks > source.Length - source.Position) throw new InvalidDataException();
            source.Seek(payloadBlocks, SeekOrigin.Current);
        }
    }

    static async Task WriteAsync(Stream source, Stream output, Member[] expected, CancellationToken ct)
    {
        source.Position = 0;
        using var tar = new TarReader(source, leaveOpen: true);
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        byte[] buffer = new byte[65536];
        foreach (var member in expected)
        {
            ct.ThrowIfCancellationRequested();
            var entry = await tar.GetNextEntryAsync(copyData: false, ct).ConfigureAwait(false);
            if (entry is null || entry.Format != TarEntryFormat.Ustar || entry.Length != member.Length ||
                (member.Directory ? entry.EntryType != TarEntryType.Directory :
                    entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)) ||
                !string.Equals(member.Directory ? entry.Name.TrimEnd('/') : entry.Name, member.Name, StringComparison.Ordinal))
                throw new InvalidDataException();
            var dest = zip.CreateEntry(member.Directory ? member.Name + "/" : member.Name,
                member.Directory ? CompressionLevel.NoCompression : CompressionLevel.Fastest);
            // Intentionally rebuild only safe names, kinds and bytes. Do not copy permission bits or dates.
            dest.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
            dest.ExternalAttributes = member.Directory ? (int)FileAttributes.Directory : 0;
            if (member.Directory) continue;
            await using var target = dest.Open();
            long remaining = member.Length;
            while (remaining > 0)
            {
                ct.ThrowIfCancellationRequested();
                int count = (int)Math.Min(buffer.Length, remaining);
                if (entry.DataStream is not { } data) throw new InvalidDataException();
                await data.ReadExactlyAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
                await target.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
                remaining -= count;
            }
        }
    }

    static long Octal(ReadOnlySpan<byte> raw)
    {
        long result = 0;
        int i = 0;
        while (i < raw.Length && raw[i] == (byte)' ') i++;
        int digits = 0;
        while (i < raw.Length && raw[i] is >= (byte)'0' and <= (byte)'7')
        {
            digits++;
            result = result * 8 + raw[i++] - (byte)'0';
        }
        if (digits == 0) throw new InvalidDataException();
        while (i < raw.Length)
            if (raw[i++] is not (0 or (byte)' ')) throw new InvalidDataException();
        return result;
    }

    static string ReadString(ReadOnlySpan<byte> raw)
    {
        int end = raw.IndexOf((byte)0);
        if (end == -1) end = raw.Length;
        if (raw[end..].ContainsAnyExcept((byte)0)) throw new InvalidDataException();
        return StrictUtf8.GetString(raw[..end]);
    }

    static string CheckName(string raw, bool directory, Dictionary<string, Seen> seen)
    {
        string name = directory && raw.EndsWith('/') ? raw[..^1] : raw;
        var segments = name.Split('/');
        if (segments.Length > 32 || !name.IsNormalized(NormalizationForm.FormKC) ||
            name.IndexOfAny(['\\', ':', '<', '>', '"', '|', '?', '*']) >= 0 ||
            name.EnumerateRunes().Any(c => Rune.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format))
            throw UnsafeName();
        string path = "";
        for (int i = 0; i < segments.Length; i++)
        {
            string segment = segments[i];
            if (segment.Length == 0 || segment != segment.Trim() || segment.EndsWith('.') ||
                segment.Contains('~') || DeviceName(segment))
                throw UnsafeName();
            path = i == 0 ? segment : path + "/" + segment;
            bool leaf = i == segments.Length - 1;
            bool dir = !leaf || directory;
            if (seen.TryGetValue(path, out var prior) &&
                (prior.Name != path || prior.Directory != dir || (leaf && prior.Explicit)))
                throw UnsafeName();
            if (leaf || prior is null) seen[path] = new(path, dir, leaf);
        }
        return name;
    }

    static bool DeviceName(string segment)
    {
        string stem = segment.Split('.', 2)[0].TrimEnd().ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
             stem.StartsWith("LPT", StringComparison.Ordinal)) && stem[3] is >= '0' and <= '9');
    }

    static ToolException UnsafeName() =>
        new("The archive contains an unsafe or ambiguous entry name. No ZIP was saved.");
}
