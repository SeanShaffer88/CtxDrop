using System.Security.Cryptography;

namespace CtxDrop.Core;

/// <summary>The canonical explicit local whisper.cpp operation used by context and subtitle actions.</summary>
internal static class LocalWhisper
{
    internal static async Task<string> RunAsync(string source, string model, string language, string format, string destination, Settings settings, TimeSpan timeout, CancellationToken ct)
    {
        if (!Path.IsPathFullyQualified(model) || !File.Exists(model) || new FileInfo(model).Length is < 1 or > 4L * 1024 * 1024 * 1024)
            throw new ToolException("Select an existing absolute whisper.cpp model file of at most 4 GiB.");
        if (format is not ("json" or "srt" or "vtt") || language.Length is < 2 or > 10 || language.Any(c => !char.IsAsciiLetter(c) && c != '-'))
            throw new ToolException("The local speech format or language is invalid.");
        var whisper = ToolResolver.Resolve(Capability.Whisper, settings) ?? throw new ToolException("Speech extraction needs whisper.cpp. Set DependencyPaths.whisper to its local whisper-cli executable.");
        var ffmpeg = ToolResolver.Resolve(Capability.Ffmpeg, settings) ?? throw new ToolException("Speech extraction needs FFmpeg.");
        if (!Path.IsPathFullyQualified(whisper) || !Path.IsPathFullyQualified(ffmpeg)) throw new ToolException("Configure absolute local whisper.cpp and FFmpeg executable paths.");
        var directory = Path.Combine(AppPaths.TempDir, "whisper-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        try
        {
            string frozenModel = Path.Combine(directory, "model.bin");
            await ContextObjects.CopyBoundedAsync(model, frozenModel, 4L * 1024 * 1024 * 1024, ct);
            string before = await Hash(frozenModel, ct);
            var wav = Path.Combine(directory, "audio.wav"); var prefix = Path.Combine(directory, "transcript");
            var prepared = await ProcessRunner.RunAsync(ffmpeg,
                ["-v", "error", "-nostdin", "-protocol_whitelist", "file,pipe", "-i", source, "-map", "0:a:0", "-vn", "-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", "-fs", "268435456", wav],
                null, null, TimeSpan.FromMinutes(2), ct, limits: new(timeout)).ConfigureAwait(false);
            if (prepared.ExitCode != 0 || !File.Exists(wav) || new FileInfo(wav).Length >= 268435456)
                throw new ToolException("FFmpeg could not prepare speech audio within the 256 MiB limit.");
            var flag = format switch { "srt" => "-osrt", "vtt" => "-ovtt", _ => "-oj" };
            var result = await ProcessRunner.RunAsync(whisper,
                ["-m", frozenModel, "-f", wav, flag, "-of", prefix, "-l", language, "-t", "1", "-tp", "0", "-tpi", "0", "-nf"],
                null, null, TimeSpan.FromMinutes(2), ct, workingDir: directory, limits: new(timeout)).ConfigureAwait(false);
            var output = prefix + "." + format;
            if (result.ExitCode != 0 || !File.Exists(output) || new FileInfo(output).Length is < 1 or > 16L * 1024 * 1024)
                throw new ToolException("whisper.cpp did not produce a transcript within the output limit.");
            if (before != await Hash(frozenModel, ct)) throw new ToolException("The speech model changed during the operation. No transcript was committed.");
            await ContextObjects.CopyBoundedAsync(output, destination, 16L * 1024 * 1024, ct).ConfigureAwait(false);
            return before;
        }
        finally { ContextObjects.DeleteContextStaging(directory); }
    }

    static async Task<string> Hash(string path, CancellationToken ct)
    { await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true); return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct)); }
}
