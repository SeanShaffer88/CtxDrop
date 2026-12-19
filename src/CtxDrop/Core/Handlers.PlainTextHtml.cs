using System.Net;

namespace CtxDrop.Core;

internal static partial class Handlers
{
    internal static async Task PlainTextToHtml(JobContext context, CancellationToken ct)
    {
        string source = await ReadPlainTextForConversion(context, ct).ConfigureAwait(false);
        string html = LiteralHtml(source, ct);
        await WriteText(context.NewOutput(".html", "_converted"), html, ct).ConfigureAwait(false);
    }

    internal static string LiteralHtml(string source, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var text = source.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        string encoded = WebUtility.HtmlEncode(text);
        ct.ThrowIfCancellationRequested();

        // HTML ignores the first newline in PRE. Add one so a source newline
        // at the start of the document survives, and do not add one at the end.
        return """
            <!doctype html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>Converted plain text</title>
            <style>html{color-scheme:light dark}body{margin:1.25rem}pre{white-space:pre-wrap;overflow-wrap:anywhere;tab-size:4;font-size:1rem;line-height:1.5}</style>
            </head>
            <body><main><pre dir="auto">
            """ + "\n" + encoded + "</pre></main></body>\n</html>\n";
    }
}
