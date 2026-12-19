namespace CtxDrop.Core;

internal static partial class Handlers
{
    internal static async Task JsonToYaml(JobContext context, CancellationToken ct)
    {
        var input = await ReadPlainTextForConversion(context, ct, "JSON").ConfigureAwait(false);
        var output = StructuredDataConversions.JsonToYaml(input, ct);
        await WriteText(context.NewOutput(".yaml", "_converted"), output, ct).ConfigureAwait(false);
    }

    internal static async Task YamlToJson(JobContext context, CancellationToken ct)
    {
        var input = await ReadPlainTextForConversion(context, ct, "YAML").ConfigureAwait(false);
        var output = StructuredDataConversions.YamlToJson(input, ct);
        await WriteText(context.NewOutput(".json", "_converted"), output, ct).ConfigureAwait(false);
    }
}
