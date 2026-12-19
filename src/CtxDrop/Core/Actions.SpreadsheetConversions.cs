namespace CtxDrop.Core;

public static partial class ActionRegistry
{
    static void AddSpreadsheetConversions(List<DropAction> actions)
    {
        Add("text.csv.xlsx", "Convert CSV to Excel (.xlsx)", "Copy fields as text, including leading zeros and formula-like text.", ".csv", ".xlsx", FileKind.Text, Handlers.PlainTextConversionMaxBytes, Handlers.CsvToXlsx);
        Add("doc.xlsx.csv.native", "Convert Excel to CSV", "Export stored values from one visible worksheet, without formatting. Spreadsheet apps may interpret formula-like text in CSV.", ".xlsx", ".csv", FileKind.Document, SpreadsheetCsv.MaxArchiveBytes, Handlers.XlsxToCsv);

        void Add(string id, string title, string detail, string extension, string output, FileKind kind, long maxSize, Func<JobContext, CancellationToken, Task> run) =>
            actions.Add(new DropAction
            {
                Id = id, Title = title, Detail = detail, Section = Sections.Text, MenuPath = ["convert"],
                Accepts = i => i.Readable && !i.CloudOnly && i.Kind == kind && i.Ext == extension && i.Size is >= 0 && i.Size <= maxSize,
                Run = run,
                PlannedOutput = (input, _) => PlannedName.FromOutput(input, output, "_converted"),
            });
    }
}
