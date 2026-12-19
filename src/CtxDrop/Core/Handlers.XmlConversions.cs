namespace CtxDrop.Core;

internal static partial class Handlers
{
    internal static async Task XmlToJson(JobContext context, CancellationToken ct)
    {
        var json = await ReadXmlStructure(context, ct).ConfigureAwait(false);
        await File.WriteAllBytesAsync(context.NewOutput(".json", "_converted").TempPath, json, ct).ConfigureAwait(false);
    }

    internal static async Task XmlToYaml(JobContext context, CancellationToken ct)
    {
        var json = await ReadXmlStructure(context, ct).ConfigureAwait(false);
        string yaml = StructuredDataConversions.JsonToYaml(System.Text.Encoding.UTF8.GetString(json), ct);
        await WriteText(context.NewOutput(".yaml", "_converted"), yaml, ct).ConfigureAwait(false);
    }

    private static async Task<byte[]> ReadXmlStructure(JobContext context, CancellationToken ct)
    {
        using var input = new FileStream(context.Item.Path, FileMode.Open, FileAccess.Read, FileShare.Read,
            16 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        long length = input.Length;
        if (length > PlainTextConversionMaxBytes)
            throw new ToolException("Use an XML file that is 4 MiB or smaller.");

        var bytes = new byte[(int)length];
        await input.ReadExactlyAsync(bytes.AsMemory(), ct).ConfigureAwait(false);
        if (input.ReadByte() != -1)
            throw new ToolException("The XML file changed during conversion. Try again after it stops changing.");

        return XmlStructuralConversion.ToJson(bytes, ct);
    }
}
