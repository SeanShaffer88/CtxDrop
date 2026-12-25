using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;

namespace CtxDrop.Tests;

/// <summary>Exact legacy archive/CBZ registry and JobRunner receipts, with synthetic archives only.</summary>
public sealed class LegacyZipIntegrityTests
{
    static readonly byte[] Payload = "fixture-bytes"u8.ToArray();
    static readonly DateTimeOffset Stamp = new(2024, 6, 4, 12, 34, 56, TimeSpan.Zero);

    static async Task<JobResult> Run(string id, string path, TestDir d, CancellationToken ct = default,
        IProgress<double>? progress = null)
    {
        var settings = Make.Settings();
        return await new JobRunner(1).RunAsync(ActionRegistry.Create(settings).Single(a => a.Id == id),
            [Make.Item(path, d.Path)], Make.NoParams, settings, new Tools(null), progress ?? new Recorder(), ct);
    }

    static string Archive(TestDir d, bool comic, CompressionLevel compression, byte[]? payload = null, bool one = false)
    {
        string path = Path.Combine(d.Path, comic ? "pack.cbz" : "pack.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Add(string name, byte[] bytes)
        {
            var entry = zip.CreateEntry(name, compression);
            entry.LastWriteTime = Stamp;
            using var stream = entry.Open();
            stream.Write(bytes);
        }
        if (!one)
        {
            if (!comic)
            {
                Add("unicöde/", []);
                Add("unicöde/empty.txt", []);
                Add("unicöde/頁.txt", "safe"u8.ToArray());
            }
            else
            {
                Add("001.jpg", "good-page"u8.ToArray());
                Add("ComicInfo.xml", "not-a-page"u8.ToArray());
            }
        }
        Add(comic ? "002.jpg" : "tail.bin", payload ?? Payload);
        return path;
    }

    // The fixtures are small ordinary ZIPs created by the platform writer.
    // Edit only the last member's two headers; keep its compressed payload.
    static void Corrupt(string path, string kind)
    {
        byte[] bytes = File.ReadAllBytes(path);
        int end = bytes.Length - 22;
        Assert.True(bytes.AsSpan(end, 4).SequenceEqual("PK\u0005\u0006"u8));
        int central = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(end + 16)));
        int count = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(end + 10));
        for (int i = 1; i < count; i++)
        {
            Assert.True(bytes.AsSpan(central, 4).SequenceEqual("PK\u0001\u0002"u8));
            central += 46 + BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(central + 28)) +
                BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(central + 30)) +
                BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(central + 32));
        }
        Assert.True(bytes.AsSpan(central, 4).SequenceEqual("PK\u0001\u0002"u8));
        int local = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(central + 42)));
        Assert.True(bytes.AsSpan(local, 4).SequenceEqual("PK\u0003\u0004"u8));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(local + 6)) & 8);
        if (kind == "crc")
        {
            uint crc = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(central + 16)) ^ 1;
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(central + 16), crc);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(local + 14), crc);
        }
        else
        {
            uint length = checked((uint)(Payload.Length + (kind == "short" ? -2 : 2)));
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(central + 24), length);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(local + 22), length);
        }
        File.WriteAllBytes(path, bytes);
    }

    [Theory]
    [InlineData(false, "crc", CompressionLevel.NoCompression)]
    [InlineData(false, "crc", CompressionLevel.Optimal)]
    [InlineData(false, "short", CompressionLevel.NoCompression)]
    [InlineData(false, "long", CompressionLevel.NoCompression)]
    [InlineData(true, "crc", CompressionLevel.NoCompression)]
    [InlineData(true, "crc", CompressionLevel.Optimal)]
    [InlineData(true, "short", CompressionLevel.NoCompression)]
    [InlineData(true, "long", CompressionLevel.NoCompression)]
    public async Task Inconsistent_last_member_never_publishes_earlier_members(bool comic, string kind,
        CompressionLevel compression)
    {
        using var d = new TestDir();
        string path = Archive(d, comic, compression);
        Corrupt(path, kind);
        byte[] original = SHA256.HashData(File.ReadAllBytes(path));
        string occupied = Path.Combine(d.Path, comic ? "pack_pages" : "pack");
        Directory.CreateDirectory(occupied);
        string sentinel = Path.Combine(occupied, "keep.txt");
        File.WriteAllText(sentinel, "keep both");

        var result = await Run(comic ? "comic.extract" : "archive.extract", path, d);
        Assert.Equal(JobStatus.Failed, result.Status);
        Assert.Contains("CRC", result.Message);
        Assert.Empty(result.Outputs);
        Assert.Equal(original, SHA256.HashData(File.ReadAllBytes(path)));
        Assert.Equal("keep both", File.ReadAllText(sentinel));
        Assert.Equal(occupied, Assert.Single(Directory.GetDirectories(d.Path)));
        Assert.Equal(sentinel, Assert.Single(Directory.GetFiles(occupied)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Valid_members_keep_bytes_timestamp_and_existing_output(bool comic)
    {
        using var d = new TestDir();
        string path = Archive(d, comic, CompressionLevel.Optimal);
        byte[] original = SHA256.HashData(File.ReadAllBytes(path));
        string occupied = Path.Combine(d.Path, comic ? "pack_pages" : "pack");
        Directory.CreateDirectory(occupied);
        string sentinel = Path.Combine(occupied, "keep.txt");
        File.WriteAllText(sentinel, "old");
        DateTime timestamp;
        using (var zip = ZipFile.OpenRead(path))
            timestamp = zip.Entries.Last().LastWriteTime.DateTime;

        var result = await Run(comic ? "comic.extract" : "archive.extract", path, d);
        Assert.Equal(JobStatus.Done, result.Status);
        string folder = Assert.Single(result.Outputs);
        Assert.Equal(occupied + "_2", folder);
        string last = Path.Combine(folder, comic ? "002.jpg" : "tail.bin");
        Assert.Equal(Payload, File.ReadAllBytes(last));
        Assert.Equal(timestamp, File.GetLastWriteTime(last));
        Assert.Equal(original, SHA256.HashData(File.ReadAllBytes(path)));
        Assert.Equal("old", File.ReadAllText(sentinel));
        if (!comic)
        {
            Assert.Empty(File.ReadAllBytes(Path.Combine(folder, "unicöde", "empty.txt")));
            Assert.Equal("safe", File.ReadAllText(Path.Combine(folder, "unicöde", "頁.txt")));
        }
        else
        {
            Assert.Equal("good-page", File.ReadAllText(Path.Combine(folder, "001.jpg")));
            Assert.False(File.Exists(Path.Combine(folder, "ComicInfo.xml")));
        }
        Assert.Equal(2, Directory.GetDirectories(d.Path).Length);
    }

    sealed class CancelInMember(string root, long expected, CancellationTokenSource cancel) : IProgress<double>
    {
        public long SeenBytes { get; private set; }
        public void Report(double value)
        {
            if (cancel.IsCancellationRequested || value is <= 0 or >= 0.99) return;
            try
            {
                foreach (string folder in Directory.GetDirectories(root, "*.partial"))
                    foreach (string file in Directory.GetFiles(folder))
                    {
                        long length = new FileInfo(file).Length;
                        if (length > 0 && length < expected)
                        {
                            SeenBytes = length;
                            cancel.Cancel();
                            return;
                        }
                    }
            }
            catch (IOException) { } // The stage can close between a timer tick and this read.
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancel_during_single_member_removes_stage_and_preserves_source(bool comic)
    {
        using var d = new TestDir();
        byte[] payload = new byte[512 * 1024];
        new Random(5432).NextBytes(payload);
        string path = Archive(d, comic, CompressionLevel.NoCompression, payload, one: true);
        byte[] original = SHA256.HashData(File.ReadAllBytes(path));
        using var cancel = new CancellationTokenSource();
        var progress = new CancelInMember(d.Path, payload.Length, cancel);

        var result = await Run(comic ? "comic.extract" : "archive.extract", path, d, cancel.Token, progress);
        Assert.InRange(progress.SeenBytes, 1L, payload.Length - 1L);
        Assert.Equal(JobStatus.Canceled, result.Status);
        Assert.Empty(result.Outputs);
        Assert.Empty(Directory.GetDirectories(d.Path));
        Assert.Equal(original, SHA256.HashData(File.ReadAllBytes(path)));
    }

    [Fact]
    public async Task Directory_entry_with_payload_refuses_completed_folder()
    {
        using var d = new TestDir();
        string path = Path.Combine(d.Path, "pack.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using (var good = zip.CreateEntry("first.txt").Open()) good.Write("good"u8);
            using (var bad = zip.CreateEntry("not-empty/").Open()) bad.Write(Payload);
        }
        byte[] original = SHA256.HashData(File.ReadAllBytes(path));
        var result = await Run("archive.extract", path, d);
        Assert.Equal(JobStatus.Failed, result.Status);
        Assert.Contains("CRC", result.Message);
        Assert.Empty(result.Outputs);
        Assert.Empty(Directory.GetDirectories(d.Path));
        Assert.Equal(original, SHA256.HashData(File.ReadAllBytes(path)));
    }

    [Fact]
    public async Task Verified_copy_never_writes_more_than_the_claimed_size()
    {
        using var input = new MemoryStream(Payload);
        using var output = new MemoryStream();
        var crc = new Crc32();
        crc.Append(Payload);
        await Assert.ThrowsAsync<ToolException>(() => LegacyZipPayload.CopyVerifiedAsync(input, output,
            Payload.Length - 2, crc.Value, new byte[4], _ => { }, CancellationToken.None));
        Assert.Equal(Payload.Length - 2, output.Length);
    }
}
