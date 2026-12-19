namespace CtxDrop.Core;

public static partial class ActionRegistry
{
    static void AddStructuredConversions(List<DropAction> actions)
    {
        Add("text.json.yaml", "Convert JSON to YAML", "Save a YAML file without changing the data values.", ".yaml",
            item => item.Ext == ".json", Handlers.JsonToYaml);
        Add("text.yaml.json", "Convert YAML to JSON", "Save one JSON-compatible YAML document as JSON.", ".json",
            item => item.Ext is ".yaml" or ".yml", Handlers.YamlToJson);

        void Add(string id, string title, string detail, string extension, Func<InputItem, bool> accepts,
            Func<JobContext, CancellationToken, Task> run) =>
            actions.Add(new DropAction
            {
                Id = id, Title = title, Detail = detail, Section = Sections.Text, MenuPath = ["convert"],
                Accepts = item => item.Readable && !item.CloudOnly && item.Kind == FileKind.Text &&
                    item.Size is >= 0 and <= Handlers.PlainTextConversionMaxBytes && accepts(item),
                Run = run,
                PlannedOutput = (input, _) => PlannedName.FromOutput(input, extension, "_converted"),
            });
    }
}
