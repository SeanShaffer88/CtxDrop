using System.Text.Json;

namespace CtxDrop.Core;

public static partial class ActionRegistry
{
    static void AddShortcutMetadata(List<DropAction> actions)
    {
        Add(ShortcutMetadata.UrlAction, ".url", "Inspect internet shortcut", "Save the URL scheme only. Does not open the link.");
        Add(ShortcutMetadata.LinkAction, ".lnk", "Inspect Windows shortcut", "Save stored header flags. Does not resolve the target.");

        void Add(string id, string extension, string title, string detail) =>
            actions.Add(new DropAction
            {
                Id = id, Title = title, Detail = detail, Section = Sections.File,
                Accepts = item => item.Readable && !item.CloudOnly && item.Ext == extension && item.HasShortcutMetadata,
                Descriptor = new ActionDescriptor(id, title, Sections.File, PackCatalog.PackForSection(Sections.File).Id,
                    [extension], Capability.None, ActionKind.Native, OutputExtension: "json", NativeHandlerId: id),
                Run = Handlers.ExportShortcutMetadata,
                PlannedOutput = (item, _) => PlannedName.FromSuffix(item, "_shortcut", ".json"),
            });
    }
}

internal static partial class Handlers
{
    internal static async Task ExportShortcutMetadata(JobContext context, CancellationToken ct)
    {
        object? report;
        try { report = ShortcutMetadata.Read(context.Item.Path, context.Item.Ext, ct); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { report = null; }
        if (report is null) throw new ToolException("This shortcut is not a supported local file, or its metadata is invalid.");
        var output = context.NewSuffixed("_shortcut", ".json");
        await using var stream = new FileStream(output.TempPath, FileMode.CreateNew, FileAccess.Write);
        await JsonSerializer.SerializeAsync(stream, report, new JsonSerializerOptions { WriteIndented = true }, ct).ConfigureAwait(false);
    }
}
