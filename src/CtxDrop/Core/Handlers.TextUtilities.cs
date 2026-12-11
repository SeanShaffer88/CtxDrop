using System.Text.Json.Nodes;

namespace CtxDrop.Core;

internal static partial class Handlers
{
    // These transforms deliberately use a smaller bound than the legacy 64 MB text actions.
    static async Task<string> ReadUtilityText(JobContext c, CancellationToken ct)
    {
        if (new FileInfo(c.Item.Path).Length > TextUtilities.MaxInputChars * 4L)
            throw new ToolException("This action accepts at most 4 million text characters.");
        var text = await ReadText(c, ct).ConfigureAwait(false);
        if (text.Length > TextUtilities.MaxInputChars)
            throw new ToolException("This action accepts at most 4 million text characters.");
        return text;
    }

    public static async Task TextUtility(JobContext c, CancellationToken ct, string operation)
    {
        var text = await ReadUtilityText(c, ct).ConfigureAwait(false);
        string result;
        string ext = c.Item.Ext;
        try
        {
            result = operation switch
            {
                "length" => TextUtilities.SortByLength(text, c.Bool("descending"), ct),
                "filter" => TextUtilities.FilterLines(text, c.Params.GetValueOrDefault("find", "TODO"), c.Str("match") == "regex", c.Params.GetValueOrDefault("result", "remove") != "remove", c.Bool("ignorecase"), ct),
                "replace" => TextUtilities.Replace(text, c.Params.GetValueOrDefault("find", "[ \\t]+$"), c.Str("replace"), c.Bool("ignorecase"), ct),
                "format" => c.Str("format") switch
                {
                    "wrap" => TextUtilities.Wrap(text, c.Int("width", 80), false, ct),
                    "unwrap" => TextUtilities.Wrap(text, c.Int("width", 80), true, ct),
                    "affix" => TextUtilities.Affix(text, c.Str("prefix"), c.Str("suffix"), ct),
                    _ => TextUtilities.NormalizeSpace(text, ct),
                },
                "markdown" => TextUtilities.StripMarkdown(text, ct),
                "xmlpretty" => TextUtilities.FormatXml(text, false, ct),
                "xmlmin" => TextUtilities.FormatXml(text, true, ct),
                "yamlpretty" => YamlFormatting.Format(text, false, ct),
                "yamlmin" => YamlFormatting.Format(text, true, ct),
                "redacted" => TextDocuments.Redact(text, c.Str("emails") != "false", c.Str("phones") != "false", c.Str("cards") != "false", ct),
                "toc" => TextDocuments.TableOfContents(text, ct),
                "links" => TextDocuments.Links(text, ct),
                "table" => MarkdownTable(text, c.Item.Ext, ct),
                _ => throw new ToolException("Unknown text operation."),
            };
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or System.Text.RegularExpressions.RegexMatchTimeoutException or System.Xml.XmlException)
        {
            throw new ToolException("Cannot transform this text: " + ex.Message);
        }
        if (operation == "markdown") ext = ".txt";
        if (operation == "table") ext = ".md";
        if (operation == "toc") ext = ".md";
        if (operation == "links") ext = ".txt";
        if (result.Length == 0 && operation is "toc" or "links" or "filter") { c.Skip("No matching text found"); return; }
        if (result == text && ext == c.Item.Ext) { c.Skip("Nothing to change"); return; }
        await WriteText(c.NewSuffixed("_" + operation, ext), result, ct).ConfigureAwait(false);
    }

    static string MarkdownTable(string text, string extension, CancellationToken ct)
    {
        // Reuse the existing CSV/JSON contracts: headers are the first row; JSON objects become columns.
        if (extension is ".json" or ".jsonc") text = DataOps.JsonToCsv(text);
        var rows = DataOps.ParseCsv(text, DataOps.GuessDelimiter(text));
        return TextUtilities.MarkdownTable(rows.Select(row => (IReadOnlyList<string>)row).ToList(), ct);
    }
}
