namespace CtxDrop.Core;

/// <summary>
/// Every external tool CtxDrop can use, with install hints. Adding a tool is one record here
/// plus one <see cref="Capability"/> value. Only FFmpeg is ever downloaded by CtxDrop itself
/// (the pinned, hash-verified build in <see cref="FfmpegInstaller"/>); everything else is
/// located on the machine, with a copyable winget command as the install hint - the same
/// rule LibreOffice has always had.
/// </summary>
public static class ToolCatalog
{
    /// <summary>FFmpeg: the pinned Gyan build the installer downloads (never a rolling URL).</summary>
    public static PackDependency Ffmpeg { get; } = new(
        Id: "ffmpeg", DisplayName: "FFmpeg", IsRequired: false,
        ApproxBytes: FfmpegInstaller.Pinned.Size,
        WingetId: "Gyan.FFmpeg",
        DownloadUrl: FfmpegInstaller.Pinned.Url,
        Sha256: FfmpegInstaller.Pinned.Sha256,
        ExeName: "ffmpeg.exe");

    /// <summary>LibreOffice: located, never downloaded (~350 MB).</summary>
    public static PackDependency LibreOffice { get; } = new(
        Id: "libreoffice", DisplayName: "LibreOffice", IsRequired: false,
        ApproxBytes: 350L * 1024 * 1024,
        WingetId: OfficeLocator.WingetId,
        DownloadUrl: null, Sha256: null,
        ExeName: "soffice.exe");

    /// <summary>ImageMagick (optional, locate-only).</summary>
    public static PackDependency ImageMagick { get; } = new(
        "magick", "ImageMagick", false, 30L * 1024 * 1024, "ImageMagick.ImageMagick", null, null, "magick.exe");

    /// <summary>7-Zip (optional, locate-only).</summary>
    public static PackDependency SevenZip { get; } = new(
        "7z", "7-Zip", false, 2L * 1024 * 1024, "7zip.7zip", null, null, "7z.exe");

    /// <summary>Pandoc (optional, locate-only).</summary>
    public static PackDependency Pandoc { get; } = new(
        "pandoc", "Pandoc", false, 30L * 1024 * 1024, "JohnMacFarlane.Pandoc", null, null, "pandoc.exe");

    /// <summary>Tesseract OCR (optional, locate-only).</summary>
    public static PackDependency Tesseract { get; } = new(
        "tesseract", "Tesseract OCR", false, 60L * 1024 * 1024, "UB-Mannheim.TesseractOCR", null, null, "tesseract.exe");

    /// <summary>ExifTool (optional, locate-only).</summary>
    public static PackDependency ExifTool { get; } = new(
        "exiftool", "ExifTool", false, 12L * 1024 * 1024, "OliverBetz.ExifTool", null, null, "exiftool.exe");

    /// <summary>Poppler (optional, locate-only in this release; no pinned download yet).</summary>
    public static PackDependency Poppler { get; } = new(
        "poppler", "Poppler (pdftotext/pdftoppm)", false, 40L * 1024 * 1024, null, null, null, "pdftotext.exe");

    /// <summary>Calibre (optional, locate-only).</summary>
    public static PackDependency Calibre { get; } = new(
        "ebook-convert", "Calibre (ebook tools)", false, 200L * 1024 * 1024, "calibre.calibre", null, null, "ebook-convert.exe");

    /// <summary>Ghostscript (optional, locate-only).</summary>
    public static PackDependency Ghostscript { get; } = new(
        "gswin64c", "Ghostscript", false, 50L * 1024 * 1024, "ArtifexSoftware.GhostScript", null, null, "gswin64c.exe");

    /// <summary>All known tools, in display order.</summary>
    public static PackDependency Qpdf { get; } = new("qpdf", "qpdf", false, 0, null, null, null, "qpdf.exe");

    public static IReadOnlyList<PackDependency> All { get; } =
        [Ffmpeg, LibreOffice, ImageMagick, SevenZip, Pandoc, Tesseract, ExifTool, Poppler, Calibre, Ghostscript, Qpdf, .. OptionalEngineCatalog.All];

    /// <summary>The dependency record for a capability, or null for <see cref="Capability.None"/>.</summary>
    public static PackDependency? For(Capability c) => c switch
    {
        Capability.Ffmpeg => Ffmpeg,
        Capability.LibreOffice => LibreOffice,
        Capability.ImageMagick => ImageMagick,
        Capability.SevenZip => SevenZip,
        Capability.Pandoc => Pandoc,
        Capability.Tesseract => Tesseract,
        Capability.ExifTool => ExifTool,
        Capability.Ghostscript => Ghostscript,
        Capability.Poppler => Poppler,
        Capability.Calibre => Calibre,
        Capability.Whisper => OptionalEngineCatalog.Whisper,
        Capability.UmiOcr => OptionalEngineCatalog.UmiOcr,
        Capability.MinerU => OptionalEngineCatalog.MinerU,
        Capability.RealEsrgan => OptionalEngineCatalog.RealEsrgan,
        Capability.LanguageTool => OptionalEngineCatalog.LanguageTool,
        Capability.Demucs => OptionalEngineCatalog.Demucs,
        Capability.BackgroundRemoval => OptionalEngineCatalog.BackgroundRemoval,
        Capability.Qpdf => Qpdf,
        _ => null,
    };
}
