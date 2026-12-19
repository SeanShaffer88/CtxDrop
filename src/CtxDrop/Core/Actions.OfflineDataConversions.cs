namespace CtxDrop.Core;

public static partial class ActionRegistry
{
    static void AddOfflineDataConversions(List<DropAction> actions)
    {
        Add("text.csv.jsonl", "Convert CSV to JSON Lines", "Use the header as field names. Keep all cell values as text.", ".csv", ".jsonl", OfflineDataFormat.CsvJsonl);
        Add("text.tsv.jsonl", "Convert TSV to JSON Lines", "Use the header as field names. Keep all cell values as text.", ".tsv", ".jsonl", OfflineDataFormat.TsvJsonl);
        Add("text.json.jsonl", "Convert JSON to JSON Lines", "Write each object in the array on a separate line.", ".json", ".jsonl", OfflineDataFormat.JsonJsonl);
        Add("text.jsonl.json", "Convert JSON Lines to JSON", "Save the objects as one JSON array.", ".jsonl", ".json", OfflineDataFormat.JsonlJson);
        Add("text.jsonl.yaml", "Convert JSON Lines to YAML", "Save the objects as one YAML list.", ".jsonl", ".yaml", OfflineDataFormat.JsonlYaml);
        Add("text.json.tsv", "Convert JSON to TSV", "Use flat objects as rows. Missing and null values become empty cells. Import untrusted values as text.", ".json", ".tsv", OfflineDataFormat.JsonTsv);
        Add("text.jsonl.tsv", "Convert JSON Lines to TSV", "Use flat objects as rows. Missing and null values become empty cells. Import untrusted values as text.", ".jsonl", ".tsv", OfflineDataFormat.JsonlTsv);
        Add("text.csv.html", "Convert CSV to HTML table", "Make a standalone table. Display values as literal text.", ".csv", ".html", OfflineDataFormat.CsvHtml);
        Add("text.tsv.html", "Convert TSV to HTML table", "Make a standalone table. Display values as literal text.", ".tsv", ".html", OfflineDataFormat.TsvHtml);
        Add("text.json.html", "Convert JSON to HTML table", "Make a standalone table from an array of flat objects.", ".json", ".html", OfflineDataFormat.JsonHtml);
        Add("text.jsonl.html", "Convert JSON Lines to HTML table", "Make a standalone table from flat objects.", ".jsonl", ".html", OfflineDataFormat.JsonlHtml);
        Add("text.ini.json", "Convert INI to JSON", "Keep global keys and named sections separate. Values stay text.", ".ini", ".json", OfflineDataFormat.IniJson);
        Add("text.ini.yaml", "Convert INI to YAML", "Keep global keys and named sections separate. Values stay text.", ".ini", ".yaml", OfflineDataFormat.IniYaml);
        Add("text.tsv.md", "Convert TSV to Markdown table", "Make a Markdown table from fields under the header row.", ".tsv", ".md", OfflineDataFormat.TsvMarkdown);
        Add("text.jsonl.md", "Convert JSON Lines to Markdown table", "Make a Markdown table from flat objects. Missing and null values become blank cells.", ".jsonl", ".md", OfflineDataFormat.JsonlMarkdown);
        AddYaml("text.yaml.md", "Convert YAML to Markdown table", "Make a Markdown table from a list of flat objects. Missing and null become blank cells.", ".md");
        AddNative("doc.xlsx.md.native", "Convert Excel to Markdown table", "Display stored values from one visible worksheet without its formatting.", ".xlsx", ".md",
            (context, ct) => Handlers.XlsxToTable(context, ".md", false, ct), FileKind.Document, SpreadsheetCsv.MaxArchiveBytes);
        AddNative("text.xml.yaml", "Convert XML to YAML", "Save the XML structure, namespaces, and ordered content as YAML.", ".xml", ".yaml", Handlers.XmlToYaml);
        AddSqliteExports(actions);
        AddNative("text.json.ini", "Convert JSON to INI", "Save fields and sections as text. Reject null, lists, and multiline values.", ".json", ".ini",
            (context, ct) => Handlers.ConvertConfig(context, ".ini", false, ct));
        AddNative("text.yaml.ini", "Convert YAML to INI", "Save fields and sections as text. Reject null, lists, and multiline values.", ".yaml", ".ini",
            (context, ct) => Handlers.ConvertConfig(context, ".ini", true, ct), yamlAlias: true);
        actions.Add(NativeConversionPivots.CreateYamlToTomlAction());
        AddNative("text.json.toml", "Convert JSON to TOML", "Save an object as TOML. Reject null. TOML readers use normal floating-point precision.", ".json", ".toml",
            (context, ct) => Handlers.ConvertConfig(context, ".toml", false, ct));

        AddNative("text.tsv.xlsx", "Convert TSV to Excel (.xlsx)", "Save fields as text, including leading zeros and formula-like values.", ".tsv", ".xlsx", Handlers.TsvToXlsx);
        AddNative("doc.xlsx.tsv.native", "Convert Excel to TSV", "Export stored values from one visible sheet. Import untrusted values as text.", ".xlsx", ".tsv",
            Handlers.XlsxToTsv, FileKind.Document, SpreadsheetCsv.MaxArchiveBytes);
        AddNative("text.json.xlsx", "Convert JSON to Excel (.xlsx)", "Save flat records as text cells. Missing and null values become blank cells.",
            ".json", ".xlsx", (context, ct) => Handlers.JsonRecordsToXlsx(context, false, ct));
        AddNative("text.jsonl.xlsx", "Convert JSON Lines to Excel (.xlsx)", "Save flat records as text cells. Missing and null values become blank cells.",
            ".jsonl", ".xlsx", (context, ct) => Handlers.JsonRecordsToXlsx(context, true, ct));
        AddSheet("doc.xlsx.json.native", "Convert Excel to JSON", "Use the first row as field names. Export stored values as text.", ".json", false);
        AddSheet("doc.xlsx.jsonl.native", "Convert Excel to JSON Lines", "Use the first row as field names. Export stored values as text.", ".jsonl", true);
        AddNative("doc.xlsx.html.native", "Convert Excel to HTML table", "Make a standalone table from one worksheet's stored values.", ".xlsx", ".html",
            (context, ct) => Handlers.XlsxToTable(context, ".html", false, ct), FileKind.Document, SpreadsheetCsv.MaxArchiveBytes);
        AddNative("text.csv.yaml", "Convert CSV to YAML", "Use the header as field names. Keep all cell values as text.", ".csv", ".yaml",
            (context, ct) => Handlers.DelimitedToYaml(context, ',', ct));
        AddNative("text.tsv.yaml", "Convert TSV to YAML", "Use the header as field names. Keep all cell values as text.", ".tsv", ".yaml",
            (context, ct) => Handlers.DelimitedToYaml(context, '\t', ct));
        AddSheet("doc.xlsx.yaml.native", "Convert Excel to YAML", "Use the first row as field names. Export stored values as text.", ".yaml", false);
        AddYaml("text.yaml.jsonl", "Convert YAML to JSON Lines", "Write each object in the list on a separate line.", ".jsonl");
        AddYaml("text.yaml.csv", "Convert YAML to CSV", "Use a list of flat objects. Import untrusted values as text.", ".csv");
        AddYaml("text.yaml.tsv", "Convert YAML to TSV", "Use a list of flat objects. Import untrusted values as text.", ".tsv");
        AddYaml("text.yaml.html", "Convert YAML to HTML table", "Make a standalone table from a list of flat objects.", ".html");
        AddYaml("text.yaml.xlsx", "Convert YAML to Excel (.xlsx)", "Save flat records as text cells. Missing and null values become blank cells.", ".xlsx");
        if (WindowsSqliteWriter.IsAvailable)
        {
            AddNative("doc.xlsx.sqlite.native", "Convert Excel to SQLite", "Store one visible sheet in a database. Headers name the columns; all cells stay text.", ".xlsx", ".sqlite", Handlers.ExcelToSqlite, FileKind.Document, SpreadsheetCsv.MaxArchiveBytes);
            AddNative("text.tsv.sqlite", "Convert TSV to SQLite", "Use the header as column names. Keep all field values as text.", ".tsv", ".sqlite", Handlers.TsvToSqlite);
            AddNative("text.json.sqlite", "Convert JSON to SQLite", "Save flat records as a table. All values stay text.", ".json", ".sqlite",
                (context, ct) => Handlers.RecordsToSqlite(context, false, ct));
            AddNative("text.jsonl.sqlite", "Convert JSON Lines to SQLite", "Save flat records as a table. All values stay text.", ".jsonl", ".sqlite",
                (context, ct) => Handlers.RecordsToSqlite(context, true, ct));
            AddYaml("text.yaml.sqlite", "Convert YAML to SQLite", "Save flat records as a table. All values stay text.", ".sqlite");
        }

        void AddYaml(string id, string title, string detail, string target) =>
            AddNative(id, title, detail, ".yaml", target, (context, ct) => Handlers.YamlRecords(context, target, ct), yamlAlias: true);

        void AddSheet(string id, string title, string detail, string target, bool lines) =>
            AddNative(id, title, detail, ".xlsx", target,
                (context, ct) => Handlers.XlsxToTable(context, target, lines, ct), FileKind.Document, SpreadsheetCsv.MaxArchiveBytes);

        void Add(string id, string title, string detail, string source, string target, OfflineDataFormat format) =>
            AddNative(id, title, detail, source, target, (context, ct) => Handlers.RunOfflineDataConversion(context, source, target, format, ct));

        void AddNative(string id, string title, string detail, string source, string target,
            Func<JobContext, CancellationToken, Task> run, FileKind kind = FileKind.Text,
            long maxInput = Handlers.PlainTextConversionMaxBytes, bool yamlAlias = false) => actions.Add(new DropAction
        {
            Id = id, Title = title, Detail = detail, Section = Sections.Text, MenuPath = ["convert", "data"],
            Accepts = item => item.Readable && !item.CloudOnly && item.Kind == kind && (item.Ext == source || yamlAlias && item.Ext == ".yml") &&
                item.Size is >= 0 && item.Size <= maxInput,
            Run = run,
            PlannedOutput = (input, _) => PlannedName.FromOutput(input, target, "_converted"),
            Descriptor = new ActionDescriptor(id, title, Sections.Text, "text", yamlAlias ? [source, ".yml"] : [source], Capability.None,
                ActionKind.Native, OutputExtension: target[1..], NativeHandlerId: id),
        });
    }
}
