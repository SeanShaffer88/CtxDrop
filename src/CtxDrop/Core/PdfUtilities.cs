using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace CtxDrop.Core;

/// <summary>Offline PDF editing using the pinned MIT PDFsharp core build. Callers own output transactions.</summary>
public static class PdfUtilities
{
    /// <summary>Maximum on-disk source PDF bytes before parsing.</summary>
    public const long MaxInputBytes = 64L * 1024 * 1024;
    /// <summary>Maximum edited PDF bytes, enforced during serialization.</summary>
    public const long MaxOutputBytes = 128L * 1024 * 1024;

    // PDF dates and XMP use Gregorian file-format values, never the caller's calendar.
    // CurrentCulture is execution-context local; UI and default thread cultures stay untouched.
    internal sealed class InvariantIoCulture : IDisposable
    {
        readonly CultureInfo _previous = CultureInfo.CurrentCulture;
        public InvariantIoCulture() => CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    static SensitiveParameters.SecretFileValue? ReadPasswordFile(string? path, bool required, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(path))
        {
            if (required) throw new ArgumentException("Choose a local password file.");
            return null;
        }
        var secret = SensitiveParameters.ReadUtf8File(path);
        if (Encoding.UTF8.GetByteCount(secret.Value) <= 127) return secret;
        secret.Dispose();
        throw new ArgumentException("The PDF password exceeds its 127 UTF-8 byte limit.");
    }

    /// <summary>Parses 1-based pages and inclusive ranges, preserving order and rejecting duplicates or invalid numbers.</summary>
    public static IReadOnlyList<int> Pages(string text, int count)
    {
        if (count is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(count));
        if (text == "all") return Enumerable.Range(0, count).ToArray();
        if (string.IsNullOrWhiteSpace(text) || text.Length > 4000) throw new ArgumentException("Choose page numbers or ranges within this PDF.");
        var result = new List<int>();
        var seen = new HashSet<int>();
        foreach (var part in text.Split(','))
        {
            var range = part.Trim().Split('-');
            if (range.Length is < 1 or > 2 || !int.TryParse(range[0], NumberStyles.None, CultureInfo.InvariantCulture, out int start)
                || start < 1 || start > count) throw new ArgumentException("A page number is outside this PDF.");
            int end = start;
            if (range.Length == 2 && (!int.TryParse(range[1], NumberStyles.None, CultureInfo.InvariantCulture, out end) || end < start || end > count))
                throw new ArgumentException("A page range is outside this PDF.");
            for (int p = start; p <= end; p++)
            {
                if (!seen.Add(p - 1)) throw new ArgumentException("A page appears more than once.");
                result.Add(p - 1);
            }
        }
        return result;
    }

    /// <summary>Edits a copy. Original files and existing output files are never overwritten.</summary>
    public static void Edit(string input, string output, string operation, IReadOnlyDictionary<string, string> parameters, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (new FileInfo(input).Length > MaxInputBytes) throw new ArgumentException("The PDF exceeds the 64 MB editing limit.");
        if (string.Equals(Path.GetFullPath(input), Path.GetFullPath(output), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
            || File.Exists(output)) throw new ArgumentException("PDF editing requires a new output path.");
        using var password = ReadPasswordFile(parameters.GetValueOrDefault("password_file"), false, ct);
        using var replacement = operation == "encrypt" ? ReadPasswordFile(parameters.GetValueOrDefault("new_password_file"), true, ct) : null;
        using var culture = new InvariantIoCulture();
        using var document = OpenForEdit(input, password?.Value);
        if (document.PageCount is < 1 or > 500) throw new ArgumentException("This action accepts PDFs with 1 to 500 pages.");
        // Modify mode enforces owner-password access for protected documents; Import mode is deliberately not used.
        switch (operation)
        {
            case "delete":
                var deleted = Pages(parameters.GetValueOrDefault("pages", "1"), document.PageCount);
                if (deleted.Count == document.PageCount) throw new ArgumentException("Deleting every page would leave an empty PDF.");
                foreach (int page in deleted.OrderDescending()) { ct.ThrowIfCancellationRequested(); document.Pages.RemoveAt(page); }
                break;
            case "reorder":
                var first = Pages(parameters.GetValueOrDefault("pages", "1"), document.PageCount);
                var order = first.Concat(Enumerable.Range(0, document.PageCount).Except(first)).ToArray();
                var current = Enumerable.Range(0, document.PageCount).ToList();
                for (int target = 0; target < order.Length; target++)
                {
                    ct.ThrowIfCancellationRequested();
                    int source = current.IndexOf(order[target]);
                    document.Pages.MovePage(source, target); current.RemoveAt(source); current.Insert(target, order[target]);
                }
                break;
            case "rotate":
                if (!int.TryParse(parameters.GetValueOrDefault("degrees", "90"), out int degrees) || degrees is not (90 or 180 or 270))
                    throw new ArgumentException("Choose a rotation of 90, 180 or 270 degrees.");
                foreach (int page in Pages(parameters.GetValueOrDefault("pages", "all"), document.PageCount))
                { ct.ThrowIfCancellationRequested(); document.Pages[page].Rotate = (document.Pages[page].Rotate + degrees) % 360; }
                break;
            case "metadata":
                var title = parameters.GetValueOrDefault("title", ""); var author = parameters.GetValueOrDefault("author", "");
                if (title.Length > 200 || author.Length > 200) throw new ArgumentException("PDF title and author accept at most 200 characters each.");
                string clear = parameters.GetValueOrDefault("clear_fields", "none");
                if (clear is not ("none" or "title" or "author" or "both")) throw new ArgumentException("Choose which metadata fields to clear.");
                if (clear is "title" or "both") document.Info.Title = "";
                if (clear is "author" or "both") document.Info.Author = "";
                if (title.Length > 0) document.Info.Title = title;
                if (author.Length > 0) document.Info.Author = author;
                break;
            case "encrypt":
                // The explicit password file is read in this process; the password is never an argv value.
                // https://docs.pdfsharp.net/PDFsharp/Topics/PDF-Features/Encryption.html
                document.SecuritySettings.UserPassword = replacement!.Value;
                document.SecuritySettings.OwnerPassword = replacement.Value;
                document.SecurityHandler.SetEncryptionToV5();
                break;
            case "decrypt": document.SecurityHandler.SetEncryptionToNoneAndResetPasswords(); break;
            case "watermark": Watermark(document, parameters, ct); break;
            default: throw new ArgumentException("Unknown PDF editing operation.");
        }
        ct.ThrowIfCancellationRequested();
        using var stream = new LimitedFile(output, ct);
        try { document.Save(stream, closeStream: false); }
        catch (Exception ex) when (ex is PdfSharp.PdfSharpException or InvalidOperationException)
        { throw new InvalidDataException("Cannot save this PDF with the selected settings."); }
        ct.ThrowIfCancellationRequested();
    }

    static PdfDocument OpenForEdit(string input, string? password)
    {
        try { return password is null ? PdfReader.Open(input, PdfDocumentOpenMode.Modify) : PdfReader.Open(input, password, PdfDocumentOpenMode.Modify); }
        catch (Exception ex) when (ex is PdfReaderException or ArgumentException or InvalidOperationException)
        { throw new InvalidDataException("Cannot open this PDF for editing. Check its format and owner password file."); }
    }

    /// <summary>Checks the PDF editing ceiling and owner access without changing the document.</summary>
    public static int ValidateInput(string input, string? passwordFile, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (new FileInfo(input).Length > MaxInputBytes) throw new ArgumentException("The PDF exceeds the 64 MB editing limit.");
        using var password = ReadPasswordFile(passwordFile, false, ct);
        using var culture = new InvariantIoCulture();
        using var document = OpenForEdit(input, password?.Value);
        if (document.PageCount is < 1 or > 500) throw new ArgumentException("This action accepts PDFs with 1 to 500 pages.");
        return document.PageCount;
    }

    static void Watermark(PdfDocument document, IReadOnlyDictionary<string, string> parameters, CancellationToken ct)
    {
        string imagePath = parameters.GetValueOrDefault("watermark_png", "");
        if (!Path.IsPathFullyQualified(imagePath)) throw new ArgumentException("Choose an absolute local PNG watermark path.");
        byte[] imageBytes = new byte[16 * 1024 * 1024 + 1];
        int imageLength;
        using (var imageStream = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            imageLength = imageStream.ReadAtLeast(imageBytes, imageBytes.Length, throwOnEndOfStream: false);
            if (imageLength is < 24 or > 16 * 1024 * 1024) throw new ArgumentException("The PNG watermark exceeds its file size limit.");
            ReadOnlySpan<byte> header = imageBytes.AsSpan(0, 24);
            if (!header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) throw new ArgumentException("The watermark must be a PNG image.");
            int width = BinaryPrimitives.ReadInt32BigEndian(header[16..20]); int height = BinaryPrimitives.ReadInt32BigEndian(header[20..24]);
            if (width < 1 || height < 1 || (long)width * height > 16_000_000) throw new ArgumentException("The PNG watermark exceeds 16 megapixels.");
        }
        if (!int.TryParse(parameters.GetValueOrDefault("watermark_percent", "25"), out int percent) || percent is < 1 or > 100)
            throw new ArgumentException("Choose a watermark size from 1 to 100 percent.");
        using var imageSnapshot = new MemoryStream(imageBytes, 0, imageLength, writable: false, publiclyVisible: true);
        using var image = XImage.FromStream(imageSnapshot);
        foreach (int pageIndex in Pages(parameters.GetValueOrDefault("pages", "all"), document.PageCount))
        {
            ct.ThrowIfCancellationRequested();
            var page = document.Pages[pageIndex];
            using var graphics = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
            double maxWidth = page.Width.Point * percent / 100, maxHeight = page.Height.Point * percent / 100;
            double factor = Math.Min(maxWidth / image.PixelWidth, maxHeight / image.PixelHeight);
            double width = image.PixelWidth * factor, height = image.PixelHeight * factor;
            graphics.DrawImage(image, (page.Width.Point - width) / 2, (page.Height.Point - height) / 2, width, height);
        }
    }

    sealed class LimitedFile(string path, CancellationToken ct) : FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None)
    {
        void Guard(long bytes)
        {
            ct.ThrowIfCancellationRequested();
            if (Position + bytes > MaxOutputBytes) throw new InvalidDataException("The edited PDF exceeds the 128 MB output limit.");
        }
        public override void Write(byte[] buffer, int offset, int count) { Guard(count); base.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { Guard(buffer.Length); base.Write(buffer); }
        public override void WriteByte(byte value) { Guard(1); base.WriteByte(value); }
        public override void SetLength(long value) { Guard(Math.Max(0, value - Position)); base.SetLength(value); }
    }
}
