namespace CtxDrop.Core;

public static partial class ActionRegistry
{
    static void AddTextUtilities(List<DropAction> actions, Func<InputItem, bool> accepts)
    {
        void Add(string id, string title, string? detail, string operation, Func<InputItem, bool>? filter = null, ParamDef[]? parameters = null)
        {
            actions.Add(Text(id, title, detail, (c, ct) => Handlers.TextUtility(c, ct, operation), filter ?? accepts, parameters,
                planned: (i, _) => PlannedName.FromSuffix(i, "_" + operation, operation is "table" or "toc" ? ".md" : operation is "markdown" or "links" ? ".txt" : i.Ext)));
        }
        Add("text.lines.length", "Sort lines by length…", "Equal lengths keep their order", "length", parameters:
            [new("descending", "Longest first", ParamKind.Bool, "false")]);
        Add("text.lines.filter", "Keep or remove lines…", "Literal text or a regular expression", "filter", parameters:
            [new("find", "Find", ParamKind.Text, "", Optional: true),
             new("match", "Match", ParamKind.Choice, "literal", Choices: ["literal", "regex"], ChoiceLabels: ["Literal text", "Regular expression (linear time)"]),
             new("result", "Result", ParamKind.Choice, "remove", Choices: ["keep", "remove"], ChoiceLabels: ["Keep matching lines", "Remove matching lines"]),
             new("ignorecase", "Ignore case", ParamKind.Bool, "false")]);
        Add("text.format", "Format text…", "White space, wrap, unwrap or add text to each line", "format", parameters:
            [new("format", "Operation", ParamKind.Choice, "space", Choices: ["space", "wrap", "unwrap", "affix"],
                ChoiceLabels: ["Normalize white space", "Wrap paragraphs", "Unwrap paragraphs", "Add prefix and suffix"]),
             new("width", "Wrap width", ParamKind.Int, "80", 10, 1000),
             new("prefix", "Line prefix", ParamKind.Text, "", Optional: true),
             new("suffix", "Line suffix", ParamKind.Text, "", Optional: true)]);
        Add("text.regex.replace", "Find and replace with regex…", "Linear-time expressions; no lookaround or backreferences", "replace", parameters:
            [new("find", "Find expression", ParamKind.Text, "[ \\t]+$"), new("replace", "Replace with", ParamKind.Text, "", Optional: true),
             new("ignorecase", "Ignore case", ParamKind.Bool, "false")]);
        Add("text.stripmarkdown", "Strip Markdown", "Common syntax to plain text; keeps code content", "markdown",
            i => accepts(i) && i.Ext is ".md" or ".markdown");
        Add("text.xml.pretty", "Format XML", "Preserves text; rejects DTDs and external entities", "xmlpretty", i => accepts(i) && i.Ext == ".xml");
        Add("text.xml.min", "Minify XML", "Removes indentation between elements", "xmlmin", i => accepts(i) && i.Ext == ".xml");
        Add("text.yaml.pretty", "Format YAML", "Block style; removes comments; rejects aliases and custom tags", "yamlpretty", i => accepts(i) && i.Ext is ".yaml" or ".yml");
        Add("text.yaml.min", "Minify YAML", "Compact flow style; removes comments", "yamlmin", i => accepts(i) && i.Ext is ".yaml" or ".yml");
        Add("text.privacy.redact", "Hide personal details…", "Rules for emails, phones and card numbers", "redacted", parameters:
            [new("emails", "Hide email addresses", ParamKind.Bool, "true"), new("phones", "Hide phone numbers", ParamKind.Bool, "true"),
             new("cards", "Hide card numbers", ParamKind.Bool, "true")]);
        Add("text.md.toc", "List Markdown headings", "Table of contents with local links", "toc", i => accepts(i) && i.Ext is ".md" or ".markdown");
        Add("text.links", "List links", "Web links and Markdown destinations", "links");
        Add("text.table.markdown", "Convert to Markdown table", "CSV or JSON objects; escapes cell content", "table",
            i => accepts(i) && i.Ext is ".csv" or ".tsv" or ".json" or ".jsonc");
    }
}
