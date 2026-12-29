using System.Buffers.Binary;
using System.Text;
using static CtxDrop.Core.SevenZipPilotContract;

namespace CtxDrop.Tests;

public sealed class SevenZipPilotContractTests
{
    static byte[] RawName(string name) => Encoding.Unicode.GetBytes(name + "\0");

    static uint Crc(byte[] bytes)
    {
        var crc = new Crc32(); crc.Append(bytes); return crc.Value;
    }

    static RawMember File(int index, string name, byte[]? content = null)
    {
        content ??= [1, 2, 3];
        return new(index, RawName(name), MemberKind.OrdinaryFile, content.Length, content.Length,
            Crc(content), content.Length == 0 ? Codec.NoStream : Codec.Copy, 0, false, false, false);
    }

    static RawMember Directory(int index, string name) =>
        new(index, RawName(name), MemberKind.Directory, 0, 0, null, Codec.NoStream, 0, false, false, false);

    static RawManifest Archive(params RawMember[] members) =>
        new("7z", 1024, new string('a', 64), false, 1, false, true, members);

    static byte[] HeaderFixture(byte[] nextHeader, byte[]? payload = null)
    {
        payload ??= [9, 8, 7];
        byte[] signature = new byte[32];
        new byte[] { 0x37, 0x7a, 0xbc, 0xaf, 0x27, 0x1c, 0, 4 }.CopyTo(signature, 0);
        BinaryPrimitives.WriteUInt64LittleEndian(signature.AsSpan(12, 8), (ulong)payload.Length);
        BinaryPrimitives.WriteUInt64LittleEndian(signature.AsSpan(20, 8), (ulong)nextHeader.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(signature.AsSpan(28, 4), Crc(nextHeader));
        BinaryPrimitives.WriteUInt32LittleEndian(signature.AsSpan(8, 4), Crc(signature[12..]));
        return [..signature, ..payload, ..nextHeader];
    }

    [Fact]
    public async Task Header_preflight_reads_only_exact_bounded_unencoded_envelope()
    {
        // The synthetic bytes model the envelope, not a parsable archive.
        byte[] header = [0x01, 0x00];
        using var file = new MemoryStream(HeaderFixture(header));
        var evidence = await InspectHeaderAsync(file, default);
        Assert.Equal(37, evidence.ArchiveBytes);
        Assert.Equal(35, evidence.HeaderOffset);
        Assert.Equal(2, evidence.HeaderSize);
        Assert.Equal(Crc(header), evidence.HeaderCrc);
    }

    [Fact]
    public async Task Header_preflight_refuses_encoded_truncated_bad_crc_huge_offset_and_trailing_data()
    {
        var valid = HeaderFixture([0x01, 0]);
        var badStart = valid.ToArray(); badStart[8] ^= 1;
        var badNext = valid.ToArray(); badNext[^1] ^= 1;
        var badOffset = valid.ToArray();
        BinaryPrimitives.WriteUInt64LittleEndian(badOffset.AsSpan(12, 8), ulong.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(badOffset.AsSpan(8, 4), Crc(badOffset[12..32]));
        byte[][] invalid = [
            HeaderFixture([0x17,0]), valid[..^1], badStart, badNext, badOffset,
            [..new byte[]{0},..valid], [..valid,0], HeaderFixture(new byte[NextHeaderLimit + 1])
        ];
        foreach (var bytes in invalid)
        {
            using var file = new MemoryStream(bytes);
            await Assert.ThrowsAsync<ToolException>(() => InspectHeaderAsync(file, default));
        }
        using var original = new MemoryStream(valid);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            InspectHeaderAsync(original,new CancellationToken(true)));
    }
    [Fact]
    public void Validates_entire_manifest_and_copies_exact_raw_names()
    {
        var child = File(1, "folder/plain file.txt");
        var rawBytes = child.RawNameUtf16Z.ToArray();
        child = child with { RawNameUtf16Z = rawBytes };
        var compressed = File(3, "compressed.bin") with
        {
            Size = 128, PackedSize = 16, Codec = Codec.Lzma2, DictionaryBytes = 4096
        };
        var plan = Validate(Archive(Directory(0, "folder/"), child, File(2, "empty", []), compressed), default);
        rawBytes[0] = 0;
        Assert.Equal(new string('A', 64), plan.SourceSha256);
        Assert.Equal(1024, plan.ArchiveBytes);
        Assert.Equal(131, plan.PayloadBytes);
        Assert.Equal(["folder", "folder/plain file.txt", "empty", "compressed.bin"], plan.Members.Select(m => m.CanonicalName).ToArray());
        Assert.Equal("folder/", plan.Members[0].RawName);
        Assert.Equal("folder/plain file.txt", plan.Members[1].RawName);
        Assert.True(ArchiveExtractionGate.IsBlocked(ArchiveExtractionGate.ActionId));
    }

    [Fact]
    public void Raw_utf16z_requires_exact_terminator_and_valid_code_units()
    {
        foreach (byte[] malformed in new byte[][] {
            [], [0x61, 0], [0x61, 0, 0], [0x61, 0, 0x62, 0],
            [0x61, 0, 0, 0, 0x62, 0, 0, 0], [0x00, 0xd8, 0, 0]
        })
            Assert.Throws<ToolException>(() => DecodeRawName(malformed));
        Assert.Equal("A\r\nB", DecodeRawName(RawName("A\r\nB")));
        Assert.Throws<ToolException>(() => Validate(Archive(File(0, "A\r\nB")), default));
        // The actual raw underscore is fine when metadata is proven lossless;
        // it cannot be assumed from a lossy console listing.
        Assert.Equal("A_B", Assert.Single(Validate(Archive(File(0, "A_B")), default).Members).RawName);
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("/absolute")]
    [InlineData("x/../child")]
    [InlineData("x\\ambiguous")]
    [InlineData("x/CON.txt")]
    [InlineData("x/ads:payload")]
    [InlineData("x//a")]
    [InlineData("x/last.")]
    [InlineData("x/ bad")]
    [InlineData("-switch")]
    [InlineData("@listfile")]
    [InlineData("wild*")]
    [InlineData("é.txt")]
    [InlineData("a/b/c/d/e/f/g/h/i")]
    public void Refuses_names_outside_conservative_raw_path_subset(string name) =>
        Assert.Throws<ToolException>(() => Validate(Archive(File(0, name)), default));

    [Fact]
    public void Refuses_case_duplicates_parent_conflict_and_unknown_or_special_metadata()
    {
        RawManifest[] invalid = [
            Archive(File(0,"a.txt"),File(1,"A.txt")),
            Archive(File(0,"a"),File(1,"a/child")),
            Archive(File(0,"a"),File(0,"b")),
            Archive(File(0,"a") with { Kind = MemberKind.Link }),
            Archive(File(0,"a") with { Kind = MemberKind.Special }),
            Archive(File(0,"a") with { Kind = MemberKind.Unknown }),
            Archive(File(0,"a") with { Encrypted = true }),
            Archive(File(0,"a") with { Encrypted = null }),
            Archive(File(0,"a") with { AntiItem = true }),
            Archive(File(0,"a") with { UnsupportedAttributes = true }),
            Archive(File(0,"a") with { UnsupportedAttributes = null }),
            Archive(File(0,"a") with { Crc32 = null }),
            Archive(File(0,"empty",[]) with { Crc32 = null }),
            Archive(Directory(0,"folder") with { Size = 1 },File(1,"regular")),
            Archive(Directory(0,"folder")),
            Archive(File(0,"a")) with { Complete = false },
            Archive(File(0,"a")) with { Solid = true },
            Archive(File(0,"a")) with { VolumeCount = 2 },
            Archive(File(0,"a")) with { HeaderEncrypted = null },
            Archive(File(0,"a")) with { HeaderEncrypted = true },
            Archive(File(0,"a")) with { SourceSha256 = "invalid" },
            Archive(File(0,"a")) with { Format = "zip" }
        ];
        foreach (var manifest in invalid)
            Assert.Throws<ToolException>(() => Validate(manifest, default));
    }

    [Fact]
    public void Refuses_resource_limits_before_streams_or_allocation()
    {
        var item = File(0,"a");
        RawManifest[] invalid = [
            Archive(item) with { ArchiveBytes = InputLimit + 1 },
            Archive(item with { Size = MemberLimit + 1 }),
            Archive(item with { PackedSize = null }),
            Archive(item with { Size = 129, PackedSize = 1, Codec = Codec.Lzma, DictionaryBytes = 4096 }),
            Archive(item with { Codec = Codec.Lzma2, DictionaryBytes = DictionaryLimit + 1 }),
            Archive(item with { Codec = Codec.Unknown }),
            Archive(item with { PackedSize = 2 }),
            Archive(item with { Size = 0, PackedSize = 0, Crc32 = 0, Codec = Codec.Copy }),
            Archive(item with { Size = 2, PackedSize = 0, Codec = Codec.Lzma, DictionaryBytes = 4096 }),
            Archive(Enumerable.Range(0,EntryLimit+1).Select(i=>File(i,$"file{i}")).ToArray()),
            Archive(Enumerable.Range(0,5).Select(i=>File(i,$"file{i}") with
            { Size = MemberLimit, PackedSize = MemberLimit }).ToArray()) with { ArchiveBytes = InputLimit },
            Archive(File(0,"a") with { Size = 700, PackedSize = 700 },File(1,"b") with { Size = 400, PackedSize = 400 })
        ];
        foreach (var manifest in invalid)
            Assert.Throws<ToolException>(() => Validate(manifest, default));
        Assert.ThrowsAny<OperationCanceledException>(() => Validate(Archive(item), new CancellationToken(true)));
    }

    [Fact]
    public async Task Bounded_stream_copy_checks_exact_bytes_crc_and_empty_file()
    {
        byte[] actual = [1, 3, 5, 7];
        var plan = Validate(Archive(File(0,"regular",actual),File(1,"empty",[])),default);
        using var input = new MemoryStream(actual);
        using var staging = new MemoryStream();
        await CopyVerifiedAsync(plan,0,input,staging,default);
        Assert.Equal(actual, staging.ToArray());
        using var zero = new MemoryStream();
        using var emptyStage = new MemoryStream();
        await CopyVerifiedAsync(plan,1,zero,emptyStage,default);
        Assert.Equal(0L,emptyStage.Length);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Truncated_excess_and_crc_failure_cannot_approve_staging(int kind)
    {
        byte[] expected = [1,2,3];
        byte[] bad = kind switch { 0 => [1,2], 1 => [1,2,3,4], _ => [1,2,4] };
        var plan = Validate(Archive(File(0,"a",expected)),default);
        using var input = new MemoryStream(bad);
        using var stage = new MemoryStream();
        await Assert.ThrowsAsync<ToolException>(() => CopyVerifiedAsync(plan,0,input,stage,default));
        Assert.InRange(stage.Length,0L,3L); // never writes beyond declared size
    }

    [Fact]
    public async Task Caller_cannot_copy_directory_or_nonempty_destination_and_cancel_is_fail_closed()
    {
        var plan = Validate(Archive(Directory(0,"folder"),File(1,"file")),default);
        using var input = new MemoryStream(new byte[]{1,2,3});
        using var stage = new MemoryStream();
        await Assert.ThrowsAsync<ToolException>(() => CopyVerifiedAsync(plan,0,input,stage,default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CopyVerifiedAsync(plan,1,input,stage,new CancellationToken(true)));
        Assert.Equal(0L,stage.Length);
        using var occupied = new MemoryStream(new byte[]{9});
        await Assert.ThrowsAsync<ToolException>(() => CopyVerifiedAsync(plan,1,input,occupied,default));
        Assert.Equal(new byte[]{9},occupied.ToArray());
    }
}
