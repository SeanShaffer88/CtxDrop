using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CtxDrop.Core;

/// <summary>Explicit selections only. No actions, settings, destinations or network services.</summary>
internal static partial class SortPreview
{
    const int MaxFiles = 64;
    const int SampleBytes = 16 * 1024;
    static readonly UTF8Encoding StrictUtf8 = new(false, true);
    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
    };

    internal sealed record Row(string File, string Status, string? SuggestedFolder, string Evidence);
    internal sealed record Report(int Schema, bool PreviewOnly, int SampleBytes, Row[] Items);

    internal static int Run(IReadOnlyList<string> args, TextWriter stdout, CancellationToken ct)
    {
        var files = new List<string>();
        bool json = false, literal = false;
        for (int i = 1; i < args.Count; i++)
        {
            string arg = args[i];
            if (!literal && arg == "--") { literal = true; continue; }
            if (!literal && arg == "--json") { json = true; continue; }
            if ((!literal && arg.StartsWith('-')) || files.Count == MaxFiles)
                throw Usage();
            files.Add(arg);
        }
        if (files.Count == 0) throw Usage();
        if (!OperatingSystem.IsWindows())
            throw new AutomationException("unsupported_platform", "Sort preview requires a local fixed NTFS drive on Windows.", Automation.ExitFailed);
        var items = new List<Row>(files.Count);
        var unique = new HashSet<string>(StringComparer.Ordinal);
        foreach (string file in files)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (string.IsNullOrWhiteSpace(file)) throw new ArgumentException();
                // Reject UNC/device syntax and streams before asking the filesystem anything.
                string path = Path.GetFullPath(file);
                if (path.StartsWith(@"\\", StringComparison.Ordinal) ||
                    Path.GetPathRoot(path) is not { Length: 3 } root || path.AsSpan(root.Length).Contains(':'))
                {
                    items.Add(new("", "skipped", null, "local_file_required"));
                    continue;
                }
                if (!unique.Add(path)) continue;
                string name = Path.GetFileName(path);
                try
                {
                    using var source = WindowsRestoreHandle.Open(path, forRemoval: false, requireLocalContent: true);
                    int count = (int)Math.Min(source.ReadableLength, SampleBytes);
                    var bytes = new byte[count];
                    source.ReadAt(0, bytes);
                    ct.ThrowIfCancellationRequested();
                    items.Add(Classify(name, bytes, count < source.ReadableLength));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    items.Add(new(name, "skipped", null, "not_readable_as_local_regular_file"));
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
            {
                items.Add(new("", "skipped", null, "invalid_path"));
            }
        }
        if (json) stdout.WriteLine(JsonSerializer.Serialize(new Report(1, true, SampleBytes, [.. items]), Json));
        else
        {
            stdout.WriteLine("Preview only. No files moved. Suggestions are rule-based.");
            foreach (var row in items)
                stdout.WriteLine($"{JsonSerializer.Serialize(row.File)}\t{row.SuggestedFolder ?? row.Status}\t{row.Evidence}");
        }
        return Automation.ExitOk;
    }

    static Row Classify(string name, ReadOnlySpan<byte> bytes, bool truncated)
    {
        // Match header signatures, not extensions. No image/document decoder is invoked.
        if (bytes.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
            bytes.StartsWith(new byte[] { 255, 216, 255 }))
        {
            return ScreenshotLabel().IsMatch(Path.GetFileNameWithoutExtension(name))
                ? new(name, "suggested", "Screenshots", "image_signature_and_screenshot_filename")
                : new(name, "suggested", "Images", "image_signature");
        }
        if (bytes.StartsWith("%PDF-"u8))
            return new(name, "suggested", "Documents", "pdf_signature_content_not_examined");
        string sample;
        try { sample = StrictUtf8.GetString(bytes); }
        catch (DecoderFallbackException) { return new(name, "uncertain", null, "unsupported_sample"); }
        if (sample.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
            return new(name, "uncertain", null, "unsupported_sample");
        sample = sample.TrimStart('\uFEFF');
        if (truncated)
        {
            // A partial last line cannot be evidence.
            int lastNewline = sample.LastIndexOf('\n');
            sample = lastNewline < 0 ? "" : sample[..lastNewline];
        }
        bool receipt = ReceiptHeader().IsMatch(sample) && ReceiptAmount().IsMatch(sample);
        bool log = LogLine().EnumerateMatches(sample).AtLeastTwo();
        if (receipt && log) return new(name, "uncertain", null, "conflicting_text_signals");
        if (receipt) return new(name, "suggested", "Receipts", "receipt_header_and_labeled_total");
        if (log) return new(name, "suggested", "Logs", "two_timestamped_severity_lines");
        return new(name, "uncertain", null, "not_enough_evidence");
    }

    static bool AtLeastTwo(this Regex.ValueMatchEnumerator matches) => matches.MoveNext() && matches.MoveNext();
    static AutomationException Usage() =>
        new("usage", "Usage: CtxDrop.exe sort-preview [--json] [--] <1-64 local files>", Automation.ExitUsage);

    [GeneratedRegex(@"(?i)(?:^|[ _.-])(?:screenshot|screen[ _-]shot|screen[ _-]capture)(?:$|[ _.-])",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ScreenshotLabel();

    [GeneratedRegex(@"(?im)^\s*(?:sales |tax )?(?:receipt|invoice)\b",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ReceiptHeader();

    [GeneratedRegex(@"(?im)^[ \t]*(?:grand[ \t]+total|total[ \t]+due|total)[ \t]*:?[ \t]*(?:[$€£][ \t]*|(?:USD|EUR|GBP)[ \t]+)\d[\d,.]*[.,]\d{2}[ \t]*\r?$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ReceiptAmount();

    [GeneratedRegex(@"(?im)^\[?\d{4}-\d{2}-\d{2}[ T]\d{2}:\d{2}:\d{2}(?:[.,]\d+)?Z?\]?[ \t]+\[?(?:TRACE|DEBUG|INFO|WARN|WARNING|ERROR|FATAL)\b",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex LogLine();
}
