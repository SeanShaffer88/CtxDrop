using System.Formats.Tar;
using System.IO.Compression;
using System.Text.Json.Nodes;

namespace CtxDrop.Tests;

public sealed class TarToZipTests
{
    static Task<JsonObject> Run(string path, CancellationToken ct = default) =>
        Automation.RunAsync(new("archive.tar.zip", [path], Make.NoParams, null), Make.Settings(), null, ct);

    static byte[] Fixture(params TarEntry[] entries)
    {
        using var stream = new MemoryStream();
        using (var tar = new TarWriter(stream, TarEntryFormat.Ustar, leaveOpen: true))
            foreach (var e in entries) tar.WriteEntry(e);
        return stream.ToArray();
    }

    static UstarTarEntry FileEntry(string name, byte[]? bytes = null) =>
        new(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(bytes ?? [0xab, 0x00, 0xff]) };

    [Fact]
    public async Task Streams_files_and_empty_directories_and_preserves_existing_output()
    {
        using var d = new TestDir();
        byte[] source = Fixture(new UstarTarEntry(TarEntryType.Directory, "empty/"),
            FileEntry("nested/é.txt"), FileEntry("zero", []));
        var tarPath = d.File("bundle.tar", source);
        var old = d.File("bundle_converted.zip", "keep existing");
        var run = await Run(tarPath);
        Assert.True((bool?)run["ok"], run.ToJsonString());
        var output = Assert.Single(run["outputs"]!.AsArray())!.GetValue<string>();
        using var zip = ZipFile.OpenRead(output);
        Assert.Equal(["empty/", "nested/é.txt", "zero"], zip.Entries.Select(e => e.FullName));
        Assert.Equal(0, zip.GetEntry("empty/")!.Length);
        Assert.Equal(0, zip.GetEntry("zero")!.Length);
        var entry = zip.GetEntry("nested/é.txt")!;
        Assert.Equal(1980, entry.LastWriteTime.Year);
        await using var data = entry.Open();
        using var content = new MemoryStream();
        await data.CopyToAsync(content);
        Assert.Equal(new byte[] { 0xab, 0x00, 0xff }, content.ToArray());
        Assert.Equal(source, await File.ReadAllBytesAsync(tarPath));
        Assert.Equal("keep existing", await File.ReadAllTextAsync(old));
        Assert.False(Directory.Exists(Path.Combine(d.Path, "nested")));
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("x/../outside.txt")]
    [InlineData("/abs.txt")]
    [InlineData(@"x\ambiguous.txt")]
    [InlineData("x/ADS:text")]
    [InlineData("x/CON.txt")]
    [InlineData("x/ambiguous.")]
    [InlineData("x//ambiguous")]
    public async Task Refuses_unsafe_names_without_output(string invalid)
    {
        using var d = new TestDir();
        var input = d.File("invalid.tar", Fixture(FileEntry("valid.txt"), FileEntry(invalid)));
        Assert.False((bool?) (await Run(input))["ok"]);
        Assert.Equal([input], Directory.EnumerateFileSystemEntries(d.Path));
    }

    [Fact]
    public async Task Rejects_case_collisions_parent_conflicts_and_links()
    {
        byte[][] inputs =
        [
            Fixture(FileEntry("x.txt"), FileEntry("X.txt")),
            Fixture(FileEntry("x.txt"), FileEntry("x.txt")),
            Fixture(FileEntry("x"), FileEntry("x/y")),
            Fixture(FileEntry("x/y"), FileEntry("X/z")),
            Fixture(new UstarTarEntry(TarEntryType.SymbolicLink, "link") { LinkName = "elsewhere" }),
            Fixture(new UstarTarEntry(TarEntryType.HardLink, "link") { LinkName = "other" }),
            Fixture(new UstarTarEntry(TarEntryType.Fifo, "fifo")),
            Fixture(new PaxTarEntry(TarEntryType.RegularFile, "extended")),
        ];
        foreach (var bytes in inputs)
        {
            using var d = new TestDir();
            var input = d.File("invalid.tar", bytes);
            Assert.False((bool?) (await Run(input))["ok"]);
            Assert.Equal([input], Directory.EnumerateFileSystemEntries(d.Path));
        }
    }

    [Fact]
    public async Task Rejects_truncation_checksum_changes_and_trailing_records()
    {
        byte[] original = Fixture(FileEntry("good"));
        byte[] malformed = original.ToArray();
        malformed[0] ^= 1;
        byte[] tail = [..original, .. Fixture(FileEntry("unexpected"))];
        foreach (var bytes in new[] { original[..^512], malformed, tail })
        {
            using var d = new TestDir();
            var input = d.File("invalid.tar", bytes);
            Assert.False((bool?) (await Run(input))["ok"]);
            Assert.Equal([input], Directory.EnumerateFileSystemEntries(d.Path));
        }
    }

    [Fact]
    public async Task Tests_limit_and_cancellation_without_large_files()
    {
        using var d = new TestDir();
        byte[] bytes = Fixture(FileEntry("one"), FileEntry("two"));
        var source = d.File("limit.tar", bytes);
        using var stream = new MemoryStream(bytes);
        await Assert.ThrowsAsync<ToolException>(() => TarToZip.ValidateAsync(stream, bytes.Length - 1, 100, 10, default));
        stream.Position = 0;
        await Assert.ThrowsAsync<ToolException>(() => TarToZip.ValidateAsync(stream, bytes.Length, 5, 10, default));
        stream.Position = 0;
        await Assert.ThrowsAsync<ToolException>(() => TarToZip.ValidateAsync(stream, bytes.Length, 100, 1, default));
        stream.Position = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            TarToZip.ValidateAsync(stream, bytes.Length, 100, 10, new CancellationToken(true)));
        Assert.Equal([source], Directory.EnumerateFileSystemEntries(d.Path));
    }
}
