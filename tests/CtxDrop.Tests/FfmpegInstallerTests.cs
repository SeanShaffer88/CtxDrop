using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

public class FfmpegInstallerTests
{
    sealed class FakeHandler(byte[] body, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(body) });
        }
    }

    static byte[] MakeZip(bool withExe = true, string exeBody = "fake-ffmpeg")
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string text)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open());
                w.Write(text);
            }
            Add("ffmpeg-9.1-essentials_build/LICENSE", "GPL text");
            Add("ffmpeg-9.1-essentials_build/bin/ffprobe.exe", "probe");
            if (withExe) Add("ffmpeg-9.1-essentials_build/bin/ffmpeg.exe", exeBody);
        }
        return ms.ToArray();
    }

    static FfmpegPackage PackageFor(byte[] body, string? sha = null) =>
        new("test", "https://example.invalid/ffmpeg.zip", sha ?? Convert.ToHexString(SHA256.HashData(body)), body.Length);

    [Fact]
    public async Task Installs_ffmpeg_and_ffprobe_after_hash_check()
    {
        using var dir = new TestDir();
        var zip = MakeZip();
        var reports = new List<(long, long)>();
        var exe = await FfmpegInstaller.InstallAsync(PackageFor(zip), new SyncProgress(reports), CancellationToken.None,
            new FakeHandler(zip), dir.Path, _ => true);

        Assert.Equal(Path.Combine(dir.Path, "ffmpeg.exe"), exe);
        Assert.Equal("fake-ffmpeg", File.ReadAllText(exe));
        Assert.Equal("probe", File.ReadAllText(Path.Combine(dir.Path, "ffprobe.exe")));
        Assert.True(File.Exists(Path.Combine(dir.Path, "ffmpeg-LICENSE.txt")));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.download"));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.partial"));
        Assert.Equal((long)zip.Length, reports[^1].Item1);
    }

    [Fact]
    public async Task Rejects_checksum_mismatch_and_leaves_nothing()
    {
        using var dir = new TestDir();
        var zip = MakeZip();
        var pkg = PackageFor(zip, sha: new string('0', 64));
        var ex = await Assert.ThrowsAsync<ToolException>(() =>
            FfmpegInstaller.InstallAsync(pkg, null, CancellationToken.None, new FakeHandler(zip), dir.Path, _ => true));
        Assert.Contains("checksum", ex.Message);
        Assert.Empty(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public async Task Rejects_zip_without_ffmpeg_exe()
    {
        using var dir = new TestDir();
        var zip = MakeZip(withExe: false);
        await Assert.ThrowsAsync<ToolException>(() =>
            FfmpegInstaller.InstallAsync(PackageFor(zip), null, CancellationToken.None, new FakeHandler(zip), dir.Path, _ => true));
        Assert.False(File.Exists(Path.Combine(dir.Path, "ffmpeg.exe")));
    }

    [Fact]
    public async Task Rejects_exe_that_fails_validation_and_keeps_previous()
    {
        using var dir = new TestDir();
        File.WriteAllText(Path.Combine(dir.Path, "ffmpeg.exe"), "old");
        var zip = MakeZip();
        await Assert.ThrowsAsync<ToolException>(() =>
            FfmpegInstaller.InstallAsync(PackageFor(zip), null, CancellationToken.None, new FakeHandler(zip), dir.Path, _ => false));
        Assert.Equal("old", File.ReadAllText(Path.Combine(dir.Path, "ffmpeg.exe")));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.partial"));
    }

    [Fact]
    public async Task Stops_when_body_is_much_larger_than_pinned_size()
    {
        using var dir = new TestDir();
        var zip = MakeZip();
        var pkg = PackageFor(zip) with { Size = zip.Length / 2 };
        var ex = await Assert.ThrowsAsync<ToolException>(() =>
            FfmpegInstaller.InstallAsync(pkg, null, CancellationToken.None, new FakeHandler(zip), dir.Path, _ => true));
        Assert.Contains("larger", ex.Message);
        Assert.Empty(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public async Task Reports_http_errors()
    {
        using var dir = new TestDir();
        var zip = MakeZip();
        var ex = await Assert.ThrowsAsync<ToolException>(() =>
            FfmpegInstaller.InstallAsync(PackageFor(zip), null, CancellationToken.None,
                new FakeHandler([], HttpStatusCode.NotFound), dir.Path, _ => true));
        Assert.Contains("404", ex.Message);
    }

    [Fact]
    public async Task Refuses_plain_http()
    {
        using var dir = new TestDir();
        var handler = new FakeHandler(MakeZip());
        var pkg = new FfmpegPackage("x", "http://example.invalid/f.zip", new string('0', 64), 10);
        await Assert.ThrowsAsync<ToolException>(() =>
            FfmpegInstaller.InstallAsync(pkg, null, CancellationToken.None, handler, dir.Path, _ => true));
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Cancellation_cleans_up()
    {
        using var dir = new TestDir();
        var zip = MakeZip();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            FfmpegInstaller.InstallAsync(PackageFor(zip), null, cts.Token, new FakeHandler(zip), dir.Path, _ => true));
        Assert.Empty(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void Pinned_package_is_https_with_full_sha256()
    {
        var p = FfmpegInstaller.Pinned;
        Assert.StartsWith("https://github.com/GyanD/codexffmpeg/releases/download/", p.Url);
        Assert.Matches("^[0-9a-f]{64}$", p.Sha256);
        Assert.True(p.Size > 50_000_000);
    }

    sealed class SyncProgress(List<(long, long)> sink) : IProgress<(long Done, long Total)>
    {
        public void Report((long Done, long Total) value) => sink.Add(value);
    }
}
