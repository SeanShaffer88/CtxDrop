using System.Text;

namespace CtxDrop.UI;

/// <summary>Read-only estimates for a bounded preview of a selection the desktop already inspected.</summary>
internal static class BatchOutputReview
{
    internal const int ExampleLimit = 5;
    internal const int CollisionCheckLimit = 256;
    const int FolderLimit = 3;

    // A declared output is positive evidence; a handler that merely has Run may print,
    // write to the clipboard, or do something else. Leave specialized workflows alone.
    internal static bool ShouldOffer(DropAction action, int targetCount, bool changesOriginals) =>
        targetCount >= 2 && !changesOriginals && action.Run is not null && action.Instant is null &&
        action.Mode == ActionMode.PerFile && action.Chain is null && !SampleFlow.ShouldOffer(action, targetCount) &&
        ActionOutputPreview.CanSampleName(action);

    // These ordinary handlers use exactly the standard OutputPlanner destination;
    // do not offer an override for custom or indirect routes on naming hints alone.
    internal static bool CanChooseFolder(DropAction action) =>
        (action.Id == ZipSelection.ActionId && action.Run is not null) ||
        ShouldOffer(action, 2, EffectLine.ChangesOriginals(action))
        && action.Id is "text.txt.md" or "text.txt.rtf" or "text.txt.docx" or "text.txt.html" or
            "text.txt.pdf" or "text.filterlines" or "text.lines.filter";

    internal static string? ValidateFolder(string input)
    {
        try
        {
            if (!Path.IsPathFullyQualified(input) ||
                Environment.ExpandEnvironmentVariables(input) != input ||
                MutationPathPolicy.System.Check(input) is not null ||
                !Directory.Exists(input)) return null;
            return Path.GetFullPath(input);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    internal sealed record Example(string Source, string Output, bool Collision);
    internal sealed record Plan(int Selected, int Skipped, bool Truncated, int FolderCount,
        IReadOnlyList<string> Folders, IReadOnlyList<Example> Examples,
        int Checked, int ConflictCount, IReadOnlyList<Example> Conflicts);

    internal static Plan Describe(DropAction action, IReadOnlyList<InputItem> exactTargets, int discovered,
        bool truncated, Settings settings, IReadOnlyDictionary<string, string> supplied, CancellationToken ct)
    {
        var planner = new OutputPlanner(settings);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var picked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var examples = new List<Example>();
        var sampleFolders = new List<string>();
        var preferredNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var conflicts = new List<Example>();
        bool supportsSkip = Automation.CanSkipExisting(action);
        int checkedNames = 0, conflictCount = 0;

        // Resolve the same values as Automation.Plan, without its separate ingestion step.
        // Invalid or runtime-dependent options may still be dealt with by the job itself.
        Dictionary<string, string>? resolved;
        try { resolved = Automation.ResolveParams(action, supplied); }
        catch (AutomationException) { resolved = null; }

        for (int i = 0; i < exactTargets.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var input = exactTargets[i];
            try
            {
                string folder = planner.ConfiguredDir(input.Dir);
                if (folders.Add(folder) && sampleFolders.Count < FolderLimit) sampleFolders.Add(folder);
                if (i >= (supportsSkip ? CollisionCheckLimit : ExampleLimit) || resolved is null ||
                    (action.Id is "text.filterlines" or "text.lines.filter" &&
                    string.IsNullOrWhiteSpace(resolved.GetValueOrDefault("find"))) ||
                    action.PlannedOutput!(input, resolved) is not { } name || !CanProbe(folder)) continue;
                string preferred = OutputPlanner.PreferredPath(folder, name);
                if (supportsSkip)
                {
                    bool repeated = !preferredNames.Add(preferred);
                    checkedNames++;
                    if (repeated || OutputPlanner.DestinationExists(preferred) || OutputPlanner.IsReserved(preferred))
                    {
                        conflictCount++;
                        if (conflicts.Count < ExampleLimit)
                            conflicts.Add(new(input.Name, Path.GetFileName(preferred), true));
                    }
                }
                if (i >= ExampleLimit) continue;
                string? candidate = planner.PreviewPath(folder, name, ct, additionallyTaken: picked.Contains);
                if (candidate is null) continue;
                picked.Add(candidate);
                examples.Add(new(input.Name, Path.GetFileName(candidate),
                    !string.Equals(candidate, preferred, StringComparison.OrdinalIgnoreCase)));
            }
            catch (Exception ex) when (ex is ToolException or ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
            {
                // The destination or naming estimate is unavailable. Never try to write
                // or log a source path just to improve a preview.
            }
        }
        return new(exactTargets.Count, Math.Max(0, discovered - exactTargets.Count), truncated,
            folders.Count, sampleFolders, examples, checkedNames, conflictCount, conflicts);
    }

    // No optimistic existence/share probes on UNC, device, removable or mapped network locations.
    static bool CanProbe(string folder) =>
        !folder.StartsWith(@"\\", StringComparison.Ordinal) && Path.IsPathFullyQualified(folder) &&
        Path.GetPathRoot(folder) is { Length: > 0 } root && new DriveInfo(root).DriveType == DriveType.Fixed;

    internal static TaskDialogPage Page(DropAction action, Plan plan, TaskDialogButton run, TaskDialogButton? choose = null,
        bool overridden = false, TaskDialogButton? skip = null)
    {
        var lines = new List<string>
        {
            Loc.ActionTitle(action, plan.Selected),
            Loc.F("review.batchCounts", "{0} files selected for this action. {1} other detected files skipped.", plan.Selected, plan.Skipped),
        };
        if (plan.Truncated)
            lines.Add(Loc.T("review.batchTruncated", "The folder scan stopped at its limit. Later files are not included."));
        lines.Add("");
        if (overridden) lines.Add(Loc.T("review.batchFolderOverride", "Folder for this run only. CtxDrop will not use a fallback folder."));
        lines.Add(plan.FolderCount == 0
            ? Loc.T("review.batchNoFolder", "The output folder could not be estimated.")
            : Loc.F("review.batchFolders", "Configured output folders ({0}):", plan.FolderCount));
        lines.AddRange(plan.Folders.Select(Display));
        if (plan.FolderCount > plan.Folders.Count)
            lines.Add(Loc.F("review.batchMoreFolders", "{0} more folders not shown.", plan.FolderCount - plan.Folders.Count));
        lines.Add("");
        if (plan.Examples.Count == 0)
            lines.Add(Loc.T("review.batchNoNames", "No output names could be estimated."));
        else
        {
            lines.Add(Loc.T("review.batchExamples", "Output examples:"));
            foreach (var example in plan.Examples)
            {
                var line = $"{Display(example.Source)} → {Display(example.Output)}";
                if (example.Collision) line += " " + Loc.T("review.batchCollision", "(name already in use in this preview)");
                lines.Add(line);
            }
        }
        lines.Add("");
        if (skip is null)
            lines.Add(Loc.T("review.batchRules", "Nothing has run. Existing files stay. CtxDrop picks another name if needed. Final names and folders can differ."));
        else
        {
            lines.Add(Loc.F("review.conflictCount", "Output name conflicts: {0}. Files checked: {1} of {2}.",
                plan.ConflictCount, plan.Checked, plan.Selected));
            foreach (var conflict in plan.Conflicts)
                lines.Add($"{Display(conflict.Source)}  → {Display(conflict.Output)}");
            if (plan.ConflictCount > plan.Conflicts.Count)
                lines.Add(Loc.F("review.moreConflicts", "{0} more conflicts not shown.", plan.ConflictCount - plan.Conflicts.Count));
            lines.Add(Loc.T("review.conflictRules", "Existing files stay. Keep Both uses a new name. Skip Conflicts checks again when each file runs. A Skip run does not use a fallback folder or support Resume."));
        }
        var cancel = TaskDialogButton.Cancel;
        var page = new TaskDialogPage
        {
            Caption = "CtxDrop",
            Heading = Loc.T("review.batchHeading", "Review batch output"),
            Text = string.Join(Environment.NewLine, lines),
            Icon = TaskDialogIcon.Information,
            Buttons = { run, cancel },
            DefaultButton = cancel,
            AllowCancel = true,
        };
        if (skip is not null) page.Buttons.Insert(1, skip);
        if (choose is not null) page.Buttons.Insert(skip is null ? 1 : 2, choose);
        return page;
    }

    internal static string Display(string text)
    {
        // Bound one line in the native dialog. Keep the root and the filename visible.
        var clean = string.Concat(text.EnumerateRunes().Select(r =>
            Rune.GetUnicodeCategory(r) is UnicodeCategory.Control or UnicodeCategory.Format ? "�" : r.ToString()));
        var points = clean.EnumerateRunes().ToArray();
        return points.Length <= 110 ? clean :
            string.Concat(points.Take(25).Select(r => r.ToString())) + "…" +
            string.Concat(points.TakeLast(82).Select(r => r.ToString()));
    }
}
