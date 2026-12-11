using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CtxDrop.Core;

public static partial class ContextObjects
{
    static readonly Regex SilenceTime = new(@"silence_(?<kind>start|end):\s*(?<time>\d+(?:\.\d+)?)", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    static async Task SpeechAsync(InputItem item, Settings settings, ContextExtractionOptions options, List<ContextChunk> chunks, List<string> notes, CancellationToken ct)
    {
        var ffmpeg = ToolResolver.Resolve(Capability.Ffmpeg, settings);
        if (ffmpeg is null) { notes.Add("Speech and silence extraction need FFmpeg. Basic context is retained."); return; }
        if (options.Silence)
        {
            var lines = new List<string>();
            var result = await ProcessRunner.RunAsync(ffmpeg, ["-hide_banner", "-nostdin", "-i", item.Path, "-vn", "-af", "silencedetect=noise=-30dB:d=0.5", "-f", "null", "-"],
                null, line => { if (SilenceTime.IsMatch(line)) lock (lines) lines.Add(line); }, MediaToolStall, ct,
                limits: new(options.ToolTimeout)).ConfigureAwait(false);
            if (result.ExitCode == 0) SilenceChunks(lines, chunks);
            else notes.Add("FFmpeg could not read silence segments. Basic context is retained.");
        }
        if (!options.Speech) return;
        var whisper = settings.DependencyPaths.TryGetValue("whisper", out var configured) && File.Exists(configured) ? configured
            : ExeResolver.FromPath(OperatingSystem.IsWindows() ? "whisper-cli.exe" : "whisper-cli");
        if (whisper is null) { notes.Add("Speech extraction needs whisper.cpp. Set DependencyPaths.whisper to the local whisper-cli executable."); return; }
        var dir = Path.Combine(AppPaths.TempDir, "context-speech-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var wav = Path.Combine(dir, "audio.wav");
            var prepared = await ProcessRunner.RunAsync(ffmpeg,
                ["-v", "error", "-nostdin", "-i", item.Path, "-map", "0:a:0", "-vn", "-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", "-fs", "268435456", wav],
                null, null, MediaToolStall, ct, limits: new(options.ToolTimeout)).ConfigureAwait(false);
            if (prepared.ExitCode != 0) { notes.Add("FFmpeg could not prepare speech audio. Basic context is retained."); return; }
            if (new FileInfo(wav).Length >= 268435456) { notes.Add("Speech extraction stopped at the 256 MB prepared audio limit."); return; }
            var prefix = Path.Combine(dir, "transcript");
            var result = await ProcessRunner.RunAsync(whisper,
                ["-m", options.WhisperModel!, "-f", wav, "-oj", "-of", prefix, "-l", options.Language, "-t", "1", "-tp", "0", "-tpi", "0", "-nf"],
                null, null, MediaToolStall, ct, workingDir: dir, limits: new(options.ToolTimeout)).ConfigureAwait(false);
            var json = prefix + ".json";
            if (result.ExitCode != 0 || !File.Exists(json)) { notes.Add("whisper.cpp could not transcribe this audio. Basic context is retained."); return; }
            var text = TextOps.Decode(await TextOps.ReadFileAsync(json, ct).ConfigureAwait(false)).Text;
            TranscriptChunks(text, chunks);
            await using var model = File.OpenRead(options.WhisperModel!);
            var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(model, ct).ConfigureAwait(false));
            notes.Add($"Speech tier: whisper.cpp; model SHA-256 {hash}; language {options.Language}; one thread, temperature 0, no fallback. Model and engine versions affect output.");
        }
        finally { DeleteContextStaging(dir); }
    }

    internal static void TranscriptChunks(string json, List<ContextChunk> chunks)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
        if (!document.RootElement.TryGetProperty("transcription", out var entries) || entries.ValueKind != JsonValueKind.Array)
            throw new ToolException("whisper.cpp returned no timestamped transcription array.");
        foreach (var entry in entries.EnumerateArray())
        {
            if (chunks.Count > MaxChunks) break;
            if (!entry.TryGetProperty("offsets", out var offsets) || !offsets.TryGetProperty("from", out var start) || !offsets.TryGetProperty("to", out var end)
                || !start.TryGetInt64(out long from) || !end.TryGetInt64(out long to) || from < 0 || to < from) continue;
            var text = entry.TryGetProperty("text", out var body) && body.ValueKind == JsonValueKind.String ? body.GetString()?.Trim() : null;
            if (!string.IsNullOrWhiteSpace(text)) chunks.Add(new("transcript", text, new(StartMs: from, EndMs: to), Tier: "speech"));
        }
    }

    internal static void SilenceChunks(IEnumerable<string> lines, List<ContextChunk> chunks)
    {
        long? start = null;
        foreach (var line in lines)
            foreach (Match match in SilenceTime.Matches(line))
            {
                if (!double.TryParse(match.Groups["time"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) || !double.IsFinite(seconds) || seconds > 10_000_000) continue;
                long ms = (long)Math.Round(seconds * 1000);
                if (match.Groups["kind"].Value == "start") start = ms;
                else if (start is { } begin && ms >= begin)
                {
                    chunks.Add(new("silence", "Silence at -30 dB for at least 0.5 seconds", new(StartMs: begin, EndMs: ms), Tier: "media-analysis"));
                    start = null;
                    if (chunks.Count > MaxChunks) return;
                }
            }
    }
}
