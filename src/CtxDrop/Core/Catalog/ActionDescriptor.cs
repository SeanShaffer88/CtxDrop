namespace CtxDrop.Core;

/// <summary>External tool an action needs, if any. Drives menu badges, the <c>deps</c> command and pack auto-discovery.</summary>
public enum Capability
{
    /// <summary>Pure managed code; nothing to install.</summary>
    None,
    /// <summary>Video/audio/WebP/HEIC/AVIF work (FFmpeg).</summary>
    Ffmpeg,
    /// <summary>Document conversions (LibreOffice).</summary>
    LibreOffice,
    /// <summary>Long-tail image formats (ImageMagick, optional).</summary>
    ImageMagick,
    /// <summary>RAR/7z/XZ/ZST extraction (7-Zip, optional).</summary>
    SevenZip,
    /// <summary>Markdown/EPUB interchange (Pandoc, optional).</summary>
    Pandoc,
    /// <summary>OCR (Tesseract, optional).</summary>
    Tesseract,
    /// <summary>Exotic metadata (ExifTool, optional).</summary>
    ExifTool,
    /// <summary>PDF post-processing (Ghostscript, optional).</summary>
    Ghostscript,
    /// <summary>PDF text/images (Poppler, optional).</summary>
    Poppler,
    /// <summary>Ebook conversion (Calibre, optional).</summary>
    Calibre,
    /// <summary>Local whisper.cpp speech engine; a model must be supplied explicitly.</summary>
    Whisper,
    /// <summary>User-started Umi-OCR loopback service; discovery never starts it.</summary>
    UmiOcr,
    /// <summary>MinerU 4 local layout engine.</summary>
    MinerU,
    /// <summary>Standalone Real-ESRGAN engine.</summary>
    RealEsrgan,
    /// <summary>Local LanguageTool command-line JAR.</summary>
    LanguageTool,
    /// <summary>Local Demucs CLI and model repository.</summary>
    Demucs,
    /// <summary>Separate CtxDrop ONNX module; it is never loaded into the application process.</summary>
    BackgroundRemoval,
    /// <summary>Optional qpdf command-line PDF transformations.</summary>
    Qpdf,
}

/// <summary>How an action is executed.</summary>
public enum ActionKind
{
    /// <summary>Managed code: the registry's existing handler for <see cref="ActionDescriptor.NativeHandlerId"/>.</summary>
    Native,
    /// <summary>An external CLI run with an argv template through the normal job pipeline.</summary>
    ExternalCli,
    /// <summary>Delegates to the MCP/AI bridge (opt-in only; no catalog rows use this yet).</summary>
    Agent,
}

/// <summary>An external dependency a pack or capability needs.</summary>
/// <param name="Id">Stable machine id, e.g. "ffmpeg".</param>
/// <param name="DisplayName">Human-readable name.</param>
/// <param name="IsRequired">True when core features stop without it.</param>
/// <param name="ApproxBytes">Approximate download size in bytes (0 when unknown).</param>
/// <param name="WingetId">winget package id offered as a copyable install command, or null.</param>
/// <param name="DownloadUrl">Pinned portable download, or null when we never download it.</param>
/// <param name="Sha256">SHA-256 the download must match; required when <paramref name="DownloadUrl"/> is set.</param>
/// <param name="ExeName">Executable file name used for PATH/config lookup.</param>
public sealed record PackDependency(
    string Id,
    string DisplayName,
    bool IsRequired,
    long ApproxBytes,
    string? WingetId,
    string? DownloadUrl,
    string? Sha256,
    string ExeName);

/// <summary>
/// Declarative description of one menu action, generated from the live registry (the overlay
/// catalog). Ids are the registry's existing stable ids, so pins, hidden actions, saved
/// parameters, the CLI and MCP all keep working. Adding a purely external action is adding
/// one descriptor row; managed actions keep their existing handlers.
/// </summary>
/// <param name="Id">Stable dotted id, e.g. "video.mp4".</param>
/// <param name="DisplayName">Menu label.</param>
/// <param name="Category">Menu section, e.g. "Video".</param>
/// <param name="PackId">Pack that ships the action, e.g. "media".</param>
/// <param name="InputExtensions">Extensions the action targets (leading dot, lowercase), or ["*"].</param>
/// <param name="Requires">External capability required, or <see cref="Capability.None"/>.</param>
/// <param name="Kind">Execution model.</param>
/// <param name="Argv">For <see cref="ActionKind.ExternalCli"/>: one element per argv slot with
/// {in}, {out}, {outdir}, {basename}, {ext} and {opt.key:default} placeholders. Never a shell string.</param>
/// <param name="OutputExtension">Output extension without leading dot, or null.</param>
/// <param name="Subcategory">Optional second-level grouping.</param>
/// <param name="IsDestructive">True for actions that overwrite or delete the input.</param>
/// <param name="NativeHandlerId">For <see cref="ActionKind.Native"/>, the registry action id that runs it.</param>
public sealed record ActionDescriptor(
    string Id,
    string DisplayName,
    string Category,
    string PackId,
    IReadOnlyList<string> InputExtensions,
    Capability Requires,
    ActionKind Kind,
    IReadOnlyList<string>? Argv = null,
    string? OutputExtension = null,
    string? Subcategory = null,
    bool IsDestructive = false,
    string? NativeHandlerId = null,
    IReadOnlyList<ParamDef>? Params = null,
    bool OutputIsFolder = false,
    bool AllowSameExtension = false,
    /// <summary>Executable name when the row runs a sibling of the capability's main tool —
    /// Poppler ships pdftotext, pdftoppm, pdfseparate and pdfunite side by side. Null runs
    /// the capability's own executable. A plain file name, never a path.</summary>
    string? ExeName = null);

/// <summary>A logical bundle of actions shipped together (e.g. "media"). All packs ship and are enabled by default.</summary>
public sealed record CtxDropPack(
    string Id,
    string DisplayName,
    IReadOnlyList<string> Sections,
    IReadOnlyList<PackDependency> Dependencies);
