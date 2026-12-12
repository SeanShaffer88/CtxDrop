using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace CtxDrop.Core;

public static partial class ContextObjects
{
    static readonly Regex FrameTime = new(@"\bpts_time:(?<time>\d+(?:\.\d+)?)", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    internal static int FrameAxis(int maximumFrames) => Math.Min(1600, (int)Math.Sqrt(20_000_000.0 / maximumFrames));

    static async Task VideoFramesAsync(InputItem item, Settings settings, ContextExtractionOptions options, List<ContextChunk> chunks, List<string> notes, CancellationToken ct)
    {
        var ffmpeg = ToolResolver.Resolve(Capability.Ffmpeg, settings);
        if (ffmpeg is null) { notes.Add("Key frames need FFmpeg. Basic context is retained."); return; }
        var dir = Path.Combine(AppPaths.TempDir, "context-frames-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var times = new List<long>();
            var threshold = options.SceneThreshold.ToString("0.###", CultureInfo.InvariantCulture);
            int axis = FrameAxis(options.MaxFrames);
            var filter = $"select='eq(n,0)+gt(scene,{threshold})',showinfo,scale=w='min({axis},iw)':h='min({axis},ih)':force_original_aspect_ratio=decrease:force_divisible_by=2";
            var result = await ProcessRunner.RunAsync(ffmpeg,
                ["-hide_banner", "-nostdin", "-protocol_whitelist", "file,pipe", "-i", item.Path, "-an", "-vf", filter, "-fps_mode", "vfr", "-frames:v", options.MaxFrames.ToString(CultureInfo.InvariantCulture), Path.Combine(dir, "frame-%03d.png")],
                null, line =>
                {
                    if (FrameTime.Match(line) is { Success: true } match && double.TryParse(match.Groups["time"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
                        && double.IsFinite(seconds) && seconds >= 0 && seconds < 10_000_000)
                        lock (times) { if (times.Count < options.MaxFrames) times.Add((long)Math.Round(seconds * 1000)); }
                }, MediaToolStall, ct, limits: new(options.ToolTimeout)).ConfigureAwait(false);
            if (result.ExitCode != 0) { notes.Add("FFmpeg could not extract key frames. Basic context is retained."); return; }
            var frames = Directory.GetFiles(dir, "frame-*.png").Order(StringComparer.Ordinal).Take(options.MaxFrames).ToArray();
            if (frames.Sum(f => new FileInfo(f).Length) > 32L * 1024 * 1024)
                throw new ToolException("Key frames exceeded the 32 MB context image limit.");
            var tesseract = options.FrameOcr ? ToolResolver.Resolve(Capability.Tesseract, settings) : null;
            for (int i = 0; i < frames.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                if (i >= times.Count) { notes.Add("A key frame had no verified timestamp and was skipped."); continue; }
                long time = times[i];
                await using var input = File.OpenRead(frames[i]);
                var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(input, ct).ConfigureAwait(false));
                chunks.Add(new("frame", $"Scene key frame {i + 1}, PNG SHA-256 {hash}", new(StartMs: time, EndMs: time), Tier: "video-frames"));
                if (tesseract is null) continue;
                var text = await TesseractTsvAsync(tesseract, frames[i], ct).ConfigureAwait(false);
                foreach (var paragraph in OcrParagraphs(text, null, withBoxes: true))
                    chunks.Add(paragraph with { Loc = paragraph.Loc with { StartMs = time, EndMs = time }, Tier = "frame-ocr" });
            }
            notes.Add($"Key frames use FFmpeg scene threshold {threshold}, a maximum of {options.MaxFrames} frames, and a maximum size of {axis} by {axis} pixels within a 20 million pixel budget. Frame image files are temporary; frame hashes identify the decoded images.");
            if (options.FrameOcr && tesseract is null) notes.Add("Frame OCR needs Tesseract. Key frame timestamps are retained.");
        }
        finally { DeleteContextStaging(dir); }
    }
}
