using System.ComponentModel;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace CtxDrop.Core;

internal static partial class Handlers
{
    // ── Text and data ────────────────────────────────────────────────────────────

    static readonly UTF8Encoding Utf8NoBom = new(false);

    static async Task<string> ReadText(JobContext c, CancellationToken ct) =>
        TextOps.Decode(await TextOps.ReadFileAsync(c.Item.Path, ct).ConfigureAwait(false)).Text;

    static Task WriteText(OutputTarget o, string text, CancellationToken ct) => File.WriteAllTextAsync(o.TempPath, text, Utf8NoBom, ct);

    public static async Task SrtToVtt(JobContext c, CancellationToken ct)
    {
        var vtt = Subtitles.SrtToVtt(await ReadText(c, ct).ConfigureAwait(false));
        await WriteText(c.NewOutput(".vtt", "_converted"), vtt, ct).ConfigureAwait(false);
    }

    public static async Task VttToSrt(JobContext c, CancellationToken ct)
    {
        var srt = Subtitles.VttToSrt(await ReadText(c, ct).ConfigureAwait(false));
        await WriteText(c.NewOutput(".srt", "_converted"), srt, ct).ConfigureAwait(false);
    }

    /// <summary>One .m3u8 that lists the dropped media files in drop order.</summary>
    public static async Task BuildPlaylist(JobContext c, CancellationToken ct)
    {
        var text = Playlist.Build(c.Items.Select(i => i.Path).ToList());
        var o = c.NewOutputIn(c.Item.BaseDir, BatchStem(c) + "_playlist", ".m3u8");
        await WriteText(o, text, ct).ConfigureAwait(false);
        c.Message = Fmt.Plural(c.Items.Count, "file");
        c.ReportBatchProgress(c.Items.Count);
    }

    /// <summary>Copies every file a playlist names into one folder; missing names and web links are reported, never fetched.</summary>
    public static async Task CopyPlaylist(JobContext c, CancellationToken ct)
    {
        var plan = Playlist.Plan(c.Item.Dir, Playlist.ParseEntries(await ReadText(c, ct).ConfigureAwait(false)));
        if (plan.Found.Count == 0) { c.Skip("No files from this playlist are on this machine."); return; }
        var o = c.NewFolder("_playlist-files");
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < plan.Found.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var src = plan.Found[i];
            File.Copy(src, Path.Combine(o.TempPath, FreeName(used, Path.GetFileName(src))), overwrite: false);
            c.Progress.Report(Math.Min(0.99, (double)(i + 1) / plan.Found.Count));
        }
        var parts = new List<string> { $"Copied {Fmt.Plural(plan.Found.Count, "file")}" };
        if (plan.Missing.Count > 0)
            parts.Add("not found: " + string.Join(", ", plan.Missing.Take(5)) + (plan.Missing.Count > 5 ? $", and {plan.Missing.Count - 5} more" : ""));
        if (plan.UrlCount > 0)
            parts.Add($"{Fmt.Plural(plan.UrlCount, "web link")} skipped");
        c.Message = string.Join("; ", parts);
    }

    /// <summary>A name not yet used in the copy folder; repeats gain _2, _3, … like planner outputs.</summary>
    static string FreeName(HashSet<string> used, string name)
    {
        if (used.Add(name)) return name;
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        for (int n = 2; ; n++)
        {
            var candidate = $"{stem}_{n}{ext}";
            if (used.Add(candidate)) return candidate;
        }
    }

    public static async Task Json(JobContext c, CancellationToken ct, bool minify)
    {
        var text = await ReadText(c, ct).ConfigureAwait(false);
        var result = minify ? DataOps.Minify(text) : DataOps.Pretty(text);
        await WriteText(c.NewSuffixed(minify ? ".min" : "_pretty", c.Item.Ext), result, ct).ConfigureAwait(false);
    }

    /// <summary>The file as a context object (ctxdrop.context/1), written as JSON or as Markdown with citations.</summary>
    public static async Task ExtractContext(JobContext c, CancellationToken ct, bool markdown)
    {
        var o = await ContextObjects.ExtractAsync(c.Item, c.Settings, ct).ConfigureAwait(false);
        var text = markdown ? ContextObjects.ToMarkdown(o) : ContextObjects.ToJson(o).ToJsonString(Automation.Json) + "\n";
        await WriteText(c.NewSuffixed("_context", markdown ? ".md" : ".json"), text, ct).ConfigureAwait(false);
        c.Message = Fmt.Plural(o.Chunks.Count, "part") + (o.Truncated ? " (cut short)" : "");
    }

    public static async Task CsvToJson(JobContext c, CancellationToken ct)
    {
        var json = DataOps.CsvToJson(await ReadText(c, ct).ConfigureAwait(false));
        await WriteText(c.NewOutput(".json", "_converted"), json, ct).ConfigureAwait(false);
    }

    public static async Task JsonToCsv(JobContext c, CancellationToken ct)
    {
        var csv = DataOps.JsonToCsv(await ReadText(c, ct).ConfigureAwait(false));
        await WriteText(c.NewOutput(".csv", "_converted"), csv, ct).ConfigureAwait(false);
    }

    public static async Task ToUtf8(JobContext c, CancellationToken ct)
    {
        if (TextStream.IsLarge(c.Item.Path))
        {
            var (_, enc) = TextStream.DetectEncoding(c.Item.Path);
            if (enc == "UTF-8") { c.Skip("Already UTF-8"); return; }
            await TextStream.TranscodeToUtf8Async(c.Item.Path, c.NewSuffixed("_utf8", c.Item.Ext).TempPath, ct).ConfigureAwait(false);
            c.Message = $"Was {enc}";
            return;
        }
        var (text, enc2) = TextOps.Decode(await TextOps.ReadFileAsync(c.Item.Path, ct).ConfigureAwait(false));
        if (enc2 == "UTF-8") { c.Skip("Already UTF-8"); return; }
        await WriteText(c.NewSuffixed("_utf8", c.Item.Ext), text, ct).ConfigureAwait(false);
        c.Message = $"Was {enc2}";
    }

    public static async Task LineEndings(JobContext c, CancellationToken ct, string newline, string suffix)
    {
        var want = newline == "\n" ? "LF" : "CRLF";
        if (TextStream.IsLarge(c.Item.Path))
        {
            var now = await TextStream.DescribeAsync(c.Item.Path, ct).ConfigureAwait(false);
            if (now == want || now == "none") { c.Skip($"Already {want}"); return; }
            await TextStream.ConvertLineEndingsAsync(c.Item.Path, c.NewSuffixed(suffix, c.Item.Ext).TempPath, newline, ct).ConfigureAwait(false);
            return;
        }
        var bytes = await TextOps.ReadFileAsync(c.Item.Path, ct).ConfigureAwait(false);
        var (text, enc) = TextOps.Decode(bytes);
        if (TextOps.Describe(text) is var now2 && (now2 == want || now2 == "none")) { c.Skip($"Already {want}"); return; }
        // Keep the original encoding when it's Unicode; legacy code pages become UTF-8.
        Encoding outEnc = enc switch
        {
            "UTF-8 with BOM" => new UTF8Encoding(true),
            "UTF-16 LE" => new UnicodeEncoding(false, true),
            "UTF-16 BE" => new UnicodeEncoding(true, true),
            _ => Utf8NoBom,
        };
        var o = c.NewSuffixed(suffix, c.Item.Ext);
        await File.WriteAllTextAsync(o.TempPath, TextOps.LineEndings(text, newline), outEnc, ct).ConfigureAwait(false);
    }
}
