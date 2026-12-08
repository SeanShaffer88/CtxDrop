using System.IO.Compression;
using System.Text.Json;

namespace CtxDrop.Core;

/// <summary>
/// The checks that run before any action touches a file, and the proof applied to every output
/// before a run may call itself done. Both stop with a plain-English reason and leave the
/// originals exactly as they were: pre-flight runs before the handler, verification runs on the
/// temporary outputs before any of them is committed.
/// </summary>
public static class Preflight
{
    /// <summary>Null when the run may proceed; otherwise the reason it must not start.</summary>
    public static string? Check(DropAction action, IReadOnlyList<InputItem> items, Settings settings, Tools tools, OutputPlanner planner)
    {
        if (items.Count == 0) return "No files to run on.";

        foreach (var item in items)
        {
            if (!File.Exists(item.Path)) return $"The file no longer exists: {Path.GetFileName(item.Path)}";
            if (!item.Readable) return $"Can't read {Path.GetFileName(item.Path)} (locked or access denied).";
        }

        // The selection rule ("exactly two files") is a whole-set rule every caller must
        // honour; the per-file Accepts filter is the menu's business — a caller that hands
        // the runner a file outside it (a script, a test) gets the handler's own answer.
        var accepted = items.Where(action.Accepts).ToList();
        if (accepted.Count > 0 && action.Selection?.Invoke(accepted) is { } reason) return reason;
        if (accepted.Count == 0) accepted = items.ToList();

        foreach (var item in accepted)
        {
            if (action.NeedsFfmpeg(item) && tools.Ffmpeg is null)
                return "FFmpeg isn't installed. Run 'CtxDrop.exe deps' for the guided install.";
            if (action.NeedsOffice && tools.Office is null)
                return "LibreOffice isn't installed. Run 'CtxDrop.exe deps' for details.";
        }
        if (action.RequiredCapability is var cap && cap != Capability.None
            && (action.Descriptor?.ExeName is { } sibling
                ? ToolResolver.ResolveSibling(cap, settings, sibling)
                : ToolResolver.Resolve(cap, settings)) is null)
        {
            var dep = ToolCatalog.For(cap);
            return $"'{action.Title}' needs {dep?.DisplayName ?? cap.ToString()}, which wasn't found on this machine. " +
                   (dep?.WingetId is { } w ? $"Install it with: winget install {w} — or run 'CtxDrop.exe deps' for all tools." : "Run 'CtxDrop.exe deps' for details.");
        }

        // Room for the output: outputs land beside the inputs (or in the configured output
        // folder), and a conversion needs roughly its input's size again. Refuse up front
        // rather than halfway through a batch.
        try
        {
            var (dir, _) = planner.ResolveDir(accepted[0].Dir);
            var root = Path.GetPathRoot(Path.GetFullPath(dir));
            if (root is not null)
            {
                var free = new DriveInfo(root).AvailableFreeSpace;
                var needed = accepted.Sum(i => i.Size) + OutputPlanner.MinFreeBytes;
                if (free < needed)
                    return $"Not enough free space on {root}: this needs about {Fmt.Bytes(needed)}, only {Fmt.Bytes(free)} is free.";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return $"Can't check the output folder: {ex.Message}";
        }
        return null;
    }
}

/// <summary>
/// Proves one finished output before it is committed: it exists, it is not empty, and — for the
/// formats with a cheap reliable check — it actually opens, decodes, or parses as what it claims
/// to be. Null means proven; anything else is the plain reason it was rejected.
/// </summary>
public static class OutputVerifier
{
    static readonly HashSet<string> MediaExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".mp4", ".m4a", ".m4v", ".mkv", ".mov", ".webm", ".wav", ".flac", ".ogg", ".oga",
        ".opus", ".aac", ".avi", ".mpg", ".mpeg", ".m2ts", ".mts", ".3gp",
    };

    public static async Task<string?> VerifyAsync(OutputTarget target, Tools tools, CancellationToken ct)
    {
        if (target.IsFolder)
            return Directory.Exists(target.TempPath) && Directory.EnumerateFileSystemEntries(target.TempPath).Any()
                ? null
                : "The output folder is missing or empty.";

        var fi = new FileInfo(target.TempPath);
        if (!fi.Exists) return "The output file is missing.";
        if (fi.Length == 0) return "The output file is empty.";

        var ext = Path.GetExtension(target.FinalPath);
        try
        {
            if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase)) return VerifyPdf(target.TempPath, fi.Length);
            if (ext.Equals(".zip", StringComparison.OrdinalIgnoreCase)) return VerifyZip(target.TempPath);
            if (ext.Equals(".json", StringComparison.OrdinalIgnoreCase)) return VerifyJson(target.TempPath, fi.Length);
            if (ImageOps.TryProbeSize(target.TempPath) is not null) return null;
            if (MediaExts.Contains(ext) && tools.Ffmpeg is { } ffmpeg)
                return await VerifyMediaAsync(ffmpeg, target.TempPath, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return $"The output doesn't check out: {ex.Message}";
        }
        return null;
    }

    static string? VerifyPdf(string path, long length)
    {
        Span<byte> head = stackalloc byte[5];
        using (var fs = File.OpenRead(path)) { if (fs.Read(head) < 5) return "The PDF is truncated."; }
        if (!head.SequenceEqual("%PDF-"u8)) return "The output isn't a readable PDF (missing its header).";
        var tailLen = (int)Math.Min(2048, length);
        var tail = new byte[tailLen];
        using (var fs = File.OpenRead(path)) { fs.Seek(-tailLen, SeekOrigin.End); fs.ReadExactly(tail); }
        return System.Text.Encoding.ASCII.GetString(tail).Contains("%%EOF") ? null : "The PDF is truncated (no end marker).";
    }

    static string? VerifyZip(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        return zip.Entries.Count > 0 ? null : "The archive is empty.";
    }

    static string? VerifyJson(string path, long length)
    {
        if (length > 64L * 1024 * 1024) return null; // too big to parse here; existence stands
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return null;
    }

    /// <summary>ffmpeg must at least recognise a stream in the file. Header-only: no decode.</summary>
    static async Task<string?> VerifyMediaAsync(string ffmpeg, string path, CancellationToken ct)
    {
        var sawStream = false;
        await ProcessRunner.RunAsync(ffmpeg, ["-hide_banner", "-i", path], null,
            line => { if (line.Contains("Stream #", StringComparison.Ordinal)) sawStream = true; },
            TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
        return sawStream ? null : "The output isn't a readable media file (no stream found).";
    }
}
