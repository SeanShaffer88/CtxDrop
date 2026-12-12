namespace CtxDrop.Core;

internal static partial class Handlers
{
    public static Task EditPdf(JobContext context, CancellationToken ct, string operation)
    {
        if (operation == "watermark" && context.Str("watermark_png").Length == 0)
        { context.Skip("Choose a local PNG watermark."); return Task.CompletedTask; }
        if (operation == "metadata" && context.Str("title").Length == 0 && context.Str("author").Length == 0
            && context.Params.GetValueOrDefault("clear_fields", "none") == "none")
        { context.Skip("Choose a title, author or a field to clear."); return Task.CompletedTask; }
        var output = context.NewSuffixed("_" + operation, ".pdf");
        PdfUtilities.Edit(context.Item.Path, output.TempPath, operation, context.Params, ct);
        return Task.CompletedTask;
    }

    public static async Task ExtractEmbeddedPdfImages(JobContext context, CancellationToken ct)
    {
        var output = context.NewFolder("_embedded-images");
        var result = await PdfEmbeddedImages.ExtractAsync(context.Item.Path, output.TempPath, context.Params.GetValueOrDefault("password_file"), ct).ConfigureAwait(false);
        if (result.Saved == 0)
        { context.Drop(output); context.Skip(result.Skipped > 0 ? "Embedded image codecs are unsupported. Render PDF pages to images instead." : "No embedded images were found."); return; }
        context.Message = $"{result.Saved} images saved; {result.Skipped} unsupported images skipped.";
    }

    public static async Task FlattenPdf(JobContext context, CancellationToken ct)
    {
        // Protected files are unlocked through the in-process action first. qpdf receives no credential argv or stdin.
        PdfUtilities.ValidateInput(context.Item.Path, null, ct);
        string executable = ToolResolver.Resolve(Capability.Qpdf, context.Settings) ?? throw new ToolException("Install local qpdf to flatten PDF forms.");
        var output = context.NewSuffixed("_flattened", ".pdf");
        var result = await ProcessRunner.RunAsync(executable, ["--flatten-annotations=all", context.Item.Path, output.TempPath],
            null, null, TimeSpan.FromSeconds(30), ct, limits: new(TimeSpan.FromMinutes(2), 1024 * 1024)).ConfigureAwait(false);
        if (result.ExitCode != 0 || result.Stalled) throw new ToolException("qpdf could not flatten this PDF. The original file was not changed.");
    }
}
