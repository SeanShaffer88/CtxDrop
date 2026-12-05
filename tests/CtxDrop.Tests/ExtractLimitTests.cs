using System.Formats.Tar;
using System.IO.Compression;

namespace CtxDrop.Tests;

/// <summary>Extraction stops before an archive can fill the drive.</summary>
public class ExtractLimitTests
{
    static MemoryStream Tar(params (string Name, int Size)[] files)
    {
        var ms = new MemoryStream();
        using (var w = new TarWriter(ms, TarEntryFormat.Pax, leaveOpen: true))
            foreach (var (name, size) in files)
                w.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(new byte[size]) });
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public async Task Tar_within_the_budget_extracts()
    {
        using var d = new TestDir();
        var dest = Path.Combine(d.Path, "out");
        await ToolHandlers.ExtractTarAsync(Tar(("a.bin", 600), ("sub/b.bin", 400)), dest, 1000, null, CancellationToken.None);
        Assert.Equal(600, new FileInfo(Path.Combine(dest, "a.bin")).Length);
        Assert.Equal(400, new FileInfo(Path.Combine(dest, "sub", "b.bin")).Length);
    }

    [Fact]
    public async Task Tar_over_the_budget_stops_before_writing_the_entry()
    {
        using var d = new TestDir();
        var dest = Path.Combine(d.Path, "out");
        var ex = await Assert.ThrowsAsync<ToolException>(() =>
            ToolHandlers.ExtractTarAsync(Tar(("a.bin", 600), ("huge.bin", 5000)), dest, 1000, null, CancellationToken.None));
        Assert.StartsWith("Not enough free space on ", ex.Message);
        Assert.True(File.Exists(Path.Combine(dest, "a.bin")));
        Assert.False(File.Exists(Path.Combine(dest, "huge.bin")));
    }

    [Fact]
    public async Task Gzip_bomb_stops_at_the_budget()
    {
        var packed = new MemoryStream();
        using (var gz = new GZipStream(packed, CompressionLevel.Optimal, leaveOpen: true)) gz.Write(new byte[4 << 20]);
        packed.Position = 0;
        Assert.True(packed.Length < 64 * 1024); // 4 MB of zeros packs into a few KB

        using var unzip = new GZipStream(packed, CompressionMode.Decompress);
        var output = new MemoryStream();
        await Assert.ThrowsAsync<ToolException>(() => ToolHandlers.CopyWithinAsync(unzip, output, 1 << 20, @"C:\x\y.bin", CancellationToken.None));
        Assert.True(output.Length <= 1 << 20);
    }

    [Fact]
    public void Budget_keeps_a_reserve_free()
    {
        using var d = new TestDir();
        var drive = new DriveInfo(Path.GetPathRoot(d.Path)!);
        long budget = OutputPlanner.ExtractBudget(d.Path);
        Assert.InRange(budget, 0, drive.AvailableFreeSpace - OutputPlanner.MinFreeBytes);
        Assert.Equal(long.MaxValue, OutputPlanner.ExtractBudget(@"\\server\share\folder"));
    }
}
