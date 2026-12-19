namespace CtxDrop.Core;

public static partial class ActionRegistry
{
    static void AddDelimitedConversions(List<DropAction> actions)
    {
        Add("text.csv.tsv", "Convert CSV to TSV", "Save tab-separated text with quoted fields when needed. Cell values are unchanged.",
            ".csv", ".tsv", Handlers.CsvToTsv);
        Add("text.tsv.csv", "Convert TSV to CSV", "Save comma-separated text with quoted fields when needed. Cell values are unchanged.",
            ".tsv", ".csv", Handlers.TsvToCsv);

        void Add(string id, string title, string detail, string source, string output, Func<JobContext, CancellationToken, Task> run) =>
            actions.Add(new DropAction
            {
                Id = id, Title = title, Detail = detail, Section = Sections.Text, MenuPath = ["convert"],
                Accepts = i => i.Readable && !i.CloudOnly && i.Kind == FileKind.Text &&
                    i.Ext == source && i.Size is >= 0 and <= Handlers.PlainTextConversionMaxBytes,
                Run = run,
                PlannedOutput = (input, _) => PlannedName.FromOutput(input, output, "_converted"),
            });
    }
}
