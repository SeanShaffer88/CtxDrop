using System.Text.RegularExpressions;

namespace CtxDrop.Core;

/// <summary>
/// The pack roster. Packs organize the action set so breadth is discoverable and disableable
/// per user; every pack ships in the one executable and is enabled by default
/// (<see cref="Settings.EnabledPacks"/> defaults to ["*"]).
/// </summary>
public static class PackCatalog
{
    /// <summary>All built-in packs.</summary>
    public static IReadOnlyList<CtxDropPack> All { get; } =
    [
        new("core", "Core (any file)", [Sections.File, Sections.Custom], []),
        new("media", "Media (video & audio)", [Sections.Video, Sections.Audio], [ToolCatalog.Ffmpeg]),
        new("image", "Image", [Sections.Image], [ToolCatalog.Ffmpeg]),
        new("docs", "Documents", [Sections.Document], [ToolCatalog.LibreOffice]),
        new("text", "Text & data", [Sections.Text], []),
        new("archives", "Archives", [Sections.Archive], []),
        // Optional-tool rows live in their own sections but carry this pack id, so the
        // whole set can be disabled at once; `deps` reports each tool's status.
        new("optional", "Optional tools", [], ToolCatalog.All.Skip(2).ToList()),
    ];

    /// <summary>The pack that owns a menu section.</summary>
    public static CtxDropPack PackForSection(string section) =>
        All.FirstOrDefault(p => p.Sections.Contains(section, StringComparer.OrdinalIgnoreCase))
        ?? All[0];

    /// <summary>True when the pack is enabled: not disabled, and enabled is "*" or names it.</summary>
    public static bool IsEnabled(string packId, Settings s)
    {
        if (s.DisabledPacks.Any(p => string.Equals(p, packId, StringComparison.OrdinalIgnoreCase))) return false;
        return s.EnabledPacks.Any(p => p is "*" || string.Equals(p, packId, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>True when the pack owning this section is enabled.</summary>
    public static bool IsEnabledForSection(string section, Settings s) => IsEnabled(PackForSection(section).Id, s);
}

/// <summary>
/// Builds the declarative catalog over the live registry. Descriptors are generated from
/// <see cref="DropAction"/>s, never maintained as a second hand-written list, so the catalog
/// (and docs/COVERAGE.md, generated from it) cannot drift from what the menu actually runs.
/// </summary>
public static class ActionCatalog
{
    // Mirrors Detector's extension tables, per menu section.
    private static readonly Dictionary<string, string[]> ExtensionsBySection = new(StringComparer.OrdinalIgnoreCase)
    {
        [Sections.Video] = [".mp4", ".m4v", ".3gp", ".3g2", ".mov", ".qt", ".mkv", ".webm", ".avi", ".wmv", ".asf", ".flv", ".mpg", ".mpeg", ".m2v", ".vob", ".m2ts", ".mts", ".ogv"],
        [Sections.Image] = [".png", ".apng", ".jpg", ".jpeg", ".jfif", ".jpe", ".gif", ".bmp", ".dib", ".tif", ".tiff", ".webp", ".heic", ".heif", ".avif", ".ico"],
        [Sections.Audio] = [".mp3", ".wav", ".flac", ".ogg", ".oga", ".opus", ".m4a", ".m4b", ".aac", ".wma", ".aif", ".aiff", ".mka", ".weba"],
        [Sections.Archive] = [".zip", ".7z", ".rar", ".gz", ".tgz", ".tar", ".bz2", ".xz", ".cbz"],
        [Sections.Document] = Detector.OfficeFormats.Keys.Concat([".pdf"]).OrderBy(x => x).ToArray(),
        [Sections.Text] = [".txt", ".md", ".markdown", ".json", ".jsonc", ".jsonl", ".xml", ".csv", ".tsv", ".log", ".ini", ".cfg", ".conf", ".yaml", ".yml", ".toml", ".html", ".htm", ".srt", ".vtt"],
        [Sections.File] = ["*"],
        [Sections.Custom] = ["*"],
    };

    // Narrow native conversions must advertise their actual inputs, not every
    // extension in the Text or Document menu grouping.
    static readonly Dictionary<string, string[]> NativeConversionInputs = new(StringComparer.Ordinal)
    {
        ["text.txt.md"] = [".txt"], ["text.txt.rtf"] = [".txt"],
        ["text.txt.docx"] = [".txt"], ["text.txt.html"] = [".txt"], ["text.txt.pdf"] = [".txt"],
        ["text.csv.tsv"] = [".csv"], ["text.tsv.csv"] = [".tsv"],
        ["text.json.yaml"] = [".json"], ["text.yaml.json"] = [".yaml", ".yml"],
        ["doc.pdf.txt.native"] = [".pdf"], ["doc.pdf.html.native"] = [".pdf"], ["doc.pdf.docx.native"] = [".pdf"],
        ["text.xml.json"] = [".xml"],
        ["text.csv.xlsx"] = [".csv"], ["doc.xlsx.csv.native"] = [".xlsx"],
        ["text.tsv.json"] = [".tsv"], ["text.jsonl.csv"] = [".jsonl"],
        ["sub.retime"] = [".srt", ".vtt"],
        ["video.subs.embed"] = [".mp4", ".srt", ".vtt"],
        [LocalWhisper.TranscriptActionId] = LocalWhisper.TranscriptInputExtensions(),
        ["text.csv.sqlite"] = [".csv"],
        ["archive.tar.zip"] = [".tar"],
        ["archive.zip.tar"] = [".zip"],
        [ZipSelection.ActionId] = [".zip"],
        [TarBrowse.ActionId] = [".tar"],
    };

    /// <summary>Descriptors for every action the registry produces under these settings (pack filter applied).</summary>
    public static IReadOnlyList<ActionDescriptor> BuildAll(Settings settings) =>
        ActionRegistry.Create(settings).Select(Describe).ToList();

    /// <summary>The descriptor for one registry action. An action that carries its own descriptor (external-CLI rows) keeps it.</summary>
    public static ActionDescriptor Describe(DropAction action)
    {
        if (action.Descriptor is not null) return action.Descriptor;
        var requires = action.Id == LocalWhisper.TranscriptActionId ? Capability.Whisper
            : action.NeedsOffice ? Capability.LibreOffice
            : ProbeFfmpeg(action) ? Capability.Ffmpeg
            : Capability.None;
        return new ActionDescriptor(
            Id: action.Id,
            DisplayName: action.Title,
            Category: action.Section,
            PackId: PackCatalog.PackForSection(action.Section).Id,
            InputExtensions: NativeConversionInputs.TryGetValue(action.Id, out var direct) ? direct :
                ExtensionsBySection.TryGetValue(action.Section, out var exts) ? exts : ["*"],
            Requires: requires,
            Kind: ActionKind.Native,
            NativeHandlerId: action.Id);
    }

    // NeedsFfmpeg is a per-item predicate (e.g. images: only for non-GDI formats like WebP).
    // Probe it with the common case - a GDI-decodable still - so managed actions report None,
    // while actions with an explicit ffmpeg predicate (WebP, all video/audio) still report it.
    private static bool ProbeFfmpeg(DropAction action)
    {
        var kind = Sections.KindOf(action.Section) ?? FileKind.Other;
        var probe = new InputItem
        {
            Path = "probe", BaseDir = "", Kind = kind, Format = kind == FileKind.Image ? "png" : "", Readable = true, Size = 1,
        };
        try { return action.NeedsFfmpeg(probe); }
        catch (Exception) { return false; }
    }

    private static readonly Regex IdPattern = new("^[a-z0-9]+\\.[a-z0-9._-]+$", RegexOptions.Compiled);

    /// <summary>
    /// Catalog lint: returns one message per violation (empty = clean). Rules: unique,
    /// well-formed ids; extensions are dotted or "*"; external rows have an argv template with
    /// exactly one {in} token and an {out}/{outdir} token when they declare an output
    /// extension; native rows name a handler; a row that needs no tool is never external.
    /// </summary>
    public static IReadOnlyList<string> Lint(IEnumerable<ActionDescriptor> all)
    {
        var list = all.ToList();
        var problems = new List<string>();
        foreach (var group in list.GroupBy(d => d.Id).Where(g => g.Count() > 1))
            problems.Add($"duplicate id '{group.Key}'");
        foreach (var d in list)
        {
            if (!IdPattern.IsMatch(d.Id)) problems.Add($"'{d.Id}': id must match ^[a-z0-9]+\\.[a-z0-9._-]+$");
            foreach (var ext in d.InputExtensions)
                if (ext != "*" && !ext.StartsWith('.'))
                    problems.Add($"'{d.Id}': extension '{ext}' must start with '.' or be a star");
            if (d.Kind == ActionKind.ExternalCli)
            {
                if (d.Argv is null || d.Argv.Count == 0)
                    problems.Add($"'{d.Id}': external action has no argv template");
                else
                {
                    if (d.Argv.Count(t => t.Contains("{in}")) != 1)
                        problems.Add($"'{d.Id}': argv must contain exactly one {{in}} token");
                    if (d.OutputExtension is not null && !d.Argv.Any(t => t.Contains("{out}") || t.Contains("{outdir}") || t.Contains("{outstem}")))
                        problems.Add($"'{d.Id}': argv declares an output extension but has no {{out}}/{{outdir}}/{{outstem}} token");
                    if (d.OutputIsFolder && (d.OutputExtension is not null || !d.Argv.Any(t => t.Contains("{out}"))))
                        problems.Add($"'{d.Id}': folder-output rows need a {{out}} token and no output extension");
                }
                if (d.Requires == Capability.None)
                    problems.Add($"'{d.Id}': external action must declare its tool (Requires != None)");
                if (d.ExeName is { } exe && (exe != Path.GetFileName(exe) || exe.Length == 0))
                    problems.Add($"'{d.Id}': ExeName must be a plain file name, not a path");
            }
            if (d.Kind == ActionKind.Native && string.IsNullOrWhiteSpace(d.NativeHandlerId))
                problems.Add($"'{d.Id}': native action has no handler id");
        }
        return problems;
    }
}
