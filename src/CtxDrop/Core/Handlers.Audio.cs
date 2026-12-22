using System.ComponentModel;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace CtxDrop.Core;

internal static partial class Handlers
{
    // ── Audio ────────────────────────────────────────────────────────────────────

    internal static string SameAudioExt(InputItem i) => FfArgs.AudioExts.Contains(i.Ext) ? i.Ext : ".m4a";

    public static Task ConvertAudio(JobContext c, CancellationToken ct, string ext)
    {
        var o = c.NewOutput(ext, "_converted");
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.AudioConvert(c.Item.Path, o.TempPath), c.Progress, ct);
    }

    public static Task Normalize(JobContext c, CancellationToken ct)
    {
        var o = c.NewSuffixed("_normalized", SameAudioExt(c.Item));
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.Normalize(c.Item.Path, o.TempPath), c.Progress, ct);
    }

    public static Task TrimAudio(JobContext c, CancellationToken ct)
    {
        var (start, length) = Range(c);
        var o = c.NewSuffixed("_trim", SameAudioExt(c.Item));
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.AudioConvert(c.Item.Path, o.TempPath, start, length), c.Progress, ct, length);
    }

    /// <summary>
    /// Splits one audiobook into one file per embedded chapter, in a new folder.
    /// The chapters come from ffprobe; a file with none skips with the reason.
    /// Formats that carry over unchanged (the house audio set, plus M4B) are
    /// stream-copied; anything else re-encodes its chapter ranges with the house
    /// audio settings, the same fallback the other audio tools use.
    /// </summary>
    public static async Task SplitChapters(JobContext c, CancellationToken ct)
    {
        var ffprobe = FfmpegLocator.FindProbe(c.Settings)
            ?? throw new ToolException("'Split into chapters' needs ffprobe, which is part of FFmpeg. To install it, run: CtxDrop.exe ffmpeg install");
        var chapters = AudiobookChapters.ParseChapters(await ProbeBookAsync(ffprobe, c.Item, ct).ConfigureAwait(false), c.Item.Name);
        if (chapters.Count == 0) { c.Skip($"'{c.Item.Name}' has no chapters to split by."); return; }
        var copy = FfArgs.AudioExts.Contains(c.Item.Ext) || c.Item.Ext == ".m4b";
        var ext = copy ? c.Item.Ext : SameAudioExt(c.Item);
        var o = c.NewFolder("_chapters");
        var span = 1.0 / chapters.Count;
        for (var i = 0; i < chapters.Count; i++)
        {
            var ch = chapters[i];
            var dest = Path.Combine(o.TempPath, AudiobookChapters.FileName(ch, ext));
            double? length = ch.End > ch.Start ? ch.End - ch.Start : null;
            var offset = i * span;
            var mapped = new Progress<double>(v => c.Progress.Report(offset + v * span));
            var args = copy
                ? FfArgs.ChapterSlice(c.Item.Path, dest, ch.Start, length)
                : FfArgs.AudioConvert(c.Item.Path, dest, ch.Start, length);
            await Ffmpeg.RunAsync(c.FfmpegExe, args, mapped, ct, length).ConfigureAwait(false);
        }
        c.Message = Fmt.Plural(chapters.Count, "chapter");
    }

    public static Task SetTags(JobContext c, CancellationToken ct)
    {
        string P(string key) => c.Str(key)?.Trim() ?? "";
        var tags = new AudioTags(P("title"), P("artist"), P("album"), P("year"), P("track"), P("genre"));
        var clear = c.Bool("clear");
        if (!tags.AnySet && !clear) { c.Skip("Set at least one tag."); return Task.CompletedTask; }
        var o = c.NewSuffixed("_tagged", c.Item.Ext);
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.TagAudio(c.Item.Path, o.TempPath, tags, clear), c.Progress, ct);
    }

    public static async Task FadeAudio(JobContext c, CancellationToken ct)
    {
        var fadeIn = c.Num("fadein", 2);
        var fadeOut = c.Num("fadeout", 2);
        if (fadeIn <= 0 && fadeOut <= 0) { c.Skip("Set a fade length first."); return; }
        var duration = await ProbeDurationAsync(c, ct).ConfigureAwait(false);
        var span = FadePlan.Plan(duration, fadeIn, fadeOut);
        if (span is null)
            throw new ToolException($"CtxDrop cannot read '{c.Item.Name}' to place the fade.");
        var o = c.NewSuffixed("_faded", SameAudioExt(c.Item));
        await Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.Fade(c.Item.Path, o.TempPath, span), c.Progress, ct, duration).ConfigureAwait(false);
    }

    public static Task RemoveSilence(JobContext c, CancellationToken ct)
    {
        var o = c.NewSuffixed("_nosilence", SameAudioExt(c.Item));
        return Ffmpeg.RunAsync(c.FfmpegExe,
            FfArgs.RemoveSilence(c.Item.Path, o.TempPath, c.Str("silencemode") == "all", c.Num("threshold", -50)),
            c.Progress, ct);
    }

    public static Task DenoiseAudio(JobContext c, CancellationToken ct)
    {
        var o = c.NewSuffixed("_denoised", SameAudioExt(c.Item));
        return Ffmpeg.RunAsync(c.FfmpegExe,
            FfArgs.Denoise(c.Item.Path, o.TempPath, c.Num("strength", 12)), c.Progress, ct);
    }

    /// <summary>The clip length from the ffprobe beside FFmpeg; 0 when the probe is
    /// missing or cannot read the file. ffprobe writes its JSON to stdout.</summary>
    /// <summary>The formats whose audio stream can be copied into a part unchanged.
    /// Anything else is re-encoded through the convert route.</summary>
    static readonly string[] CueCopyExts = [".mp3", ".ogg", ".flac", ".m4a", ".m4b"];

    /// <summary>
    /// Splits one audio file into its tracks, read from the cue sheet that sits
    /// beside it (same folder, same base name). House formats are cut without
    /// re-encoding; the parts land in a folder beside the input.
    /// </summary>
    public static async Task SplitByCue(JobContext c, CancellationToken ct)
    {
        var cuePath = Path.Combine(c.Item.Dir, c.Item.Stem + ".cue");
        if (!File.Exists(cuePath))
        {
            c.Skip($"'{c.Item.Stem}.cue' is not beside '{c.Item.Name}', so there is no sheet to split by.");
            return;
        }
        var sheet = CueSheet.Parse(await File.ReadAllTextAsync(cuePath, ct).ConfigureAwait(false));
        var duration = await ProbeDurationAsync(c, ct).ConfigureAwait(false);
        var parts = CueSheet.BuildParts(sheet.Tracks, duration);
        if (parts.Count == 0)
            throw new ToolException("The tracks of the cue sheet leave no part to cut.");

        var copy = CueCopyExts.Contains(c.Item.Ext);
        var ext = copy ? c.Item.Ext : SameAudioExt(c.Item);
        var o = c.NewFolder("_tracks");
        for (var i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            var dest = Path.Combine(o.TempPath, p.FileName(ext));
            var args = copy
                ? FfArgs.CueSlice(c.Item.Path, dest, p.Start, p.Length)
                : FfArgs.AudioConvert(c.Item.Path, dest, p.Start, p.Length);
            var offset = (double)i / parts.Count;
            var mapped = new Progress<double>(v => c.Progress.Report(offset + v / parts.Count));
            await Ffmpeg.RunAsync(c.FfmpegExe, args, mapped, ct, p.Length).ConfigureAwait(false);
        }
        c.Progress.Report(1);
        c.Message = $"Split into {Fmt.Plural(parts.Count, "track")}";
    }

    /// <summary>
    /// The file's length in seconds, for the last cue part's end. ffprobe ships
    /// with FFmpeg; when it cannot be found or cannot read the file, 0 stands
    /// and the last part simply runs to the end of the file.
    /// </summary>
    static async Task<double> ProbeDurationAsync(JobContext c, CancellationToken ct)
    {
        var ffprobe = FfmpegLocator.FindProbe(c.Settings);
        if (ffprobe is null) return 0;
        var lines = new List<string>();
        var result = await ProcessRunner.RunAsync(ffprobe,
            ["-v", "quiet", "-protocol_whitelist", "file,pipe", "-print_format", "json", "-show_format", c.Item.Path],
            line => { lock (lines) lines.Add(line); }, null, null, ct, limits: Ffmpeg.MetadataProbeLimits).ConfigureAwait(false);
        if (result.ExitCode != 0) return 0;
        return AudioProbe.ParseDuration(string.Join("\n", lines));
    }

    /// <summary>
    /// Splits one audio file into parts in a folder, in order. By length, each part
    /// runs the set number of minutes; at silence, a decode pass finds the quiet
    /// stretches and the cuts land mid-silence (see <see cref="AudioSplit"/>). MP3,
    /// OGG, FLAC, M4A and M4B parts stream-copy with no re-encode; other formats
    /// re-encode each part. The message names the part count.
    /// </summary>
    public static async Task SplitAudio(JobContext c, CancellationToken ct)
    {
        List<(double Start, double Length)> spans;
        if (c.Str("splitmode") == "silence")
        {
            var lines = new List<string>();
            var result = await ProcessRunner.RunAsync(c.FfmpegExe,
                ["-hide_banner", "-nostdin", .. FfArgs.SilenceDetect(c.Item.Path, c.Num("splitdb", -50))],
                null, line => { lock (lines) lines.Add(line); }, null, ct).ConfigureAwait(false);
            if (result.ExitCode != 0) throw new ToolException(Ffmpeg.Summarize(result.StderrTail));
            var duration = 0.0;
            foreach (var line in lines)
                if (Ffmpeg.TryParseDuration(line, out var d)) { duration = d; break; }
            if (duration <= 0)
                throw new ToolException($"CtxDrop cannot read the length of '{c.Item.Name}'.");
            var silences = AudioSplit.ParseSilences(lines);
            if (silences.Count == 0) { c.Skip("No silence found to split at."); return; }
            spans = AudioSplit.SilencePlan(duration, silences);
        }
        else
        {
            var duration = await Ffmpeg.ProbeDurationAsync(c.FfmpegExe, c.Item.Path, ct).ConfigureAwait(false)
                ?? throw new ToolException($"CtxDrop cannot read the length of '{c.Item.Name}'.");
            spans = AudioSplit.LengthPlan(duration, c.Num("splitminutes", 10) * 60);
        }

        var copy = AudioSplit.StreamCopies(c.Item.Ext);
        var outExt = copy ? c.Item.Ext : SameAudioExt(c.Item);
        var o = c.NewFolder("_parts");
        for (var i = 0; i < spans.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (start, length) = spans[i];
            var part = Path.Combine(o.TempPath, $"{i + 1:00}{outExt}");
            var offset = (double)i / spans.Count;
            var mapped = new Progress<double>(v => c.Progress.Report(offset + v / spans.Count));
            var args = copy
                ? FfArgs.AudioSliceCopy(c.Item.Path, part, start, length)
                : FfArgs.AudioConvert(c.Item.Path, part, start, length);
            await Ffmpeg.RunAsync(c.FfmpegExe, args, mapped, ct, length).ConfigureAwait(false);
        }
        c.Message = Fmt.Plural(spans.Count, "part");
    }

    /// <summary>
    /// ffprobe JSON for one audio file, with its chapters and its length: the raw
    /// text the audiobook plan parses (AudiobookChapters). The collector rides the
    /// stdout callback, the stream ffprobe writes its JSON to — the same shape as
    /// ProbeFirstRealVideoAsync.
    /// </summary>
    static async Task<string> ProbeBookAsync(string ffprobe, InputItem item, CancellationToken ct)
    {
        var lines = new List<string>();
        var result = await ProcessRunner.RunAsync(ffprobe,
            ["-v", "quiet", "-protocol_whitelist", "file,pipe", "-print_format", "json", "-show_chapters", "-show_format", item.Path],
            line => { lock (lines) lines.Add(line); }, null, null, ct, limits: Ffmpeg.MetadataProbeLimits).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new ToolException($"CtxDrop cannot read '{item.Name}' as an audio file.");
        return string.Join("\n", lines);
    }

    /// <summary>
    /// Joins two or more audio files into one MP3, in the order they were dropped.
    /// The concat filter decodes every input, so mixed formats are fine.
    /// </summary>
    public static Task JoinAudio(JobContext c, CancellationToken ct)
    {
        var o = c.NewOutput(".mp3", "_joined");
        return Ffmpeg.RunAsync(c.FfmpegExe, FfArgs.JoinAudio([.. c.Items.Select(i => i.Path)], o.TempPath), c.Progress, ct);
    }

    /// <summary>
    /// Merges two or more audio files into one M4B audiobook, in the order they were
    /// dropped, with one chapter per file titled from the file's name. Every part is
    /// probed for its length first — a part with no readable length fails the run
    /// before any encoding starts, because its chapter could not be placed. The
    /// chapter block is built as FFMETADATA in a temp folder that is always cleaned up.
    /// </summary>
    public static async Task MergeAudiobook(JobContext c, CancellationToken ct)
    {
        var ffprobe = FfmpegLocator.FindProbe(c.Settings)
            ?? throw new ToolException("'Merge into audiobook' needs ffprobe, which is part of FFmpeg. To install it, run: CtxDrop.exe ffmpeg install");
        var parts = new List<(string Title, double Duration)>();
        foreach (var item in c.Items)
        {
            var duration = AudiobookChapters.ParseDuration(await ProbeBookAsync(ffprobe, item, ct).ConfigureAwait(false));
            if (duration <= 0)
                throw new ToolException($"CtxDrop cannot read the length of '{item.Name}', so it cannot find the position of its chapter.");
            parts.Add((item.Stem, duration));
        }
        var dir = Path.Combine(AppPaths.TempDir, "merge-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var metaFile = Path.Combine(dir, "chapters.txt");
            await File.WriteAllTextAsync(metaFile, AudiobookChapters.BuildMetadata(parts), ct).ConfigureAwait(false);
            var o = c.NewOutput(".m4b", "_merged");
            await Ffmpeg.RunAsync(c.FfmpegExe,
                FfArgs.MergeAudiobook([.. c.Items.Select(i => i.Path)], metaFile, o.TempPath),
                c.Progress, ct, parts.Sum(p => p.Duration)).ConfigureAwait(false);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* temp cleanup is best-effort */ }
        }
    }
}
