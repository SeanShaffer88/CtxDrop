namespace CtxDrop.Core;

public static partial class ActionRegistry
{
    static void AddXmlConversions(List<DropAction> actions) => actions.Add(new DropAction
    {
        Id = "text.xml.json", Title = "Convert XML to JSON",
        Detail = "Save the XML structure, namespaces, and ordered content as JSON.",
        Section = Sections.Text, MenuPath = ["convert"],
        Accepts = item => item.Readable && !item.CloudOnly && item.Kind == FileKind.Text && item.Ext == ".xml" &&
            item.Size is >= 0 and <= Handlers.PlainTextConversionMaxBytes,
        Run = Handlers.XmlToJson,
        PlannedOutput = (input, _) => PlannedName.FromOutput(input, ".json", "_converted"),
    });
}
