using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace CtxDrop.Core;

/// <summary>A specific FFmpeg build: fixed URL plus the SHA-256 it must match.</summary>
public sealed record FfmpegPackage(string Version, string Url, string Sha256, long Size);

/// <summary>
/// One-click FFmpeg setup: downloads a pinned build over HTTPS, refuses it unless the SHA-256
/// matches, and extracts ffmpeg.exe, ffprobe.exe (and its license) into %LocalAppData%\CtxDrop\tools,
/// where <see cref="FfmpegLocator"/> already looks.
/// </summary>
public static class FfmpegInstaller
{
    /// <summary>Gyan's "essentials" Windows build (GPL; includes x264, VP9, WebP, MP3, Opus, Vorbis).</summary>
    public static readonly FfmpegPackage Pinned = new(
        "9.1",
        "https://github.com/GyanD/codexffmpeg/releases/download/9.1/ffmpeg-9.1-essentials_build.zip",
        "b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd",
        119_467_219);

    public static string SourceDescription => "github.com/GyanD/codexffmpeg";
    public static string ExePath(string? toolsDir = null) => Path.Combine(toolsDir ?? AppPaths.ToolsDir, "ffmpeg.exe");

    static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Downloads, verifies and installs. Returns the path of the installed ffmpeg.exe.</summary>
    public static async Task<string> InstallAsync(
        FfmpegPackage pkg, IProgress<(long Done, long Total)>? progress, CancellationToken ct,
        HttpMessageHandler? handler = null, string? toolsDir = null, Func<string, bool>? validate = null)
    {
        if (!OperatingSystem.IsWindows())
            throw new ToolException("The pinned FFmpeg download is for Windows. Install FFmpeg and ffprobe with your system package manager, then set the executable path in Settings.");
        if (!pkg.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            throw new ToolException("CtxDrop does not download FFmpeg over a connection that is not secure.");

        toolsDir ??= AppPaths.ToolsDir;
        validate ??= FfmpegLocator.Validate;
        Directory.CreateDirectory(toolsDir);
        var zipPath = Path.Combine(toolsDir, $"ffmpeg-{Guid.NewGuid():N}.download");
        var exeTemp = ExePath(toolsDir) + ".partial";
        var probePath = Path.Combine(toolsDir, "ffprobe.exe");
        var probeTemp = probePath + ".partial";
        try
        {
            await DownloadVerifiedAsync(pkg, zipPath, progress, ct, handler).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            using (var zip = ZipFile.OpenRead(zipPath))
            {
                var exes = zip.Entries.Where(e => e.FullName.EndsWith("/bin/ffmpeg.exe", StringComparison.OrdinalIgnoreCase)).ToList();
                if (exes.Count != 1) throw new ToolException("The FFmpeg download does not have ffmpeg.exe in the expected location.");
                exes[0].ExtractToFile(exeTemp, overwrite: true);
                var probes = zip.Entries.Where(e => e.FullName.EndsWith("/bin/ffprobe.exe", StringComparison.OrdinalIgnoreCase)).ToList();
                if (probes.Count != 1) throw new ToolException("The FFmpeg download does not have ffprobe.exe in the expected location.");
                probes[0].ExtractToFile(probeTemp, overwrite: true);

                var license = zip.Entries.FirstOrDefault(e => e.FullName.Count(c => c == '/') == 1 &&
                    e.Name.Equals("LICENSE", StringComparison.OrdinalIgnoreCase));
                license?.ExtractToFile(Path.Combine(toolsDir, "ffmpeg-LICENSE.txt"), overwrite: true);
            }

            if (!validate(exeTemp)) throw new ToolException("The downloaded ffmpeg.exe did not run correctly.");
            var exe = ExePath(toolsDir);
            File.Move(probeTemp, probePath, overwrite: true);
            File.Move(exeTemp, exe, overwrite: true);
            await File.WriteAllTextAsync(Path.Combine(toolsDir, "ffmpeg.version"), $"{pkg.Version}\n{pkg.Url}\n{pkg.Sha256}\n", CancellationToken.None).ConfigureAwait(false);
            Log.Info($"Installed FFmpeg {pkg.Version} to {exe}");
            return exe;
        }
        finally
        {
            TryDelete(zipPath);
            TryDelete(exeTemp);
            TryDelete(probeTemp);
        }
    }

    static async Task DownloadVerifiedAsync(FfmpegPackage pkg, string path, IProgress<(long, long)>? progress,
        CancellationToken ct, HttpMessageHandler? handler)
    {
        using var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        http.Timeout = Timeout.InfiniteTimeSpan; // per-read stall timeout below instead
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CtxDrop", typeof(FfmpegInstaller).Assembly.GetName().Version?.ToString(3) ?? "0"));

        using var response = await http.GetAsync(pkg.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new ToolException($"FFmpeg download failed: HTTP {(int)response.StatusCode} {response.ReasonPhrase}.");

        long total = response.Content.Headers.ContentLength ?? pkg.Size;
        long limit = pkg.Size + pkg.Size / 10;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var src = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var dst = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
        {
            var buffer = new byte[1 << 16];
            long done = 0, lastReport = 0;
            while (true)
            {
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
                stall.CancelAfter(StallTimeout);
                int n;
                try { n = await src.ReadAsync(buffer, stall.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new ToolException("The FFmpeg download stopped. Make sure that the computer has an internet connection. Then try again.");
                }
                if (n == 0) break;
                done += n;
                if (done > limit) throw new ToolException("The FFmpeg download is larger than expected, so CtxDrop stopped it.");
                sha.AppendData(buffer, 0, n);
                await dst.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                if (done - lastReport >= 256 * 1024) { lastReport = done; progress?.Report((done, total)); }
            }
            progress?.Report((done, total));
        }

        var actual = Convert.ToHexString(sha.GetHashAndReset());
        if (!actual.Equals(pkg.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new ToolException("The checksum of the FFmpeg download is not correct, so CtxDrop deleted the download.");
    }

    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
