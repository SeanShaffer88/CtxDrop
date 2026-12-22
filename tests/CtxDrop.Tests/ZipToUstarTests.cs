using System.Buffers.Binary;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text.Json.Nodes;
using CtxDrop.Core;

namespace CtxDrop.Tests;

public sealed class ZipToUstarTests
{
    static byte[] Fixture(params (string Name, byte[] Data, int Attributes)[] members)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var m in members)
            {
                var entry = zip.CreateEntry(m.Name, CompressionLevel.Fastest);
                entry.ExternalAttributes = m.Attributes;
                entry.LastWriteTime = new DateTimeOffset(2014, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var data = entry.Open();
                data.Write(m.Data);
            }
        return stream.ToArray();
    }

    static Task<JsonObject> Run(string file) =>
        Automation.RunAsync(new("archive.zip.tar", [file], Make.NoParams, null), Make.Settings(), null, default);

    [Theory]
    [InlineData("../escape")]
    [InlineData("/absolute")]
    [InlineData("C:stream")]
    [InlineData("CON.txt")]
    [InlineData("a\\b")]
    [InlineData("a/./b")]
    [InlineData("a ")]
    public async Task Unsafe_names_are_rejected_without_output(string name)
    {
        using var d = new TestDir();
        var file = d.File("unsafe.zip", Fixture((name, [1], 0)));
        Assert.False((bool?)(await Run(file))["ok"]);
        Assert.Equal([file], Directory.GetFileSystemEntries(d.Path));
    }

    [Theory]
    [InlineData(0xA0000000)] // Unix symbolic link
    [InlineData(0x20000000)] // Unix character device
    [InlineData(0x400)] // Windows reparse point
    public async Task Special_attributes_are_rejected(uint attrs)
    {
        using var d = new TestDir();
        var file = d.File("special.zip", Fixture(("entry", [1], unchecked((int)attrs))));
        Assert.False((bool?)(await Run(file))["ok"]);
        Assert.Equal([file], Directory.GetFileSystemEntries(d.Path));
    }

    [Theory]
    [InlineData(0)] // Signature
    [InlineData(6)] // Flags
    [InlineData(8)] // Compression method
    [InlineData(14)] // CRC
    [InlineData(18)] // Compressed length
    [InlineData(22)] // Expanded length
    [InlineData(30)] // Filename
    public async Task Inconsistent_local_headers_are_rejected(int offset)
    {
        using var d = new TestDir();
        var bytes = Fixture(("entry", [1, 2], 0));
        bytes[offset] ^= 1;
        var file = d.File("header.zip", bytes);
        Assert.False((bool?)(await Run(file))["ok"]);
        Assert.Equal([file], Directory.GetFileSystemEntries(d.Path));
    }

    [Fact]
    public async Task Selection_and_cancellation_are_bounded()
    {
        using var d = new TestDir();
        var file = d.File("one.zip", Fixture(("entry", [1], 0)));
        var item = Make.Item(file, d.Path);
        var action = ActionRegistry.Create(Make.Settings()).Single(a => a.Id == "archive.zip.tar");
        Assert.Null(action.Selection!([item]));
        Assert.NotNull(action.Selection!([item, item]));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Automation.RunAsync(
            new("archive.zip.tar", [file], Make.NoParams, null), Make.Settings(), null, new CancellationToken(true)));
        Assert.Equal([file], Directory.GetFileSystemEntries(d.Path));
    }

    [Theory]
    [InlineData(6, 45)] // ZIP64 version
    [InlineData(8, 1)] // Encryption
    [InlineData(10, 99)] // Unsupported method
    [InlineData(34, 1)] // Split disk
    public async Task Unsupported_central_features_are_rejected(int field, byte value)
    {
        using var d = new TestDir();
        var bytes = Fixture(("entry", [1, 2], 0));
        int central = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(bytes.Length - 6));
        bytes[central + field] = value;
        var file = d.File("unsupported.zip", bytes);
        Assert.False((bool?)(await Run(file))["ok"]);
        Assert.Equal([file], Directory.GetFileSystemEntries(d.Path));
    }

    [Fact]
    public async Task Expansion_ratio_is_rejected_without_output()
    {
        using var d = new TestDir();
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var payload = archive.CreateEntry("entry", CompressionLevel.SmallestSize).Open();
            payload.Write(new byte[1024 * 1024]);
        }
        using (var check = new ZipArchive(new MemoryStream(stream.ToArray()), ZipArchiveMode.Read))
            Assert.True(check.Entries[0].Length > check.Entries[0].CompressedLength * 200);
        var file = d.File("ratio.zip", stream.ToArray());
        Assert.False((bool?)(await Run(file))["ok"]);
        Assert.Equal([file], Directory.GetFileSystemEntries(d.Path));
    }

    [Fact]
    public async Task Produces_ustar_and_round_trips_members_without_touching_source_or_target()
    {
        using var d = new TestDir();
        var original = Fixture(("empty/", [], 16), ("docs/readme.txt", [0x5a, 0x00, 0xef], 0), ("zero", [], 0));
        var file = d.File("example.zip", original);
        var existing = d.File("example.tar", "keep");
        var run = await Run(file);
        Assert.True((bool?)run["ok"], run.ToJsonString());
        string output = Assert.Single(run["outputs"]!.AsArray())!.GetValue<string>();
        Assert.EndsWith("example_2.tar", output);
        using (var tar = new TarReader(File.OpenRead(output)))
        {
            var dir = Assert.IsType<UstarTarEntry>(tar.GetNextEntry(copyData: true));
            Assert.Equal("empty/", dir.Name);
            Assert.Equal(TarEntryType.Directory, dir.EntryType);
            Assert.Equal(DateTimeOffset.UnixEpoch, dir.ModificationTime);
            var text = Assert.IsType<UstarTarEntry>(tar.GetNextEntry(copyData: true));
            Assert.Equal("docs/readme.txt", text.Name);
            Assert.Equal(DateTimeOffset.UnixEpoch, text.ModificationTime);
            Assert.Equal(0, text.Uid);
            Assert.Equal(0, text.Gid);
            var zero = Assert.IsType<UstarTarEntry>(tar.GetNextEntry(copyData: true));
            Assert.Equal(0, zero.Length);
            Assert.Null(tar.GetNextEntry());
        }
        var reverse = await Automation.RunAsync(new("archive.tar.zip", [output], Make.NoParams, null), Make.Settings(), null, default);
        Assert.True((bool?)reverse["ok"], reverse.ToJsonString());
        var reversed = Assert.Single(reverse["outputs"]!.AsArray())!.GetValue<string>();
        using (var zip = ZipFile.OpenRead(reversed))
        {
            Assert.Equal(["empty/", "docs/readme.txt", "zero"], zip.Entries.Select(x => x.FullName));
            using var payload = zip.GetEntry("docs/readme.txt")!.Open();
            using var copy = new MemoryStream();
            payload.CopyTo(copy);
            Assert.Equal(new byte[] { 0x5a, 0x00, 0xef }, copy.ToArray());
        }
        Assert.Equal(original, await File.ReadAllBytesAsync(file));
        Assert.Equal("keep", await File.ReadAllTextAsync(existing));
        Assert.False(Directory.Exists(Path.Combine(d.Path, "docs")));
        Assert.Empty(Directory.GetFiles(d.Path, "*.partial*"));
    }

    [Fact]
    public async Task Refuses_ordinary_invalid_or_out_of_scope_ZIPs_without_partial_outputs()
    {
        byte[][] invalid =
        [
            Fixture(("readme.txt", [], 0), ("README.txt", [], 0)),
            Fixture(("readme.txt", [], 0), ("readme.txt", [], 0)),
            Fixture(("docs", [], 0), ("docs/more.txt", [], 0)),
            Fixture(("docs/name.", [], 0)),
            Fixture(("non-ascii-\u00e9.txt", [], 0)),
            Fixture((new string('x', 101), [], 0)),
            Fixture(("folder/", [1], 16)),
            Fixture(("empty", [], 16)),
            Fixture(),
            Fixture(("good", [1, 2, 3], 0))[..^1],
        ];
        foreach (var bytes in invalid)
        {
            using var d = new TestDir();
            var file = d.File("bad.zip", bytes);
            var result = await Run(file);
            Assert.False((bool?)result["ok"], result.ToJsonString());
            Assert.Equal([file], Directory.GetFileSystemEntries(d.Path));
            Assert.Equal(bytes, File.ReadAllBytes(file));
        }
    }

    [Fact]
    public async Task A_damaged_checksum_does_not_publish_the_partial_tar()
    {
        using var d = new TestDir();
        byte[] bytes = Fixture(("plain", [1, 2, 3], 0));
        int centralOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(bytes.Length - 6));
        bytes[centralOffset + 16] ^= 1; // Simulate one damaged CRC byte, not a path or alternate entry type.
        string zip = d.File("damaged.zip", bytes);
        var result = await Run(zip);
        Assert.False((bool?)result["ok"], result.ToJsonString());
        Assert.Equal([zip], Directory.GetFileSystemEntries(d.Path));
        Assert.Equal(bytes, File.ReadAllBytes(zip));
    }

    [Fact]
    public async Task Consistent_headers_with_corrupt_stored_payload_do_not_publish_tar()
    {
        using var d = new TestDir();
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var payload = archive.CreateEntry("plain", CompressionLevel.NoCompression).Open();
            payload.Write([1, 2, 3]);
        }
        var bytes = stream.ToArray();
        int localName = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(26));
        int localExtra = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(28));
        bytes[30 + localName + localExtra] ^= 1; // Headers keep their original matching CRC and lengths.
        using (var validation = new MemoryStream(bytes))
            Assert.Equal(1, ZipToUstar.ValidateCentralDirectory(validation, ZipToUstar.InputLimit, ZipToUstar.EntryLimit, default));
        var file = d.File("payload.zip", bytes);
        Assert.False((bool?)(await Run(file))["ok"]);
        Assert.Equal([file], Directory.GetFileSystemEntries(d.Path));
        Assert.Equal(bytes, File.ReadAllBytes(file));
    }

    [Fact]
    public void Header_and_decoded_limits_can_be_checked_with_tiny_files()
    {
        using var source = new MemoryStream(Fixture(("small", [1, 2, 3, 4], 0), ("second", [0x42], 0)));
        Assert.Throws<ToolException>(() => ZipToUstar.ValidateCentralDirectory(source, source.Length - 1, 10, default));
        Assert.Throws<ToolException>(() => ZipToUstar.ValidateCentralDirectory(source, source.Length, 1, default));
        Assert.ThrowsAny<OperationCanceledException>(() =>
            ZipToUstar.ValidateCentralDirectory(source, source.Length, 10, new CancellationToken(true)));
        int count = ZipToUstar.ValidateCentralDirectory(source, source.Length, 10, default);
        Assert.Equal(2, count);
        source.Position = 0;
        using var zip = new ZipArchive(source, ZipArchiveMode.Read);
        Assert.Throws<ToolException>(() => ZipToUstar.ValidateMembers(zip, count, 4, 10, default));
        Assert.Throws<ToolException>(() => ZipToUstar.ValidateMembers(zip, count, 10, 3, default));
    }
}
