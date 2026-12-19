using System.Text.Json;

namespace CtxDrop.Core;

public static partial class ActionRegistry
{
    static void AddFontMetadata(List<DropAction> actions) => actions.Add(new DropAction
    {
        Id = FontMetadata.ActionId, Title = "Inspect font", Section = Sections.File,
        Detail = "Save a font's stored family and style as JSON. Does not install or render the font.",
        Accepts = item => item.Readable && !item.CloudOnly && item.HasFontMetadata,
        Selection = items => items.Count > 32 ? "accepts at most 32 individual font files" : null,
        Descriptor = new ActionDescriptor(FontMetadata.ActionId, "Inspect font", Sections.File,
            PackCatalog.PackForSection(Sections.File).Id, [".ttf", ".otf"], Capability.None, ActionKind.Native,
            OutputExtension: "json", NativeHandlerId: FontMetadata.ActionId),
        Run = Handlers.ExportFontMetadata,
        PlannedOutput = (item, _) => PlannedName.FromSuffix(item, "_font", ".json"),
    });
}

internal static partial class Handlers
{
    internal static async Task ExportFontMetadata(JobContext context, CancellationToken ct)
    {
        var report = FontMetadata.Read(context.Item.Path, context.Item.Ext, ct, out _)
            ?? throw new ToolException("This font is unsupported or its stored name table could not be read.");
        var output = context.NewSuffixed("_font", ".json");
        await using var stream = new FileStream(output.TempPath, FileMode.CreateNew, FileAccess.Write);
        await JsonSerializer.SerializeAsync(stream, report, new JsonSerializerOptions { WriteIndented = true }, ct).ConfigureAwait(false);
    }
}
