namespace CtxDrop.Core;

/// <summary>A presentation-only menu node. Nodes never resolve parameters or execute work.</summary>
public abstract record ActionMenuNode;
/// <summary>A stable localized category containing other categories or existing action leaves.</summary>
public sealed record ActionMenuBranch(string Id, string TitleKey, string Title, IReadOnlyList<ActionMenuNode> Children) : ActionMenuNode
{
    public int TargetCount { get; init; }
}
/// <summary>An existing action and its exact evidence-filtered selection. An unavailable leaf cannot execute.</summary>
public sealed record ActionMenuLeaf(DropAction Action, IReadOnlyList<InputItem> Targets, string? UnavailableReason = null) : ActionMenuNode
{
    public bool Enabled => string.IsNullOrWhiteSpace(UnavailableReason);
}
/// <summary>The single divider before universal File tools, when contextual roots exist.</summary>
public sealed record ActionMenuSeparator : ActionMenuNode;

/// <summary>Canonical, I/O-free contextual hierarchy shared by desktop hosts. Inspect evidence before calling Build.</summary>
public static class ActionMenuTree
{
    /// <summary>Builds unavailable labels from an already-resolved capability snapshot; performs no discovery.</summary>
    public static IReadOnlyDictionary<string, string> UnavailableReasons(IReadOnlyList<DropAction> actions,
        IReadOnlyList<InputItem> items, CapabilityRegistry capabilities)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var action in actions)
        {
            if (ActionSafetyGate.UiRefusal(action) is { } safetyRefusal)
            {
                result[action.Id] = safetyRefusal;
                continue;
            }
            var missing = new List<string>();
            if (items.Any(i => action.Accepts(i) && action.NeedsFfmpeg(i)) && !capabilities.IsAvailable(Capability.Ffmpeg)) missing.Add("FFmpeg");
            if (action.NeedsOffice && !capabilities.IsAvailable(Capability.LibreOffice)) missing.Add("LibreOffice");
            var required = action.RequiredCapability != Capability.None ? action.RequiredCapability : action.Descriptor?.Requires ?? Capability.None;
            var sibling=action.Id switch{"doc.pdf.merge"=>"pdfunite.exe","doc.pdf.ocr"=>"pdftoppm.exe",_=>action.Descriptor?.ExeName};
            if(sibling is not null){if(!capabilities.HasExecutable(required,sibling))missing.Add(sibling);}
            else if(!capabilities.IsAvailable(required))missing.Add(required.ToString());
            if (action.Id == "doc.pdf.ocr" && !capabilities.IsAvailable(Capability.Tesseract)) missing.Add("Tesseract");
            if (missing.Count > 0) result[action.Id] = Loc.F("menu.needsTools","Needs {0}",string.Join(", ", missing.Distinct()));
        }
        return result;
    }

    /// <summary>Builds a fresh tree; hidden actions are omitted and search preserves all matched ancestors.</summary>
    public static IReadOnlyList<ActionMenuNode> Build(IReadOnlyList<DropAction> actions, IReadOnlyList<InputItem> items,
        IReadOnlyDictionary<string, MenuEvidence> evidence, IReadOnlyDictionary<string, string>? unavailableReasons = null,
        IReadOnlySet<string>? hiddenIds = null, string? search = null)
        => BuildWithFavorites(actions, items, evidence, [], unavailableReasons, hiddenIds, search);

    /// <summary>Promote runnable pins once, in pin order. Active searches retain the normal category paths.</summary>
    public static IReadOnlyList<ActionMenuNode> BuildWithFavorites(IReadOnlyList<DropAction> actions, IReadOnlyList<InputItem> items,
        IReadOnlyDictionary<string, MenuEvidence> evidence, IReadOnlyList<string> pinnedIds,
        IReadOnlyDictionary<string, string>? unavailableReasons = null, IReadOnlySet<string>? hiddenIds = null, string? search = null)
    {
        ActionPresentation.Validate(actions);
        var hidden=hiddenIds?.Select(ActionPresentation.CanonicalId).ToHashSet(StringComparer.Ordinal);
        var words = (search ?? "").Split(' ', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var order = words.Length == 0
            ? pinnedIds.Select(ActionPresentation.CanonicalId).Distinct(StringComparer.Ordinal).ToArray()
            : [];
        var pinSet = order.ToHashSet(StringComparer.Ordinal);
        var promoted = new Dictionary<string, ActionMenuLeaf>(StringComparer.Ordinal);
        var typed = new List<(string Family, ActionMenuLeaf Leaf)>();
        var universal = new List<ActionMenuLeaf>();
        foreach (var action in actions)
        {
            if (action.MenuAliasOf is not null || hidden?.Contains(action.Id) == true || !ActionMenuSearch.Matches(action, words)) continue;
            var targets = Targets(action, items, evidence);
            if (targets.Count == 0) continue;
            var leaf = new ActionMenuLeaf(action, Array.AsReadOnly(targets.ToArray()), ActionSafetyGate.UiRefusal(action) ?? unavailableReasons?.GetValueOrDefault(action.Id));
            if (leaf.Enabled && pinSet.Contains(action.Id))
            {
                promoted.Add(action.Id, leaf);
                continue;
            }
            if (IsUniversal(action.Id)) { universal.Add(leaf); continue; }
            var families = targets.Select(Family).Distinct(StringComparer.Ordinal).ToArray();
            // A batch that genuinely consumes several types is represented once, never independently re-executed per family.
            string family = families.Length == 1 ? families[0] : "selection";
            typed.Add((family, leaf));
        }
        var roots = new List<ActionMenuNode>();
        if (promoted.Count > 0)
            roots.Add(new ActionMenuBranch("favorites", "menu.category.favorites", "Favorites",
                Array.AsReadOnly(order.Where(promoted.ContainsKey).Select(id => (ActionMenuNode)promoted[id]).ToArray())));
        var groups = typed.GroupBy(x => x.Family).OrderByDescending(g => g.SelectMany(x => x.Leaf.Targets).Select(i => i.Path).Distinct(PathIdentity.Comparer).Count())
            .ThenBy(g => FamilyOrder(g.Key)).ThenBy(g => g.Key, StringComparer.Ordinal).ToArray();
        bool mixed = groups.Length > 1;
        foreach (var group in groups)
        {
            var children = Categories(group.Select(x => x.Leaf), family: group.Key);
            if (mixed)
            {
                int count = group.SelectMany(x => x.Leaf.Targets).Select(i => i.Path).Distinct(PathIdentity.Comparer).Count();
                var label = FamilyLabel(group.Key);
                roots.Add(new ActionMenuBranch("family." + group.Key, "menu.family." + group.Key, label, children) { TargetCount = count });
            }
            else roots.AddRange(children);
        }
        if (universal.Count > 0)
        {
            if (roots.Count > 0) roots.Add(new ActionMenuSeparator());
            roots.Add(new ActionMenuBranch("file", "menu.category.file", "File", Categories(universal, file: true)));
        }
        return Array.AsReadOnly(roots.ToArray());
    }

    /// <summary>Explicit content-independent tools; section names do not imply universal eligibility.</summary>
    public static bool IsUniversal(string id) => id is "file.copypath" or "file.copyquoted" or "file.copyname" or "file.reveal"
        or "file.openwith" or "archive.7z" or "file.rename" or "file.hash" or "file.checksum" or "file.manifest" or "checksum.verify" or "file.zip" or "file.targz" or "file.tarbz2" or "file.tarxz"
        or "file.report" or "file.dupes" or "folder.compare" or "file.encode";

    /// <summary>Universal placement does not exempt checksum manifests from content inspection.</summary>
    public static IReadOnlyList<InputItem> Targets(DropAction action, IReadOnlyList<InputItem> items,
        IReadOnlyDictionary<string, MenuEvidence> evidence) => IsUniversal(action.Id) && action.Id != "checksum.verify"
            ? action.Targets(items) : MenuContentEvidence.Targets(action, items, evidence);

    /// <summary>Stable English labels for localization resource validation. Unknown extension labels remain literal.</summary>
    public static IReadOnlyDictionary<string, string> Labels { get; } = new[]
        { "extract", "pages", "convert", "resize", "crop", "rotate", "adjust", "optimize", "protect", "edit", "ocr", "privacy", "watermark", "analyze", "advanced", "extensions", "context", "subtitles", "data", "copy", "hash", "compress", "rename", "reveal", "reports", "compare", "combine", "open", "print", "inspect", "encode", "codes", "automation", "chains", "custom", "create", "file", "favorites" }
        .ToDictionary(id => "menu.category." + id, CategoryLabel, StringComparer.Ordinal)
        .Concat(new[] { "pdf", "images", "video", "audio", "documents", "sheets", "slides", "text", "archives", "selection", "other" }
            .Select(id => KeyValuePair.Create("menu.family." + id, FamilyLabel(id))))
        .ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);

    /// <summary>Formats one category label in the host's active language.</summary>
    public static string Label(ActionMenuBranch branch) => Loc.T(branch.TitleKey, branch.Title)
        + (branch.TargetCount > 0 ? " (" + branch.TargetCount.ToString(CultureInfo.CurrentCulture) + ")" : "");

    static string Family(InputItem item) => item.Kind switch
    {
        FileKind.Document when item.Format == "pdf" => "pdf",
        FileKind.Document when item.Format == "sheet" => "sheets",
        FileKind.Document when item.Format == "slides" => "slides",
        FileKind.Document => "documents",
        FileKind.Image => "images", FileKind.Audio => "audio", FileKind.Video => "video", FileKind.Archive => "archives",
        FileKind.Text => "text", _ => "other",
    };
    static int FamilyOrder(string family) => family switch { "pdf" => 0, "images" => 1, "video" => 2, "audio" => 3, "documents" => 4, "sheets" => 5, "slides" => 6, "text" => 7, "archives" => 8, "selection" => 9, _ => 10 };
    static string FamilyLabel(string family) => family switch { "pdf" => "PDF", "images" => "Images", "video" => "Video", "audio" => "Audio", "documents" => "Documents", "sheets" => "Spreadsheets", "slides" => "Presentations", "text" => "Text", "archives" => "Archives", "selection" => "Selection", _ => "Other" };

    sealed class Builder(string id)
    {
        public string Id { get; } = id;
        public Dictionary<string, Builder> Branches { get; } = new(StringComparer.Ordinal);
        public List<ActionMenuLeaf> Leaves { get; } = [];
        public IReadOnlyList<ActionMenuNode> Freeze() => Array.AsReadOnly(Branches.Values.OrderBy(b => CategoryOrder(b.Id)).ThenBy(b => b.Id, StringComparer.Ordinal)
            .Select(b => (ActionMenuNode)new ActionMenuBranch(b.Id, "menu.category." + b.Id, CategoryLabel(b.Id), b.Freeze()))
            .Concat(Leaves.OrderBy(l => l.Action.Title, StringComparer.OrdinalIgnoreCase)).ToArray());
    }
    static IReadOnlyList<ActionMenuNode> Categories(IEnumerable<ActionMenuLeaf> leaves, bool file = false, string family = "")
    {
        var root = new Builder("");
        foreach (var leaf in leaves)
        {
            var current = root;
            foreach (string part in Path(leaf.Action, file))
            {
                if (!current.Branches.TryGetValue(part, out var next)) current.Branches.Add(part, next = new Builder(part));
                current = next;
            }
            current.Leaves.Add(leaf);
        }
        var frozen = root.Freeze();
        return file ? frozen : Array.AsReadOnly(frozen.OrderBy(node => node is ActionMenuBranch branch ? RootOrder(family, branch.Id) : 99).ToArray());
    }

    static string[] Path(DropAction action, bool file)
    {
        string id = action.Id;
        if (file) return id switch
        {
            "file.copypath" or "file.copyquoted" or "file.copyname" => ["copy"],
            "file.hash" or "file.checksum" or "file.manifest" or "checksum.verify" => ["hash"],
            "file.zip" or "file.targz" or "archive.7z" => ["compress"], "file.rename" or "file.reveal" or "folder.compare" => [],
            "file.openwith" => ["open"], "file.encode" => ["encode"], _ => ["reports"],
        };
        if (action.MenuPath is { Count: > 0 } custom) return custom.Take(6).Select(SafeCategory).ToArray();
        if (action.Descriptor is { } supplied && supplied.Kind != ActionKind.Native)
        {
            string? category = supplied.Subcategory?.ToLowerInvariant() switch
            { "convert" => "convert", "extract" => "extract", "optimize" => "optimize", "effects" => "adjust", "clean" => "privacy", "split" => "edit", "create" => "create", _ => null };
            return category is not null ? [category] : ["extensions", SafeCategory(supplied.PackId), SafeCategory(supplied.Category)];
        }
        if (action.Chain is not null) return ["automation", "chains"];
        if (id.StartsWith("custom.", StringComparison.Ordinal)) return ["extensions", "custom"];
        if (id is "file.context.json" or "file.context.md" or "context.bundle") return ["extract", "context"];
        if (id.StartsWith("doc.pdf.", StringComparison.Ordinal)) return id switch
        {
            "doc.pdf.pages" or "doc.pdf.split" or "doc.pdf.merge" or "doc.pdf.delete" or "doc.pdf.reorder" or "doc.pdf.rotate" => ["pages"],
            "doc.pdf.encrypt" or "doc.pdf.decrypt" => ["protect"], "doc.pdf.compress" => ["optimize"],
            "doc.pdf.images" => ["convert"], "doc.pdf.ocr" => ["ocr"], "doc.pdf.annotations" or "doc.pdf.embedded" => ["extract"],
            _ => ["edit"],
        };
        if (id is "doc.pdftotext" or "doc.pdftext") return ["extract"];
        if (id.StartsWith("image.", StringComparison.Ordinal)) return ImagePath(id);
        if (id.StartsWith("video.", StringComparison.Ordinal)) return id switch
        {
            "video.mp3" or "video.wav" or "video.still" or "video.frames" or "video.scenes" or "video.contact" => ["extract"],
            "video.scale" => ["resize"], "video.crop.aspect" => ["crop"], "video.rotate" or "video.flip" => ["rotate"],
            "video.logo" => ["watermark"], "video.subtitles.burn" => ["subtitles"], "video.compress" or "video.fit" => ["optimize"],
            "video.mp4" or "video.webm" or "video.mkv" or "video.gif" or "video.gif.small" or "video.gif.custom" => ["convert"], _ => ["edit"],
        };
        if (id.StartsWith("sub.", StringComparison.Ordinal) || id is "text.srt" or "text.vtt") return ["subtitles"];
        if (id.StartsWith("audio.", StringComparison.Ordinal) || id.StartsWith("audiobook.", StringComparison.Ordinal) || id.StartsWith("media.speech", StringComparison.Ordinal))
            return id.Contains("speech", StringComparison.Ordinal) || id.Contains("stems", StringComparison.Ordinal) ? ["extract"] : id is "audio.mp3" or "audio.wav" or "audio.flac" or "audio.m4a" or "audio.ogg" or "audio.opus" or "audio.aac" ? ["convert"] : ["edit"];
        if (id.StartsWith("archive.", StringComparison.Ordinal) || id.StartsWith("comic.", StringComparison.Ordinal)) return ["extract"];
        if (id.StartsWith("text.", StringComparison.Ordinal)) return id switch
        {
            "text.code.make" => ["convert", "codes"], "text.toc" or "text.links" or "text.stats" or CodeStructure.ActionId => ["analyze"],
            "text.redact" => ["privacy"], "text.compare" => ["compare"], "text.notepad" => ["open"],
            _ when id.Contains("json", StringComparison.Ordinal) || id.Contains("csv", StringComparison.Ordinal) || id.Contains("yaml", StringComparison.Ordinal) || id.Contains("xml", StringComparison.Ordinal) => ["data"],
            _ when id.Contains("md", StringComparison.Ordinal) || id.Contains("html", StringComparison.Ordinal) || id.Contains("vtt", StringComparison.Ordinal) || id.Contains("srt", StringComparison.Ordinal) => ["convert"],
            _ => ["edit"],
        };
        if (id is "file.encode") return ["encode"];
        if (id is "file.peinfo" or "ebook.meta") return ["inspect"];
        if (id is "ebook.cover") return ["extract"];
        if (id == "doc.print") return ["print"];
        if (id == "doc.compare") return ["compare"];
        if (action.Descriptor is { } descriptor && descriptor.Kind != ActionKind.Native)
            return ["extensions", SafeCategory(descriptor.PackId), SafeCategory(descriptor.Category)];
        if (action.Section == Sections.Document) return ["convert"];
        return ["advanced"];
    }
    static string[] ImagePath(string id) => id switch
    {
        "image.half" or "image.fit1920" or "image.fit1280" or "image.resize" or "image.thumb" => ["resize"],
        "image.crop" or "image.crop.aspect" or "image.trim" or "image.square" => ["crop"],
        "image.rotcw" or "image.rotccw" or "image.rot180" or "image.rotate180" or "image.flip" or "image.flipv" or "image.flip.vertical" => ["rotate"],
        "image.gray" or "image.invert" or "image.sepia" or "image.blur" or "image.sharpen" or "image.adjust" => ["adjust"],
        "image.watermark" or "image.logo" => ["watermark"], "image.strip" => ["privacy"],
        "image.colors" or "image.photo" or "image.code.read" or "image.ocr" or "image.ocr.umi" => ["extract"],
        "image.upscale.local" or "image.background.local" => ["advanced"], "image.compare" => ["compare"], "image.combine" => ["combine"],
        "image.compress" or "image.fit" => ["optimize"], _ => ["convert"],
    };
    static string SafeCategory(string value) => value.Length is > 0 and <= 80 && !value.Any(char.IsControl) ? value : "advanced";
    static int RootOrder(string family, string category)
    {
        string[] order = family switch
        {
            "pdf" => ["extract", "pages", "convert", "optimize", "protect", "edit", "ocr"],
            "images" => ["convert", "resize", "crop", "rotate", "adjust", "extract", "privacy", "watermark", "optimize", "combine", "compare"],
            "text" => ["subtitles", "edit", "data", "convert", "extract", "analyze", "privacy", "compare", "open"],
            "audio" or "video" => ["extract", "convert", "edit", "resize", "crop", "rotate", "subtitles", "watermark", "optimize"],
            _ => ["extract", "convert", "edit", "analyze", "compare"],
        };
        int index = Array.IndexOf(order, category);
        return index >= 0 ? index : CategoryOrder(category) + 20;
    }
    static int CategoryOrder(string id) => id switch { "extract" => 0, "pages" => 1, "convert" => 2, "resize" => 3, "crop" => 4, "rotate" => 5, "adjust" => 6, "optimize" => 7, "protect" => 8, "edit" => 9, "ocr" => 10, "privacy" => 11, "watermark" => 12, "analyze" => 13, "advanced" => 90, "extensions" => 91, _ => 30 };
    static string CategoryLabel(string id) => id switch { "extract" => "Extract", "pages" => "Pages", "convert" => "Convert", "resize" => "Resize", "crop" => "Crop & Canvas", "rotate" => "Rotate & Flip", "adjust" => "Adjust", "optimize" => "Optimize", "protect" => "Protect", "edit" => "Edit", "ocr" => "OCR", "privacy" => "Privacy", "watermark" => "Watermark", "analyze" => "Analyze", "advanced" => "Advanced", "extensions" => "Extensions", "context" => "Context", "subtitles" => "Subtitles", "data" => "Data", "copy" => "Copy", "hash" => "Hash & Checksums", "compress" => "Compress", "rename" => "Rename", "reveal" => "Reveal", "reports" => "Reports", "compare" => "Compare", "combine" => "Combine", "open" => "Open", "print" => "Print", "inspect" => "Inspect", "encode" => "Encode & Decode", "codes" => "Codes", "automation" => "Automation", "chains" => "Chains", "custom" => "Custom", "create" => "Create", "file" => "File", "favorites" => "Favorites", _ => id };
}
