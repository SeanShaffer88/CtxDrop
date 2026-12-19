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
