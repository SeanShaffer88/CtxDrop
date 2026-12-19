namespace CtxDrop.Core;

internal static partial class Handlers
{
    internal static async Task XmlToJson(JobContext context, CancellationToken ct)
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

        var json = XmlStructuralConversion.ToJson(bytes, ct);
        await File.WriteAllBytesAsync(context.NewOutput(".json", "_converted").TempPath, json, ct).ConfigureAwait(false);
    }
}
