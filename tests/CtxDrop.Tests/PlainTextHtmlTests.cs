using System.Net;
using System.Text;

namespace CtxDrop.Tests;

public sealed class PlainTextHtmlTests
{
    static Task<System.Text.Json.Nodes.JsonObject> Run(string path, CancellationToken ct = default) =>
        Automation.RunAsync(new("text.txt.html", [path], new Dictionary<string, string>(), null),
            new Settings(), null, ct);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Converts_text_as_literal_utf8_and_keeps_source(bool utf16)
    {
        using var dir = new TestDir();
        const string text = "\r\n  <b>not bold</b> & 'quotes' \u00e9 \ud83d\ude80\r\n\tNext line\r";
        Encoding enc = utf16 ? new UnicodeEncoding(true, true, true) : new UTF8Encoding(false, true);
        byte[] source = [.. enc.GetPreamble(), .. enc.GetBytes(text)];
        var input = dir.File("Notes.TXT", source);
        var oldOutput = dir.File("Notes.html", "keep me"u8.ToArray());
        var result = await Run(input);
        Assert.True(result["ok"]!.GetValue<bool>());
        var output = Assert.Single(result["outputs"]!.AsArray())!.GetValue<string>();
        Assert.NotEqual(oldOutput, output, StringComparer.OrdinalIgnoreCase);
        byte[] bytes = await File.ReadAllBytesAsync(output);
        Assert.False(bytes.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf }));
        string html = new UTF8Encoding(false, true).GetString(bytes);
        Assert.StartsWith("<!doctype html>", html);
        Assert.Contains("default-src 'none'", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>not bold</b>", html, StringComparison.Ordinal);
        const string start = "<pre dir=\"auto\">\n";
        int at = html.IndexOf(start, StringComparison.Ordinal);
        Assert.True(at >= 0);
        int end = html.IndexOf("</pre>", at, StringComparison.Ordinal);
        Assert.Equal(text.Replace("\r\n", "\n").Replace('\r', '\n'),
            WebUtility.HtmlDecode(html[(at + start.Length)..end]));
        Assert.Equal("keep me", await File.ReadAllTextAsync(oldOutput));
        Assert.Equal(source, await File.ReadAllBytesAsync(input));
    }

    [Fact]
    public async Task Invalid_utf8_does_not_publish_an_output()
    {
        using var dir = new TestDir();
        var result = await Run(dir.File("invalid.txt", [0xc3, 0x28]));
        Assert.False(result["ok"]!.GetValue<bool>());
        Assert.Empty(result["outputs"]!.AsArray());
        Assert.Empty(Directory.EnumerateFiles(dir.Path, "*.html"));
    }

    [Fact]
    public void Direct_renderer_checks_cancellation()
    {
        Assert.Throws<OperationCanceledException>(() => Handlers.LiteralHtml("some text", new CancellationToken(true)));
    }
}
