namespace CtxDrop.Core;

public static partial class ActionRegistry
{
    static void AddCsvSqliteConversion(List<DropAction> actions)
    {
        if (!WindowsSqliteWriter.IsAvailable) return;
        actions.Add(new DropAction
        {
            Id = "text.csv.sqlite", Title = "Convert CSV to SQLite",
            Detail = "Save one data table. The first row names the columns. All cells, including empty cells, become text.",
            Section = Sections.Text, MenuPath = ["convert"],
            Accepts = i => i.Readable && !i.CloudOnly && i.Kind == FileKind.Text &&
                i.Ext == ".csv" && i.Size is >= 0 and <= Handlers.PlainTextConversionMaxBytes,
            Run = Handlers.CsvToSqlite,
            PlannedOutput = (input, _) => PlannedName.FromOutput(input, ".sqlite", "_converted"),
        });
    }
}