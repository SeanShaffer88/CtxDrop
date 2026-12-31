using System.Buffers.Binary;
using System.Text;

namespace CtxDrop.Core;

/// <summary>Unwired, synthetic-only contract for a future narrow 7z pilot.
/// No process, SDK/DLL binding, filesystem path, settings, action ID, or publication.
/// Its structured assertions must eventually come from independently qualified raw
/// metadata; a normalized technical-listing string is NOT such a source.</summary>
internal static class SevenZipPilotContract
{
    internal const long InputLimit = 64L * 1024 * 1024;
    internal const long PayloadLimit = 64L * 1024 * 1024;
    internal const long MemberLimit = 16L * 1024 * 1024;
    internal const long DictionaryLimit = 16L * 1024 * 1024;
    internal const int EntryLimit = 64;
    internal const int NextHeaderLimit = 256 * 1024;
    internal const int NameLimit = 200;
    internal const int RatioLimit = 128;
    static readonly UnicodeEncoding StrictUtf16Le = new(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: true);

    internal enum MemberKind { Unknown, OrdinaryFile, Directory, Link, Special }
    internal enum Codec { Unknown, NoStream, Copy, Lzma, Lzma2 }

    // Nullable properties are deliberate: absent/unproved metadata is not a
    // negative answer. RawNameUtf16Z must come from a lossless source by index.
    internal sealed record RawMember(int Index, ReadOnlyMemory<byte> RawNameUtf16Z, MemberKind Kind,
        long? Size, long? PackedSize, uint? Crc32, Codec Codec, long? DictionaryBytes,
        bool? Encrypted, bool? AntiItem, bool? UnsupportedAttributes);

    internal sealed record RawManifest(string Format, long ArchiveBytes, string SourceSha256,
        bool? Solid, int? VolumeCount, bool? HeaderEncrypted, bool Complete, IReadOnlyList<RawMember> Members);

    internal sealed record Member(int Index, string RawName, string CanonicalName, MemberKind Kind,
        long Size, long PackedSize, uint? Crc32, Codec Codec, long DictionaryBytes);

    internal sealed class Manifest
    {
        internal string SourceSha256 { get; }
        internal long ArchiveBytes { get; }
        internal long PayloadBytes { get; }
        internal IReadOnlyList<Member> Members { get; }

        // Internal prototype value, constructed by Validate from copied scalar facts.
        internal Manifest(string sourceSha256, long archiveBytes, long payloadBytes, IReadOnlyList<Member> members)
        {
            SourceSha256 = sourceSha256; ArchiveBytes = archiveBytes; PayloadBytes = payloadBytes; Members = members;
        }
    }

    static ToolException Refusal() => new("This 7z metadata is missing, ambiguous, unsafe, or outside the narrow pilot limits.");

    // A raw UTF-16Z property is not the same as an arbitrary C string. Require
    // an exact bounded length, one terminal NUL, and no interior NUL or surrogate error.
    internal static string DecodeRawName(ReadOnlyMemory<byte> raw)
    {
        if (raw.Length < 4 || raw.Length > (NameLimit + 1) * 2 || raw.Length % 2 != 0)
            throw Refusal();
        var bytes = raw.Span;
        if (bytes[^1] != 0 || bytes[^2] != 0) throw Refusal();
        try
        {
            string name = StrictUtf16Le.GetString(bytes[..^2]);
            if (name.Contains('\0') || name.Length > NameLimit) throw Refusal();
            return name;
        }
        catch (DecoderFallbackException) { throw Refusal(); }
    }

    internal sealed record HeaderEvidence(long ArchiveBytes, long HeaderOffset, int HeaderSize, uint HeaderCrc);

    // Independent, narrow signature/header envelope preflight: ordinary v0.4
    // 7z at offset zero, bounded unencoded next header at exact EOF, both
    // header CRCs verified. This is not a full 7z metadata parser and does
    // not authorize invoking a codec; the raw structured producer is still open.
    internal static async Task<HeaderEvidence> InspectHeaderAsync(Stream held, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            if (!held.CanRead || !held.CanSeek) throw Refusal();
            long archiveBytes = held.Length;
            if (archiveBytes < 33 || archiveBytes > InputLimit) throw Refusal();
            held.Position = 0;
            byte[] header = new byte[32];
            await held.ReadExactlyAsync(header, ct).ConfigureAwait(false);
            if (!header.AsSpan(0, 6).SequenceEqual(new byte[] { 0x37, 0x7a, 0xbc, 0xaf, 0x27, 0x1c }) ||
                header[6] != 0 || header[7] != 4)
                throw Refusal();
            var crc = new Crc32();
            crc.Append(header.AsSpan(12, 20));
            if (crc.Value != BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8, 4))) throw Refusal();

            ulong offset = BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(12, 8));
            ulong length = BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(20, 8));
            uint expectedCrc = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(28, 4));
            ulong remainder = (ulong)(archiveBytes - header.Length);
            if (offset > remainder || length == 0 || length > NextHeaderLimit || length != remainder - offset)
                throw Refusal();

            held.Position = header.Length + (long)offset;
            byte[] nextHeader = new byte[(int)length];
            await held.ReadExactlyAsync(nextHeader, ct).ConfigureAwait(false);
            // 0x01 is Header. 0x17 EncodedHeader is deliberately refused;
            // SDK metadata parsing must not begin with unbounded decompression.
            crc = new Crc32();
            crc.Append(nextHeader);
            ct.ThrowIfCancellationRequested();
            if (nextHeader[0] != 0x01 || crc.Value != expectedCrc || held.Length != archiveBytes)
                throw Refusal();
            return new(archiveBytes, header.Length + (long)offset, nextHeader.Length, expectedCrc);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
        {
            throw Refusal();
        }
    }
    internal static Manifest Validate(RawManifest input, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (input.Format != "7z" || input.ArchiveBytes < 33 || input.ArchiveBytes > InputLimit ||
            input.SourceSha256 is not { Length: 64 } || !input.SourceSha256.All(char.IsAsciiHexDigit) ||
            input.Solid is not false || input.VolumeCount != 1 || input.HeaderEncrypted is not false ||
            !input.Complete || input.Members is null || input.Members.Count is <= 0 or > EntryLimit)
            throw Refusal();

        int expectedCount = input.Members.Count;
        if (expectedCount is <= 0 or > EntryLimit) throw Refusal();
        var names = new ArchiveMemberNames();
        var members = new List<Member>(expectedCount);
        long payload = 0, packedTotal = 0;
        foreach (var raw in input.Members)
        {
            ct.ThrowIfCancellationRequested();
            if (members.Count >= expectedCount || raw is null || raw.Index != members.Count ||
                raw.Kind is not (MemberKind.OrdinaryFile or MemberKind.Directory) ||
                raw.Encrypted is not false || raw.AntiItem is not false || raw.UnsupportedAttributes is not false ||
                raw.Size is not long size || size < 0 || size > MemberLimit ||
                raw.PackedSize is not long packed || packed < 0 || packed > input.ArchiveBytes ||
                raw.DictionaryBytes is not long dictionary || dictionary < 0 || dictionary > DictionaryLimit)
                throw Refusal();

            bool directory = raw.Kind == MemberKind.Directory;
            string name = DecodeRawName(raw.RawNameUtf16Z);
            // Conservative initial ABI pilot: raw slash-delimited simple ASCII names only.
            // No transformed path, wildcard, control, option/listfile marker, or Unicode
            // normalization assumption. A future widening requires its own fixtures.
            string candidate = directory && name.EndsWith('/') ? name[..^1] : name;
            var segments = candidate.Split('/');
            if (segments.Length > 8 || segments.Any(segment =>
                segment.Length is < 1 or > 64 || segment[0] is '.' or '-' ||
                segment != segment.Trim() ||
                segment.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is ' ' or '.' or '_' or '-'))))
                throw Refusal();
            string canonical = names.Check(name, directory);

            if (directory)
            {
                if (size != 0 || packed != 0 || dictionary != 0 || raw.Codec != Codec.NoStream ||
                    raw.Crc32 is not (null or 0))
                    throw Refusal();
            }
            else if (size == 0)
            {
                // Producer must prove an empty stream and its CRC value; missing CRC
                // does not silently qualify an empty file in this initial pilot.
                if (packed != 0 || dictionary != 0 || raw.Codec != Codec.NoStream || raw.Crc32 != 0)
                    throw Refusal();
            }
            else
            {
                if (raw.Crc32 is null || packed == 0 || size > packed * RatioLimit ||
                    raw.Codec is not (Codec.Copy or Codec.Lzma or Codec.Lzma2) ||
                    (raw.Codec == Codec.Copy ? packed != size || dictionary != 0 : dictionary == 0))
                    throw Refusal();
            }

            if (size > PayloadLimit - payload || packed > input.ArchiveBytes - packedTotal)
                throw Refusal();
            payload += size; packedTotal += packed;
            members.Add(new(raw.Index, name, canonical, raw.Kind, size, packed, raw.Crc32, raw.Codec, dictionary));
        }
        if (members.Count != expectedCount || members.All(m => m.Kind != MemberKind.OrdinaryFile)) throw Refusal();
        ct.ThrowIfCancellationRequested();
        return new(input.SourceSha256.ToUpperInvariant(), input.ArchiveBytes, payload, members.AsReadOnly());
    }

    // Copy only from a producer-provided bounded member stream into a fresh
    // caller-owned staging stream. This is not a process receipt, destination
    // identity check, or final publication. Every failure makes the staging
    // stream untrusted; caller must discard it. The existing byte/CRC copy
    // contract is reused rather than adding another decompression verifier.
    internal static async Task CopyVerifiedAsync(Manifest manifest, int index, Stream input, Stream output, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (index < 0 || index >= manifest.Members.Count) throw Refusal();
        var member = manifest.Members[index];
        if (member.Index != index || member.Kind != MemberKind.OrdinaryFile ||
            member.Size < 0 || member.Size > MemberLimit || member.Crc32 is not uint crc ||
            ReferenceEquals(input, output) || !input.CanRead || !output.CanWrite ||
            !output.CanSeek || output.Position != 0 || output.Length != 0)
            throw Refusal();
        try
        {
            await LegacyZipPayload.CopyVerifiedAsync(input, output, member.Size, crc,
                new byte[LegacyZipPayload.BufferSize], _ => { }, ct).ConfigureAwait(false);
            await output.FlushAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (output.Position != member.Size || output.Length != member.Size) throw Refusal();
        }
        catch (ToolException)
        {
            throw new ToolException("7z member size or CRC verification failed. Staging must not be published.");
        }
    }
}
