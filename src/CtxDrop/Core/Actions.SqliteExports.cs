namespace CtxDrop.Core;

public static partial class ActionRegistry
{
    static void AddSqliteExports(List<DropAction> actions)
    {
        if (!WindowsSqliteReader.IsAvailable) return;
        Add("data.sqlite.tables", "List SQLite tables as JSON", "List table and view names, kinds, and column counts. No stored rows are read.", ".json", listOnly: true);
        Add("data.sqlite.json", "Convert SQLite to JSON", "Export one stored table. Keep text, numbers and null values as JSON values.", ".json");
        Add("data.sqlite.jsonl", "Convert SQLite to JSON Lines", "Export one stored table, with one JSON object per row. Requires at least one row.", ".jsonl");
        Add("data.sqlite.yaml", "Convert SQLite to YAML", "Export one stored table. Keep text, numbers and null values as YAML values.", ".yaml");
        Add("data.sqlite.csv", "Convert SQLite to CSV", "Export a single stored table. Null becomes blank. Import untrusted spreadsheet values as text.", ".csv");
        Add("data.sqlite.tsv", "Convert SQLite to TSV", "Export a single stored table. Null becomes blank. Import untrusted spreadsheet values as text.", ".tsv");
        Add("data.sqlite.xlsx", "Convert SQLite to Excel (.xlsx)", "Export one stored table as text cells. Null becomes blank. No formulas are created.", ".xlsx");
        Add("data.sqlite.html", "Convert SQLite to HTML table", "Display one stored table as literal text. Null becomes blank.", ".html");
        Add("data.sqlite.md", "Convert SQLite to Markdown table", "Display one stored table as a Markdown table. Null becomes blank.", ".md");

        void Add(string id, string title, string detail, string output, bool listOnly = false) =>
            actions.Add(new DropAction
            {
                Id = id, Title = title, Detail = detail, Section = Sections.Text, MenuPath = ["convert", "data"],
                Accepts = item => item.Readable && !item.CloudOnly && item.HasSqliteHeader && (item.Ext is ".sqlite" or ".sqlite3" or ".db") &&
                    item.Size is >= 100 and <= WindowsSqliteReader.MaxDatabaseBytes,
                Params = listOnly ? [] : [new("table", "Table name", ParamKind.Text, "", Optional: true,
                    Hint: "Exact name. Leave blank if this is a single-table database.")],
                Run = (context, ct) => Handlers.ExportSqlite(context, output, ct, listOnly),
                PlannedOutput = (input, _) => listOnly ? PlannedName.FromSuffix(input, "_tables", output) :
                    PlannedName.FromOutput(input, output, "_converted"),
                Descriptor = new ActionDescriptor(id, title, Sections.Text, "text", [".sqlite", ".sqlite3", ".db"], Capability.None,
                    ActionKind.Native, OutputExtension: output[1..], NativeHandlerId: id),
            });
    }
}
