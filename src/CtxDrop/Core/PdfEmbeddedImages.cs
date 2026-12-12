using UglyToad.PdfPig;
using UglyToad.PdfPig.Exceptions;
using UglyToad.PdfPig.Core;

namespace CtxDrop.Core;

/// <summary>Bounded extraction of embedded JPEG and PNG-compatible images. Unsupported codecs are reported, not rendered.</summary>
public static class PdfEmbeddedImages
{
    /// <summary>Extracts into a new folder. Decoded image samples are capped at 32 megapixels and output at 128 MB.</summary>
    public static async Task<(int Saved, int Skipped)> ExtractAsync(string input, string outputDirectory, string? passwordFile, CancellationToken ct)
    {
        PdfUtilities.ValidateInput(input, passwordFile, ct);
        if (Directory.Exists(outputDirectory)) throw new ArgumentException("Choose a new PDF image output folder.");
        using var password = string.IsNullOrWhiteSpace(passwordFile) ? null : SensitiveParameters.ReadUtf8File(passwordFile);
        try
        {
            using var document = PdfDocument.Open(input, new ParsingOptions { Password = password?.Value ?? "" });
            int saved = 0, skipped = 0, inspected = 0;
            long pixels = 0, bytes = 0;
            for (int page = 1; page <= document.NumberOfPages; page++)
            {
                ct.ThrowIfCancellationRequested();
                int index = 0;
                foreach (var image in document.GetPage(page).GetImages())
                {
                    ct.ThrowIfCancellationRequested(); index++;
                    if (++inspected > 1000 || image.WidthInSamples < 1 || image.HeightInSamples < 1)
                        throw new ToolException("The PDF exceeds the embedded image count or dimension limit.");
                    pixels += (long)image.WidthInSamples * image.HeightInSamples;
                    if (pixels > 32_000_000) throw new ToolException("Embedded images exceed the 32 megapixel extraction limit.");
                    byte[]? data; string extension;
                    var raw = image.RawMemory;
                    if (raw.Length >= 3 && raw.Span[0] == 0xFF && raw.Span[1] == 0xD8 && raw.Span[2] == 0xFF)
                    {
                        if (bytes + raw.Length > PdfUtilities.MaxOutputBytes) throw new ToolException("Embedded images exceed the 128 MB output limit.");
                        data = raw.ToArray(); extension = ".jpg";
                    }
                    else if (image.TryGetPng(out data)) extension = ".png";
                    else { skipped++; continue; }
                    if (data is null || data.Length == 0) { skipped++; continue; }
                    bytes += data.Length;
                    if (bytes > PdfUtilities.MaxOutputBytes) throw new ToolException("Embedded images exceed the 128 MB output limit.");
                    Directory.CreateDirectory(outputDirectory);
                    var path = Path.Combine(outputDirectory, $"page-{page:D3}-image-{index:D3}" + extension);
                    await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
                    await output.WriteAsync(data, ct).ConfigureAwait(false);
                    saved++;
                }
            }
            return (saved, skipped);
        }
        catch (Exception ex) when (ex is PdfDocumentFormatException or PdfDocumentEncryptedException or InvalidOperationException)
        { throw new ToolException("Cannot read embedded PDF images with the selected settings."); }
    }
}
