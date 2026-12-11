using System.Globalization;
using System.Text;
using System.Text.Json;

namespace CtxDrop.Core;

/// <summary>
/// Audio and video (through ffprobe and FFmpeg) and subtitle files (.srt, .vtt). A media file gives one details chunk
/// (length, streams and safe tags), its chapters, and the cues of its text subtitle tracks, each cited by time.
/// There is no transcript: speech to text needs whisper.cpp, which CtxDrop does not use yet.
/// </summary>
public static partial class ContextObjects
{
    const int MaxSubtitleTracks = 20, MaxTagChars = 200;
    static readonly TimeSpan MediaToolStall = TimeSpan.FromMinutes(2);

    static readonly HashSet<string> SubtitleExts = new(StringComparer.OrdinalIgnoreCase) { ".srt", ".vtt" };

    // Tags that describe the work. Location, device and encoder tags are not copied.
    static readonly string[] SafeMediaTags = ["title", "artist", "album_artist", "album", "composer", "genre", "date", "track", "disc", "language"];

    static bool IsMedia(InputItem i) => i.Kind is FileKind.Audio or FileKind.Video;

    /// <summary>One chunk per cue; <paramref name="track"/> is the 1-based subtitle track of a media file, or null for a subtitle file.</summary>
    static void SubtitleCues(string text, int? track, List<ContextChunk> chunks)
    {
        foreach (var cue in Subtitles.Cues(text))
        {
            chunks.Add(new ContextChunk("cue", cue.Text, new ChunkLocation(StartMs: cue.StartMs, EndMs: cue.EndMs, Track: track)));
            if (chunks.Count > MaxChunks) return;
        }
    }

    /// <summary>What the context object uses from ffprobe JSON. Pure, so tests feed it JSON directly.</summary>
    internal sealed record MediaProbe(string Details, IReadOnlyList<ChapterInfo> Chapters, IReadOnlyList<SubStream> Subtitles, bool HasAudio);

    internal static MediaProbe ParseMediaProbe(string json, string fileName)
    {
        var chapters = AudiobookChapters.ParseChapters(json, fileName);
        var subs = SubtitleProbe.ParseStreams(json, fileName);
        var parts = new List<string>();
        bool hasAudio = false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("format", out var format))
            {
                var seconds = AudiobookChapters.ParseDuration(json);
                if (seconds > 0) parts.Add("Length: " + Clock((long)Math.Round(seconds * 1000)));
                if (Str(format, "format_name") is { } fmt) parts.Add("Container: " + fmt);
            }
            foreach (var s in root.GetProperty("streams").EnumerateArray())
            {
                var type = Str(s, "codec_type");
                var codec = Str(s, "codec_name") ?? "unknown";
                var lang = s.TryGetProperty("tags", out var st) ? TagValue(st, "language") : null;
                var langText = lang is { Length: > 0 } && lang != "und" ? $" ({lang})" : "";
                bool cover = s.TryGetProperty("disposition", out var disp) && disp.TryGetProperty("attached_pic", out var ap) && ap.ValueKind == JsonValueKind.Number && ap.GetInt32() == 1;
                switch (type)
                {
                    case "video" when cover:
                        parts.Add($"Cover image: {codec}{Size(s)}");
                        break;
                    case "video":
                        var fps = Fps(Str(s, "avg_frame_rate")) ?? Fps(Str(s, "r_frame_rate"));
                        parts.Add($"Video: {codec}{Size(s)}{(fps is { } f ? ", " + f + " fps" : "")}{langText}");
                        break;
                    case "audio":
                        hasAudio = true;
                        var rate = Str(s, "sample_rate");
                        var ch = s.TryGetProperty("channels", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : 0;
                        parts.Add($"Audio: {codec}{(rate is { } r ? ", " + r + " Hz" : "")}{(ch > 0 ? $", {ch} channel{(ch == 1 ? "" : "s")}" : "")}{langText}");
                        break;
                    case "subtitle":
                        parts.Add($"Subtitles: {codec}{langText}");
                        break;
                }
            }
            if (root.TryGetProperty("format", out var f2) && f2.TryGetProperty("tags", out var tags))
                foreach (var name in SafeMediaTags)
                    if (TagValue(tags, name) is { Length: > 0 } v)
                        parts.Add($"{char.ToUpperInvariant(name[0])}{name[1..].Replace('_', ' ')}: {(v.Length > MaxTagChars ? v[..MaxTagChars] + "…" : v)}");
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new ToolException($"CtxDrop cannot read '{fileName}' as an audio or video file.");
        }
        return new MediaProbe(string.Join(". ", parts) + (parts.Count > 0 ? "." : ""), chapters, subs, hasAudio);

        static string? Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

        static string Size(JsonElement s) =>
            s.TryGetProperty("width", out var w) && s.TryGetProperty("height", out var h) && w.ValueKind == JsonValueKind.Number && h.ValueKind == JsonValueKind.Number
                ? $", {w.GetInt32()}×{h.GetInt32()}" : "";

        static string? Fps(string? rate)
        {
            if (rate is null) return null;
            var p = rate.Split('/');
            if (p.Length != 2 || !double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
                || !double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var b) || a <= 0 || b <= 0) return null;
            return Math.Round(a / b, 3).ToString("0.###", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>A tag value; ffprobe keeps the case of the file's tag names, so the match ignores case.</summary>
    static string? TagValue(JsonElement tags, string name)
    {
        if (tags.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in tags.EnumerateObject())
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String)
                return string.Join(" ", (p.Value.GetString() ?? "").Split((char[])[' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries));
        return null;
    }

    static async Task MediaAsync(InputItem item, Settings settings, List<ContextChunk> chunks, List<string> notes, CancellationToken ct)
    {
        var ffprobe = FfmpegLocator.FindProbe(settings)
            ?? throw new ToolException("Audio and video files need ffprobe, which is part of FFmpeg. To install it, run: CtxDrop.exe ffmpeg install");
        await MediaAsync(item, ffprobe, ToolResolver.Resolve(Capability.Ffmpeg, settings), chunks, notes, ct).ConfigureAwait(false);
    }

    /// <summary>The media extractor with explicit tool paths (tests give stand-in tools here).</summary>
    internal static async Task MediaAsync(InputItem item, string ffprobe, string? ffmpeg, List<ContextChunk> chunks, List<string> notes, CancellationToken ct)
    {
        var json = await RunForTextAsync(ffprobe,
            ["-v", "quiet", "-print_format", "json", "-show_format", "-show_streams", "-show_chapters", item.Path], ct).ConfigureAwait(false)
            ?? throw new ToolException($"CtxDrop cannot read '{item.Name}' as an audio or video file.");
        var probe = ParseMediaProbe(json, item.Name);

        if (probe.Details.Length > 0) chunks.Add(new ContextChunk("details", probe.Details, new ChunkLocation()));
        foreach (var ch in probe.Chapters)
            chunks.Add(new ContextChunk("chapter", ch.Title ?? $"Chapter {ch.Number}",
                new ChunkLocation(StartMs: (long)Math.Round(ch.Start * 1000), EndMs: (long)Math.Round(ch.End * 1000))));

        foreach (var sub in probe.Subtitles.Take(MaxSubtitleTracks))
        {
            int track = sub.SubIndex + 1;
            if (SubtitleProbe.ExtForCodec(sub.Codec) is null)
            {
                notes.Add($"Subtitle track {track} ({sub.Codec}) is a picture format. CtxDrop cannot read its text.");
                continue;
            }
            if (ffmpeg is null) { notes.Add($"Subtitle track {track} needs FFmpeg, which CtxDrop cannot find."); continue; }
            var srt = await RunForTextAsync(ffmpeg,
                ["-v", "error", "-nostdin", "-i", item.Path, "-map", $"0:s:{sub.SubIndex}", "-c:s", "srt", "-f", "srt", "pipe:1"], ct).ConfigureAwait(false);
            if (srt is null) { notes.Add($"CtxDrop cannot read subtitle track {track}."); continue; }
            SubtitleCues(srt, track, chunks);
            if (chunks.Count > MaxChunks) return;
        }
        if (probe.Subtitles.Count > MaxSubtitleTracks)
            notes.Add($"Only the first {MaxSubtitleTracks} subtitle tracks are read.");
        if (probe.HasAudio)
            notes.Add("There is no transcript of the speech. A transcript needs whisper.cpp, which CtxDrop does not use yet.");
    }

    /// <summary>Runs a tool and returns what it writes to stdout, or null when it fails.</summary>
    static async Task<string?> RunForTextAsync(string exe, string[] args, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var result = await ProcessRunner.RunAsync(exe, args, line => { lock (sb) sb.Append(line).Append('\n'); }, null, MediaToolStall, ct,
            limits: new(TimeSpan.FromMinutes(10), MaxLineCharacters: 1024 * 1024)).ConfigureAwait(false);
        if (result.ExitCode != 0) return null;
        lock (sb) return sb.ToString();
    }

    /// <summary>"m:ss" or "h:mm:ss", with the milliseconds when they are not zero ("0:12.5").</summary>
    static string Clock(long ms)
    {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        var s = t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:D2}:{t.Seconds:D2}"
            : $"{t.Minutes}:{t.Seconds:D2}";
        return t.Milliseconds == 0 ? s : s + "." + t.Milliseconds.ToString("D3", CultureInfo.InvariantCulture).TrimEnd('0');
    }
}
