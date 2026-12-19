using System.Text;
using System.Text.Json;

namespace CtxDrop.Core;

/// <summary>Explicit native compositions only. The intermediate never enters the job output planner.</summary>
internal static class NativeConversionPivots
{
    internal const string YamlToTomlActionId = "text.yaml.toml.via-json";
    internal const int MaxInputBytes = 64 * 1024;
    const int MaxJsonBytes = 1024 * 1024;

    internal static DropAction CreateYamlToTomlAction() => new()
    {
        Id = YamlToTomlActionId,
        Title = "Convert YAML to TOML via JSON",
        Detail = "One YAML mapping up to 64 KiB. Comments and style are not kept. TOML uses ordinary float precision.",
        Section = Sections.Text,
        MenuPath = ["convert", "data"],
        Accepts = i => i.Readable && !i.CloudOnly && i.Kind == FileKind.Text &&
            i.Ext is ".yaml" or ".yml" && i.Size is > 0 and <= MaxInputBytes,
        Run = Handlers.YamlToTomlViaJson,
        PlannedOutput = (i, _) => PlannedName.FromOutput(i, ".toml", "_converted"),
        Descriptor = new ActionDescriptor(YamlToTomlActionId, "Convert YAML to TOML via JSON",
            Sections.Text, "text", [".yaml", ".yml"], Capability.None,
            ActionKind.Native, OutputExtension: "toml", NativeHandlerId: YamlToTomlActionId),
    };

    internal static string YamlToToml(string source, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // The existing strict YAML converter refuses aliases, tags, duplicate keys and multiple
        // documents before TOML sees the values. No path, process, clipboard or job is opened here.
        string json = StructuredDataConversions.YamlToJson(source, ct);
        if (Encoding.UTF8.GetByteCount(json) > MaxJsonBytes)
            throw new ToolException("The intermediate JSON exceeds the 1 MiB route limit. No output was saved.");
        try
        {
            string result = Handlers.RenderConfig(json, ".toml", ct);
            if (result.Length == 0)
                throw new ToolException("The YAML mapping has no fields to write. No output was saved.");
            return result;
        }
        catch (JsonException)
        {
            throw new ToolException("The intermediate document exceeds the supported JSON structure. No output was saved.");
        }
        catch (InvalidOperationException)
        {
            throw new ToolException("This input contains invalid Unicode or an unsupported value. No output was saved.");
        }
    }
}

internal static partial class Handlers
{
    internal static async Task YamlToTomlViaJson(JobContext context, CancellationToken ct)
    {
        if (OperatingSystem.IsWindows() && context.Item.Path.StartsWith(@"\\", StringComparison.Ordinal))
            throw new ToolException("This route does not open UNC or device paths.");
        var attrs = File.GetAttributes(context.Item.Path);
        if (Detector.IsCloudOnly(attrs) || (attrs & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            throw new ToolException("This route does not open cloud, device or linked files.");

        string source = await ReadPlainTextForConversion(context, ct, "YAML",
            NativeConversionPivots.MaxInputBytes).ConfigureAwait(false);
        string final = NativeConversionPivots.YamlToToml(source, ct);
        ct.ThrowIfCancellationRequested();
        // Only the final stage can reserve an output. The existing per-file job verifies and
        // commits it without overwrite, and discards an uncommitted file on failure/cancel.
        await WriteText(context.NewOutput(".toml", "_converted"), final, ct).ConfigureAwait(false);
    }
}
