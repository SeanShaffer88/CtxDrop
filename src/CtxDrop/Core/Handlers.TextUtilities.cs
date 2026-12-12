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
        if(operation=="filter"){await FilterTextLines(c,ct,c.Str("find"),c.Str("result")=="keep",c.Bool("ignorecase"),c.Str("match")=="regex","_filter").ConfigureAwait(false);return;}
        var text = await ReadUtilityText(c, ct).ConfigureAwait(false);
        string result;
        string ext = c.Item.Ext;
        try
        {
            result = operation switch
            {
                "length" => TextUtilities.SortByLength(text, c.Bool("descending"), ct),
                "filter" => TextUtilities.FilterLines(text, c.Params.GetValueOrDefault("find", ""), c.Str("match") == "regex", c.Params.GetValueOrDefault("result", "remove") != "remove", c.Bool("ignorecase"), ct),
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

    internal static async Task FilterTextLines(JobContext c,CancellationToken ct,string find,bool keep,bool ignoreCase,bool regex,string suffix)
    {
        if(find.Length==0){c.Skip("Enter the text to find. No file was saved.");return;}
        if(find.Length>4096||find.IndexOfAny(['\r','\n','\0'])>=0)throw new ToolException("Enter a single line of text, up to 4096 characters.");
        if(regex)
        {
            var source=await ReadUtilityText(c,ct).ConfigureAwait(false);string result;
            try{result=TextUtilities.FilterLines(source,find,true,keep,ignoreCase,ct);}
            catch(Exception ex)when(ex is ArgumentException or NotSupportedException or System.Text.RegularExpressions.RegexMatchTimeoutException){throw new ToolException("Cannot filter these lines: "+ex.Message);}
            if(result==source){c.Skip("No lines would change.");return;}
            if(result.Length==0){c.Skip(keep?"No lines match. No file was saved.":"This would remove every line. No file was saved.");return;}
            await WriteText(c.NewSuffixed(suffix,c.Item.Ext),result,ct).ConfigureAwait(false);return;
        }
        var output=c.NewSuffixed(suffix,c.Item.Ext);
        var (seen,kept)=await TextStream.FilterLinesAsync(c.Item.Path,output.TempPath,find,keep,!ignoreCase,ct).ConfigureAwait(false);
        if(seen==kept||kept==0){c.Drop(output);c.Skip(seen==kept?"No lines would change.":keep?"No lines match. No file was saved.":"This would remove every line. No file was saved.");return;}
        c.Message=string.Format(CultureInfo.InvariantCulture,"Kept {0:N0} of {1:N0} lines.",kept,seen);
    }
    static string MarkdownTable(string text, string extension, CancellationToken ct)
    {
        // Reuse the existing CSV/JSON contracts: headers are the first row; JSON objects become columns.
        if (extension is ".json" or ".jsonc") text = DataOps.JsonToCsv(text);
        var rows = DataOps.ParseCsv(text, DataOps.GuessDelimiter(text));
        return TextUtilities.MarkdownTable(rows.Select(row => (IReadOnlyList<string>)row).ToList(), ct);
    }
}
