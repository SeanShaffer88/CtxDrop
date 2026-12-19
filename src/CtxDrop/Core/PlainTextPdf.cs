using System.Globalization;
using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace CtxDrop.Core;

/// <summary>Renders bounded, searchable plain text without an external PDF printer.</summary>
internal static class PlainTextPdf
{
    const double FontSize = 10;
    const double LeftMargin = 36;
    const double FirstBaseline = 46;
    const double LineHeight = 14;
    const int LineColumns = 88;
    const int LinesPerPage = 51;
    const int MaxPages = 500;
    const long MaxOutputBytes = 16L * 1024 * 1024;

    static string? FontPath
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return null;
            string fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            return fonts.Length == 0 ? null : Path.Combine(fonts, "cour.ttf");
        }
    }

    internal static bool IsAvailable => FontPath is { } path && File.Exists(path);

    internal static void Write(Stream output, string text, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (text.Length > 4 * 1024 * 1024) throw new InvalidDataException("Use a TXT file that is 4 MiB or smaller.");
        string? fontPath = FontPath;
        if (fontPath is null || !File.Exists(fontPath))
            throw new InvalidDataException("TXT to PDF requires the stock Windows Courier New font.");

        // Loading this font directly avoids configuring PDFsharp's process-wide font resolver.
        // Courier New permits embedding; PDFsharp embeds only the used glyph subset.
        var typeface = new XGlyphTypeface(XFontSource.CreateFromFile(fontPath));
        var font = new XFont(typeface, FontSize,
            new XPdfFontOptions(PdfFontEncoding.Unicode, PdfFontEmbedding.TryComputeSubset), null);
        // Compose accents that have a precomposed Unicode form. PDFsharp does not perform
        // complex shaping or bidi layout; reject unsupported characters rather than changing them.
        string normalized = text.Normalize(NormalizationForm.FormC);
        using var document = new PdfDocument();
        var line = new StringBuilder(LineColumns);
        var knownGlyphs = new HashSet<int>();
        int column = 0;
        int currentRow = 0;
        XGraphics? graphics = null;

        void NewPage()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (document.PageCount >= MaxPages)
                throw new InvalidDataException("This TXT needs more than 500 PDF pages. Split the file and try again.");
            graphics?.Dispose();
            graphics = null;
            var page = document.AddPage();
            page.Width = XUnit.FromPoint(612);
            page.Height = XUnit.FromPoint(792);
            graphics = XGraphics.FromPdfPage(page);
            currentRow = 0;
        }

        void FinishLine()
        {
            if (currentRow == LinesPerPage) NewPage();
            if (line.Length != 0)
                graphics!.DrawString(line.ToString(), font, XBrushes.Black,
                    LeftMargin, FirstBaseline + currentRow * LineHeight);
            currentRow++;
            line.Clear();
            column = 0;
        }

        void Append(Rune rune)
        {
            if (column == LineColumns) FinishLine();
            if (rune.IsAscii) line.Append((char)rune.Value);
            else line.Append(rune.ToString());
            column++;
        }

        try
        {
            NewPage();
            bool previousCr = false;
            int checkedRunes = 0;
            foreach (Rune rune in normalized.EnumerateRunes())
            {
                if ((checkedRunes++ & 0xfff) == 0) cancellationToken.ThrowIfCancellationRequested();
                int cp = rune.Value;
                if (cp == '\r' || cp == '\n')
                {
                    if (cp == '\r' || !previousCr) FinishLine();
                    previousCr = cp == '\r';
                    continue;
                }
                previousCr = false;
                if (cp == '\t')
                {
                    int count = 4 - column % 4;
                    for (int i = 0; i < count; i++) Append(new Rune(' '));
                    continue;
                }
                if (!knownGlyphs.Contains(cp))
                {
                    if (!SimpleText(rune) || GlyphHelper.GlyphIndexFromCodePoint(cp, font) == 0)
                        throw new InvalidDataException($"TXT to PDF cannot render character U+{cp:X4} correctly. Use TXT to HTML instead.");
                    knownGlyphs.Add(cp);
                }
                Append(rune);
            }
            if (column != 0) FinishLine();
        }
        finally { graphics?.Dispose(); }

        cancellationToken.ThrowIfCancellationRequested();
        using var limited = new PdfOutputStream(output, cancellationToken);
        using (new PdfUtilities.InvariantIoCulture())
            document.Save(limited, closeStream: false);
        cancellationToken.ThrowIfCancellationRequested();
    }

    // Allow simple left-to-right scripts and common symbols with real glyphs.
    // Formatting controls, standalone combining marks, and unsupported scripts must not
    // silently create wrong output on a machine that happens to have a glyph for them.
    static bool SimpleText(Rune rune)
    {
        int cp = rune.Value;
        if (cp is >= 0x20 and <= 0x7e) return true;
        UnicodeCategory category = Rune.GetUnicodeCategory(rune);
        if (category is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.OtherNotAssigned
            or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator) return false;
        return cp is >= 0x00a0 and <= 0x02ff              // Latin, IPA, and spacing modifiers.
            or >= 0x0370 and <= 0x052f                    // Greek and Cyrillic.
            or >= 0x1e00 and <= 0x1fff                    // Extended Latin and Greek.
            or >= 0x2000 and <= 0x27ff;                   // Common punctuation, symbols, and arrows.
    }

    sealed class PdfOutputStream(Stream target, CancellationToken ct) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => target.CanSeek;
        public override bool CanWrite => target.CanWrite;
        public override long Length => target.Length;
        public override long Position { get => target.Position; set => target.Position = value; }

        static void Bound(long end)
        {
            if (end > MaxOutputBytes)
                throw new InvalidDataException("The PDF exceeds the 16 MiB output limit. Split the file and try again.");
        }

        public override void Flush() { ct.ThrowIfCancellationRequested(); target.Flush(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => target.Seek(offset, origin);
        public override void SetLength(long value) { ct.ThrowIfCancellationRequested(); Bound(value); target.SetLength(value); }
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            ct.ThrowIfCancellationRequested();
            Bound(checked(Position + buffer.Length));
            target.Write(buffer);
        }
    }
}
