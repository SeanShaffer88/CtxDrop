using System.Security.Cryptography;
using System.Text;

namespace CtxDrop.Core;

/// <summary>The canonical explicit local whisper.cpp operation used by context, subtitle, and plain transcript actions.</summary>
internal static class LocalWhisper
{
    internal const string TranscriptActionId = "media.speech.transcript";
    const long MaxTranscriptSource = 256L * 1024 * 1024;
    const long MaxModelBytes = 4L * 1024 * 1024 * 1024;
    const long MaxTranscriptBytes = 16L * 1024 * 1024;

    // Never send a playlist or auto-detected demuxer to FFmpeg for this action.
    static readonly IReadOnlyDictionary<string, string> TranscriptDemuxers = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [".wav"] = "wav", [".mp3"] = "mp3", [".flac"] = "flac",
        [".ogg"] = "ogg", [".oga"] = "ogg", [".opus"] = "ogg",
        [".mp4"] = "mov", [".m4a"] = "mov", [".mov"] = "mov",
        [".mkv"] = "matroska", [".webm"] = "matroska",
    };
    internal static string[] TranscriptInputExtensions() => [.. TranscriptDemuxers.Keys.Order(StringComparer.Ordinal)];
    internal static string? TranscriptDemuxer(string extension) => TranscriptDemuxers.GetValueOrDefault(extension);
    internal static bool AcceptsTranscript(InputItem item) => OperatingSystem.IsWindows() &&
        item.Root is null && item.Readable && !item.CloudOnly && item.Size is > 0 and <= MaxTranscriptSource &&
        item.Kind is FileKind.Audio or FileKind.Video && TranscriptDemuxer(item.Ext) is not null;

    internal static (List<InputItem>, List<string>, bool) PrepareTranscriptInputs(IReadOnlyList<string> paths, CancellationToken ct)
    {
        if (paths.Count > 32) throw new ToolException("Select at most 32 individual audio or video files.");
        var items = new List<InputItem>();
        var seen = new HashSet<string>(PathIdentity.Comparer);
        foreach (string raw in paths)
        {
            ct.ThrowIfCancellationRequested();
            string path;
            try { path = Path.GetFullPath(raw.Trim().Trim('"')); }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { continue; }
            if (!seen.Add(path)) continue;
            string extension = Path.GetExtension(path).ToLowerInvariant();
            long size = 0;
            if (TranscriptDemuxer(extension) is not null)
            {
                try { using var pin = OpenLocal(path, "source media file", MaxTranscriptSource); size = pin.ReadableLength; }
                catch (ToolException) { }
            }
            items.Add(new InputItem { Path = path, BaseDir = Path.GetDirectoryName(path) ?? "", Size = size,
                Readable = size > 0, Kind = size == 0 ? FileKind.Other :
                    extension is ".mp4" or ".mov" or ".mkv" or ".webm" ? FileKind.Video : FileKind.Audio });
        }
        return (items, [], false);
    }

    internal static void ValidateTranscriptOptions(string model, string language, Settings settings)
    {
        ValidateLanguage(language);
        _ = ToolResolver.Resolve(Capability.Whisper, settings) ?? throw new ToolException("Speech extraction needs whisper.cpp. Set DependencyPaths.whisper to its local whisper-cli executable.");
        using var pin = OpenLocal(model, "whisper.cpp model file", MaxModelBytes);
    }

    static WindowsRestoreHandle OpenEngine(string path)
    {
        try { return WindowsRestoreHandle.Open(path, forRemoval: false, requireLocalContent: true); }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        { throw new ToolException("Configure FFmpeg and whisper.cpp as ordinary local executable files on a fixed NTFS drive."); }
    }
    static WindowsRestoreHandle OpenLocal(string path, string description, long maxBytes)
    {
        WindowsRestoreHandle? pin = null;
        try
        {
            if (!Path.IsPathFullyQualified(path) || MutationPathPolicy.System.Check(path) is not null)
                throw new IOException("The path is not a regular local file.");
            pin = WindowsRestoreHandle.Open(path, forRemoval: false, requireLocalContent: true);
            if (pin.ReadableLength is < 1 || pin.ReadableLength > maxBytes)
                throw new IOException("The input file is outside the size limit.");
            return pin;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            pin?.Dispose();
            throw new ToolException($"Select a readable local {description} on a fixed NTFS drive, at most {maxBytes / (1024 * 1024)} MiB. Links and online-only files are not supported.");
        }
    }

    static void ValidateLanguage(string language)
    {
        if (language.Length is < 2 or > 10 || language.Any(c => !char.IsAsciiLetter(c) && c != '-'))
            throw new ToolException("The local speech language is invalid.");
    }

    internal static async Task<string> RunAsync(string source, string model, string language, string format, string destination, Settings settings, TimeSpan timeout, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (format is not ("json" or "srt" or "vtt" or "txt"))
            throw new ToolException("The local speech format is invalid.");
        ValidateLanguage(language);
        bool plain = format == "txt";
        string? demuxer = plain ? TranscriptDemuxer(Path.GetExtension(source).ToLowerInvariant()) ??
            throw new ToolException("Choose a supported local audio or video file.") : null;
        using var sourcePin = plain ? OpenLocal(source, "source media file", MaxTranscriptSource) : null;
        using var modelPin = plain ? OpenLocal(model, "whisper.cpp model file", MaxModelBytes) : null;
        if (!plain && (!Path.IsPathFullyQualified(model) || !File.Exists(model) || new FileInfo(model).Length is < 1 or > MaxModelBytes))
            throw new ToolException("Select an existing absolute whisper.cpp model file of at most 4 GiB.");
        var whisper = ToolResolver.Resolve(Capability.Whisper, settings) ?? throw new ToolException("Speech extraction needs whisper.cpp. Set DependencyPaths.whisper to its local whisper-cli executable.");
        var ffmpeg = ToolResolver.Resolve(Capability.Ffmpeg, settings) ?? throw new ToolException("Speech extraction needs FFmpeg.");
        if (!Path.IsPathFullyQualified(whisper) || !Path.IsPathFullyQualified(ffmpeg)) throw new ToolException("Configure absolute local whisper.cpp and FFmpeg executable paths.");
        using var whisperPin = plain ? OpenEngine(whisper) : null;
        using var ffmpegPin = plain ? OpenEngine(ffmpeg) : null;
        string temp = AppPaths.TempDir;
        if (plain)
        {
            if (MutationPathPolicy.System.Check(temp) is not null || Path.GetPathRoot(temp) is not { Length: 3 } root)
                throw new ToolException("Use a regular local CtxDrop temporary folder for a speech transcript.");
            var drive = new DriveInfo(root);
            if (drive.DriveType != DriveType.Fixed || !drive.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase))
                throw new ToolException("Use a fixed local NTFS drive for the CtxDrop temporary folder.");
        }
        var directory = Path.Combine(temp, "whisper-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        try
        {
            string frozenModel = Path.Combine(directory, "model.bin");
            await ContextObjects.CopyBoundedAsync(model, frozenModel, MaxModelBytes, ct);
            string before = await Hash(frozenModel, ct);
            var wav = Path.Combine(directory, "audio.wav"); var prefix = Path.Combine(directory, "transcript");
            string[] inputOptions = demuxer switch
            {
                "mov" => ["-f", "mov", "-enable_drefs", "0", "-use_absolute_path", "0"],
                not null => ["-f", demuxer],
                _ => [],
            };
            var prepared = await ProcessRunner.RunAsync(ffmpeg,
                ["-v", "error", "-nostdin", "-protocol_whitelist", "file,pipe", .. inputOptions, "-i", source, "-map", "0:a:0", "-vn", "-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", "-fs", "268435456", wav],
                null, null, TimeSpan.FromMinutes(2), ct, limits: new(timeout)).ConfigureAwait(false);
            if (prepared.ExitCode != 0 || !File.Exists(wav) || new FileInfo(wav).Length >= 268435456)
                throw new ToolException("FFmpeg could not prepare speech audio within the 256 MiB limit.");
            var flag = format switch { "srt" => "-osrt", "vtt" => "-ovtt", "txt" => "-otxt", _ => "-oj" };
            var result = await ProcessRunner.RunAsync(whisper,
                ["-m", frozenModel, "-f", wav, flag, "-of", prefix, "-l", language, "-t", "1", "-tp", "0", "-tpi", "0", "-nf"],
                null, null, TimeSpan.FromMinutes(2), ct, workingDir: directory, limits: new(timeout)).ConfigureAwait(false);
            var output = prefix + "." + format;
            if (result.ExitCode != 0 || !File.Exists(output) || new FileInfo(output).Length is < 1 or > MaxTranscriptBytes)
                throw new ToolException("whisper.cpp did not produce a transcript within the output limit.");
            if (before != await Hash(frozenModel, ct)) throw new ToolException("The speech model changed during the operation. No transcript was committed.");
            if (plain)
                await SavePlainTextAsync(output, destination, ct).ConfigureAwait(false);
            else
                await ContextObjects.CopyBoundedAsync(output, destination, MaxTranscriptBytes, ct).ConfigureAwait(false);
            return before;
        }
        finally { ContextObjects.DeleteContextStaging(directory); }
    }

    internal static async Task SavePlainTextAsync(string output, string destination, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await using var input = new FileStream(output, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
        if (input.Length is < 1 or > MaxTranscriptBytes)
            throw new ToolException("Whisper returned an empty or oversized text transcript.");
        var bytes = new byte[(int)input.Length];
        await input.ReadExactlyAsync(bytes, ct).ConfigureAwait(false);
        var utf8 = new UTF8Encoding(false, true);
        string text;
        try { text = utf8.GetString(bytes); }
        catch (DecoderFallbackException) { throw new ToolException("Whisper did not return valid UTF-8 text."); }
        if (text.StartsWith('\uFEFF')) text = text[1..];
        if (string.IsNullOrWhiteSpace(text) || text.Any(ch => char.IsControl(ch) && ch is not ('\t' or '\n' or '\r')))
            throw new ToolException("Whisper did not return usable plain text.");
        await using var saved = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
        await saved.WriteAsync(utf8.GetBytes(text), ct).ConfigureAwait(false);
    }
    static async Task<string> Hash(string path, CancellationToken ct)
    { await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true); return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct)); }
}
