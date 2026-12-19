namespace CtxDrop.Core;

public static partial class ActionRegistry
{
    static void AddTabularJsonConversions(List<DropAction> actions)
    {
        Add("text.tsv.json", "Convert TSV to JSON", "Use the first row as field names. All values stay text.", ".tsv", ".json", Handlers.TsvToJson);
        Add("text.jsonl.csv", "Convert JSON Lines to CSV", "Use one flat object per line. Missing and null values become empty cells. Open untrusted CSV as text, not formulas.", ".jsonl", ".csv", Handlers.JsonlToCsv);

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
