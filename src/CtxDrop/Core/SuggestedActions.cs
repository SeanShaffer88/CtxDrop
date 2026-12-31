namespace CtxDrop.Core;

/// <summary>
/// The short list the action picker opens with: the user's pinned favorites that fit
/// the drop first (in pin order), then a fixed set of leads per file kind — each
/// kind's most basic tools — then the plain file basics. The full grouped list stays
/// one step away under "All actions". The math is pure so it can be tested without
/// a window.
/// </summary>
public static class SuggestedActions
{
    /// <summary>Most rows the start view shows.</summary>
    public const int MaxShown = 3;

    /// <summary>The plain file tools every drop can use, in the order they are offered.</summary>
    static readonly string[] FileBasics =
        ["file.copypath", "file.copyname", "file.zip", "file.hash", "file.reveal"];

    /// <summary>
    /// The lead actions for one kind of file, most basic first. For a text drop the
    /// word count, Notepad and Copy path lead — the line-ending tools do not, however
    /// many text files arrive.
    /// </summary>
    public static IReadOnlyList<string> LeadsFor(FileKind kind) => kind switch
    {
        FileKind.Text => ["text.stats", "text.notepad", "file.copypath", "text.utf8", "text.lines"],
        FileKind.Image => ["image.resize", "image.compress", "image.jpg", "image.png", "image.fit1920"],
        FileKind.Video => ["video.mp4", "video.trim", "video.mp3", "video.compress", "video.scale"],
        FileKind.Audio => ["audio.mp3", "audio.trim", "audio.normalize", "audio.wav"],
        FileKind.Archive => [ZipSelection.ActionId, TarBrowse.ActionId, "archive.extract", "archive.list", "archive.extract7z", "file.zip"],
        FileKind.Document => ["doc.pdf", "doc.pdftotext", "doc.pdf.merge", "doc.docx"],
        _ => [],
    };

    /// <summary>
    /// Picks the start-view actions for a drop: favorites first (pin order), then the
    /// leads of the kinds present (biggest kind first), then the file basics. Only
    /// actions that take at least one dropped file and are ready to run appear,
    /// each at most once, capped at <see cref="MaxShown"/>. Actions that do not
    /// make the short list remain available in the full list.
    /// </summary>
    public static List<DropAction> Pick(IReadOnlyList<DropAction> actions, IReadOnlyList<InputItem> items,
        IReadOnlyList<string> favorites, Func<DropAction, IReadOnlyList<InputItem>, bool>? isReady = null)
    {
        var byId = new Dictionary<string, DropAction>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in actions) byId.TryAdd(a.Id, a);
        var picked = new List<DropAction>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Offer(string id)
        {
            if (picked.Count >= MaxShown || seen.Contains(id)) return;
            if (!byId.TryGetValue(id, out var a)) return;
            if (ActionSafetyGate.Refusal(a) is not null) return;
            if(a.Chain is not null&&isReady is null)return;
            var targets = a.Targets(items);
            if (targets.Count == 0 || isReady is not null && !isReady(a, targets)) return;
            seen.Add(id);
            picked.Add(a);
        }

        foreach (var id in favorites) Offer(id);
        if (items.Count > 0 && items.All(i => i.Ext is ".srt" or ".vtt"))
            foreach (var id in new[] { "sub.shift", "text.srt", "text.vtt", "sub.convert" }) Offer(id);

        var kinds = items.GroupBy(i => i.Kind)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key);
        foreach (var kind in kinds)
            foreach (var id in LeadsFor(kind)) Offer(id);

        foreach (var id in FileBasics) Offer(id);

        return picked;
    }
}
