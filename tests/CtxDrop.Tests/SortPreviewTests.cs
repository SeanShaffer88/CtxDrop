using System.Text.Json.Nodes;

namespace CtxDrop.Tests;

public sealed class SortPreviewTests
{
    [Fact]
    public async Task Classifies_from_explainable_evidence_without_writing_or_echoing_contents()
    {
        using var d = new TestDir();
        var receipt = d.File("misc.data", "TAX RECEIPT\nSynthetic secret line\nTotal: $19.21");
        var log = d.File("misleading.jpg", "2026-12-20T02:34:56Z INFO boot\n2026-12-20T02:34:58Z ERROR shutdown");
        var misleading = d.File("receipt.txt", "Notes about tomorrow");
        var conflict = d.File("mixed.txt", File.ReadAllText(receipt) + "\n" + File.ReadAllText(log));
        var beyondLimit = d.File("large.txt", new string('x', 16384) + "\n" + File.ReadAllText(receipt));
        var partialLine = d.File("partial.txt", "receipt\n" + new string('\n', 16384 - 8 - 11) + "Total: $1.9" + "9 extra");
        var png = d.File("Screen Capture 2026.data", "");
        File.WriteAllBytes(png, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/w9sAAAAASUVORK5CYII="));
        var pdf = d.File("fake-extension.txt", "%PDF-1.7\n");
        var invalidText = d.File("binary.log", "2026-12-20T02:34:56Z INFO boot\n\0bad\n2026-12-20T02:34:58Z ERROR shutdown");
        var paths = new[] { receipt, log, misleading, conflict, beyondLimit, partialLine, png, pdf, invalidText };
        var before = paths.Select(p => (File.ReadAllBytes(p), File.GetLastWriteTimeUtc(p))).ToArray();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        Assert.True(Cli.IsCommand(["sort-preview", receipt]));
        Assert.Equal(0, await Run(["sort-preview", "--json", "--", .. paths, receipt], stdout, stderr));
        var result = JsonNode.Parse(stdout.ToString())!;
        Assert.True(result["preview_only"]!.GetValue<bool>());
        var items = result["items"]!.AsArray();
        Assert.Equal(paths.Length, items.Count);
        Assert.Equal(new string?[] { "Receipts", "Logs", null, null, null, null, "Screenshots", "Documents", null },
            items.Select(row => (string?)row!["suggested_folder"]));
        Assert.Equal("conflicting_text_signals", (string?)items[3]!["evidence"]);
        Assert.DoesNotContain("Synthetic secret", stdout.ToString());
        Assert.DoesNotContain(d.Path, stdout.ToString());
        Assert.Empty(stderr.ToString());
        Assert.Equal(paths.Length, Directory.EnumerateFileSystemEntries(d.Path).Count());
        for (int i = 0; i < paths.Length; i++)
        {
            Assert.Equal(before[i].Item1, File.ReadAllBytes(paths[i]));
            Assert.Equal(before[i].Item2, File.GetLastWriteTimeUtc(paths[i]));
        }
    }

    [Fact]
    public async Task Truncated_utf8_uses_only_complete_lines_but_keeps_strict_validation()
    {
        const int limit = 16 * 1024;
        const string invoice = "Invoice\nTotal: $12.34\n";
        using var d = new TestDir();
        var split = d.File("split.txt", invoice + new string(' ', limit - invoice.Length - 1) + "\u20ac\n");
        Assert.Equal(0xE2, (int)File.ReadAllBytes(split)[limit - 1]);
        var invalid = d.File("invalid.txt", "");
        File.WriteAllBytes(invalid, [0xFF, 0x0A, .. System.Text.Encoding.UTF8.GetBytes(invoice + new string(' ', limit))]);
        var partial = d.File("partial-total.txt", "Invoice\n" + new string('\n', limit - 8 - "Total: $12.34".Length) + "Total: $12.34 extra");
        using var output = new StringWriter();
        Assert.Equal(0, await Run(["sort-preview", "--json", "--", split, invalid, partial], output, TextWriter.Null));
        var items = JsonNode.Parse(output.ToString())!["items"]!.AsArray();
        Assert.Equal("Receipts", (string?)items[0]!["suggested_folder"]);
        Assert.Equal("unsupported_sample", (string?)items[1]!["evidence"]);
        Assert.Null(items[2]!["suggested_folder"]);
    }

    [Fact]
    public async Task Skips_directory_missing_file_unc_alternate_stream_and_locked_file()
    {
        using var d = new TestDir();
        var locked = d.File("locked.txt", "RECEIPT\nTotal: $19.21");
        using var writer = File.Open(locked, FileMode.Open, FileAccess.Write, FileShare.None);
        using var stdout = new StringWriter();
        var files = new[] { d.Path, Path.Combine(d.Path, "missing.txt"), @"\\invalid-test-host\share\file.txt",
            locked + ":sample", locked };
        Assert.Equal(0, await Run(["sort-preview", "--json", .. files], stdout, TextWriter.Null));
        var items = JsonNode.Parse(stdout.ToString())!["items"]!.AsArray();
        Assert.Equal(files.Length, items.Count);
        Assert.All(items, i => Assert.Equal("skipped", (string?)i!["status"]));
        Assert.All(items, i => Assert.Null(i!["suggested_folder"]));
    }

    [Fact]
    public async Task Refuses_output_mutation_options_and_excessive_input_before_loading_settings()
    {
        Assert.Equal(2, await Run(["sort-preview", "--out-dir", "x", "file.txt"], TextWriter.Null, TextWriter.Null));
        Assert.Equal(2, await Run(["sort-preview", .. Enumerable.Repeat("x.txt", 65)], TextWriter.Null, TextWriter.Null));
        Assert.Equal(2, await Run(["sort-preview"], TextWriter.Null, TextWriter.Null));
    }

    static Task<int> Run(string[] args, TextWriter stdout, TextWriter stderr) =>
        Cli.RunAsync(args, stdout, stderr, () => throw new InvalidOperationException("Must not load settings."));
}
