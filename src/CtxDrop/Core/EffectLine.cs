namespace CtxDrop.Core;

/// <summary>
/// What an action will do, in one plain sentence, known before it runs — the line the
/// picker shows under the marked action. Also owns the "changes the originals"
/// decision behind the review step: an action changes its originals when its handler
/// can write to the input path itself (<see cref="DropAction.MayTouchInputs"/>), when
/// it renames the files, or when it deletes them. Every other handler writes only to
/// reserved outputs and leaves the originals alone.
/// </summary>
public static class EffectLine
{
    /// <summary>Actions whose result lands on the clipboard (the copy-path family, the
    /// hash and checksum tools, the archive listing, the word count).</summary>
    static readonly HashSet<string> ClipboardIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "file.copypath", "file.copyname", "file.copyquoted",
        "file.hash", "file.checksum", "file.peinfo", "archive.list", "text.stats",
    };

    /// <summary>Actions that delete or destroy the original files. The current catalog
    /// has none — every destructive-looking tool writes a copy — so the set is empty;
    /// the warning line and the review step are ready the day one is added.</summary>
    static readonly HashSet<string> DestroyIds = new(StringComparer.OrdinalIgnoreCase) { };

    /// <summary>True when the action deletes or destroys its input files.</summary>
    public static bool DestroysOriginals(DropAction action) => DestroyIds.Contains(action.Id);

    /// <summary>
    /// True when running the action can change the original files themselves, so the
    /// picker asks for a review first. A chain changes originals when any of its steps
    /// does; <paramref name="byId"/> resolves the steps (the full registry by id).
    /// </summary>
    public static bool ChangesOriginals(DropAction action, IReadOnlyDictionary<string, DropAction>? byId = null)
    {
        if (action.MayTouchInputs || action.Id == "file.rename" || DestroysOriginals(action)) return true;
        if (action.Chain is { } chain && byId != null)
            return chain.Steps.Any(s => byId.TryGetValue(s.ActionId, out var step) && ChangesOriginals(step, byId));
        return false;
    }

    /// <summary>
    /// The one-sentence effect of <paramref name="action"/> on <paramref name="targetCount"/>
    /// files. <paramref name="outputLocation"/> is the saved output setting ("beside",
    /// "subfolder" or "folder") and only shapes the default line. A null action gives
    /// the neutral line: the file count.
    /// </summary>
    public static string For(DropAction? action, int targetCount, string outputLocation,
        IReadOnlyDictionary<string, DropAction>? byId = null)
    {
        if (action is null)
            return Loc.N("count.items", Math.Max(0, targetCount), "{0} item", "{0} items");
        if (ActionSafetyGate.UiRefusal(action) is { } safetyRefusal) return safetyRefusal;
        if (action.Id == TarBrowse.ActionId)
            return Loc.T("effect.tarBrowse", "Shows TAR member names and sizes. Nothing is extracted or written.");
        if (action.Id == ZipSelection.ActionId)
            return Loc.T("effect.zipSelection", "Review ZIP members before extracting selected files into a new folder.");
        if (ClipboardIds.Contains(action.Id))
            return Loc.T("effect.clipboard", "Copies the result to the clipboard.");
        if (action.Id == "file.rename")
            return Loc.N("effect.renames", targetCount, "Renames {0} file.", "Renames {0} files.");
        if (DestroysOriginals(action))
            return Loc.T("effect.destroys", "Deletes the original files. You cannot undo this.");
        if (ChangesOriginals(action, byId))
            return Loc.T("effect.changes", "Changes the original files. CtxDrop keeps a backup.");
        if (action.Id == "doc.print")
            return Loc.T("effect.prints", "Prints the files on the default printer.");
        if (action.Instant != null)
            return Loc.T("effect.opens", "Opens the files. It does not change them.");
        return outputLocation switch
        {
            "subfolder" => Loc.T("effect.copySubfolder", "Creates a copy in the CtxDrop output subfolder."),
            "folder" => Loc.T("effect.copyFolder", "Creates a copy in the chosen folder."),
            _ => Loc.T("effect.copyBeside", "Creates a copy beside the original."),
        };
    }
}
