namespace CtxDrop.Core;

internal static partial class Handlers
{
    public static async Task MakeBarcode(JobContext context, CancellationToken ct)
    {
        byte[] bytes = new byte[8193];
        await using (var input = new FileStream(context.Item.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true))
        {
            int length = await input.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, ct).ConfigureAwait(false);
            if (length > 8192) throw new ToolException("The barcode input exceeds 8 KiB.");
            bytes = bytes[..length];
        }
        string text = TextOps.Decode(bytes).Text.TrimEnd('\r', '\n');
        var pixels = BarcodeUtilities.Encode(text, context.Str("code_format") is { Length: > 0 } format ? format : "qr", context.Int("code_size", 512));
        ct.ThrowIfCancellationRequested();
        var scratch = NewImageScratch();
        try
        {
            var raw = Path.Combine(scratch, "code.bgra");
            await File.WriteAllBytesAsync(raw, pixels.Bgra, ct).ConfigureAwait(false);
            var output = context.NewSuffixed("_code", ".png");
            await ImageUtilityOperations.RunAsync(context.FfmpegExe,
                ["-f", "rawvideo", "-pixel_format", "bgra", "-video_size", $"{pixels.Width}x{pixels.Height}", "-i", raw,
                    "-frames:v", "1", "-c:v", "png", "-f", "image2", "-update", "1", output.TempPath], ct).ConfigureAwait(false);
        }
        finally { ContextObjects.DeleteContextStaging(scratch); }
    }

    public static async Task ReadBarcode(JobContext context, CancellationToken ct)
    {
        var scratch = NewImageScratch();
        try
        {
            var rgb = await ImageUtilityOperations.DecodeRgbAsync(context.FfmpegExe, UtilityProbe(context), context.Item.Path,
                Path.Combine(scratch, "image.rgb"), 2048, ct).ConfigureAwait(false);
            var payload = BarcodeUtilities.Decode(rgb, 2048, 2048);
            ct.ThrowIfCancellationRequested();
            if (payload is null) { context.Skip("No supported QR code or barcode was found."); return; }
            await WriteText(context.NewSuffixed("_code", ".txt"), payload.Text + "\n", ct).ConfigureAwait(false);
            context.Message = payload.Format;
        }
        finally { ContextObjects.DeleteContextStaging(scratch); }
    }
}
