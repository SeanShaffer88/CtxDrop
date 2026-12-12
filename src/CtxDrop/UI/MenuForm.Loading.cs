namespace CtxDrop.UI;

internal sealed partial class MenuForm
{
    // ── Loading ──────────────────────────────────────────────────────────────────

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            var raw = _raw;
            var inspectionToken = _inspectionCancellation.Token;
            var (settings, warning, tools, ingest, evidence, capabilities, fileSelection) = await Task.Run(() =>
            {
                var (s, w) = SettingsStore.Load();
                var t = new Tools(FfmpegLocator.Find(s), OfficeLocator.Find(s));
                var ing = PathIngest.Ingest(raw, s.MaxFolderFiles);
                Parallel.ForEach(ing.Items, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = inspectionToken }, Detector.Classify);
                return (s, w, t, ing, MenuContentEvidence.Inspect(ing.Items, inspectionToken), new CapabilityRegistry(s), ing.Items.Count > FileManagement.MaximumFiles ? new FileSelectionSnapshot([], ["File-management selection exceeds 5000 files."]) : FileManagement.Capture(ing.Items.Select(i => i.Path).ToArray(), _filePlatform, inspectionToken));
            }, inspectionToken);
            if (IsDisposed) return;
            _settings = settings;
            _settingsWarning = warning;
            _tools = tools;
            _ingest = ingest;
            _items = ingest.Items;
            _menuEvidence = evidence; _menuCapabilities = capabilities; _fileSelection = fileSelection;
            EnterMenu();
        }
        catch (OperationCanceledException) when (_inspectionCancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Log.Error("Inspecting dropped files failed", ex);
            if (IsDisposed || !TryEnter(Phase.Done)) return;
            _title.Text = Loc.T("menu.readFailed", "CtxDrop cannot read those files");
            _sub.Text = ex.Message;
            SetListItems([]);
            SetFooter(Loc.T("footer.escClose", "Esc to close"), (Loc.T("button.close", "Close"), Close));
            Relayout();
        }
    }

    void EnterMenu()
    {
        if (!TryEnter(Phase.Menu)) return;
        _actions = ActionRegistry.Create(_settings);
        // Favorites and recents name actions by id; one that left the registry drops out silently.
        var known = _actions.Select(a => a.Id).ToHashSet();
        _settings.PinnedActions = ActionLists.Prune(_settings.PinnedActions, known);
        _settings.RecentActions = ActionLists.Prune(_settings.RecentActions, known, ActionLists.MaxRecent);
        _title.Text = _items.Count == 1 ? ShortName(_items[0].Name) : _items.Count == 0 ? Loc.T("menu.nothing", "There are no files to use") : Loc.N("count.items", _items.Count, "{0} item", "{0} items");
        _sub.Text = Summary();
        var details = _ingest!.Problems.Concat(_items.Where(i => i.Note != null).Select(i => $"{i.Name}: {i.Note}")).Take(25).ToList();
        _tip.SetToolTip(_sub, details.Count > 0 ? string.Join(Environment.NewLine, details) : null);
        SetFooter(Loc.T("footer.menu", "↑↓ Enter  ·  1–9  ·  type to filter  ·  Esc"), (Loc.T("button.settings", "Settings"), OpenSettings), (Loc.T("button.manage", "&Manage…"), OpenManage));
        RebuildRows();
        Relayout();
        _filter.Focus();
        if (_resumeRun != null) BeginInvoke(() => { if (_autoResume) AutoResume(); else OfferResume(); });
        if (_preferredActionId is { } preferred)
            BeginInvoke(() =>
            {
                if (IsDisposed || _phase != Phase.Menu) return;
                var action = _actions.FirstOrDefault(a => a.Id == preferred);
                var targets = action is null ? [] : ActionMenuTree.Targets(action, _items, _menuEvidence);
                if (action is not null && targets.Count > 0)
                    Execute(new Row { Action = action, Count = targets.Count, ExactTargets = targets, Title = PartialTitle(action, targets.Count) });
                else _sub.Text = Loc.T("menu.mismatch", "The dropped action cannot use those files. Choose an action below.");
            });
    }

    void OfferResume()
    {
        if (_resumeRun is not { } pending || IsDisposed || _phase != Phase.Menu) return;
        _resumeRun = null;
        var action = _actions.FirstOrDefault(a => a.Id == pending.ActionId);
        var targets = action?.Targets(_items) ?? [];
        if (action is null || targets.Count == 0 || SensitiveParameters.HasSensitiveParameters(action))
        {
            var discard = new TaskDialogButton(Loc.T("resume.discardRun", "Delete saved run"));
            var page = new TaskDialogPage
            {
                Caption = "CtxDrop",
                Heading = Loc.T("resume.cantHeading", "CtxDrop cannot continue a saved run"),
                Text = action is not null && SensitiveParameters.HasSensitiveParameters(action)
                    ? Loc.T("param.privateNotice", "Private inputs are used for this run only. They are not saved in presets or a resume queue.")
                    : Loc.T("resume.cantText", "Its action is not available for these files now. You can delete the saved run. If you do not delete it, it stays in the queue."),
                Icon = TaskDialogIcon.Warning,
                Buttons = { discard, TaskDialogButton.Cancel },
            };
            if (ShowTask(page, out var clicked) && clicked == discard) PendingRuns.Remove(pending.Id);
            return;
        }

        // The journal knows what the interrupted run already proved, when it has a
        // record for this run: files done there are not run again, files that
        // changed are named, and files with no recorded result are retried only
        // when the user says so. A run with no record (saved before the journal
        // existed) resumes the way it always has.
        var record = RunHistory.Load().FirstOrDefault(r => r.Id == pending.Id);
        var plan = record is null ? null : ResumePlanner.Plan(targets.Select(t => t.Path), record);

        var discardRun = new TaskDialogButton(Loc.T("resume.discard", "Delete"));
        var later = new TaskDialogButton(Loc.T("resume.later", "Later"));
        var prompt = new TaskDialogPage
        {
            Caption = "CtxDrop",
            Heading = Loc.T("resume.heading", "Continue an action that did not complete?"),
            Icon = TaskDialogIcon.Information,
        };
        prompt.Buttons.Add(discardRun);
        prompt.Buttons.Add(later);

        if (plan is null)
        {
            var resume = new TaskDialogButton(Loc.T("resume.resume", "Continue"));
            prompt.Text = Loc.F("resume.text", "{0} · {1} files\n\nThe action can do again some work that it completed just before the app closed.", Loc.ActionTitle(action, targets.Count), targets.Count);
            prompt.Buttons.Insert(0, resume);
            if (!ShowTask(prompt, out var picked)) return;
            if (picked == discardRun) PendingRuns.Remove(pending.Id);
            else if (picked == resume)
            {
                // Files the action no longer takes stay in the saved run; only
                // the files that run leave it. The rewrite lands before the
                // run starts, so a crash during the run cannot lose them.
                var remainder = ResumePlanner.Remainder(pending.Paths, null, targets.Select(t => t.Path));
                PendingRuns.KeepOnly(pending.Id, remainder);
                RunSeeded(pending, action, targets, remainder);
            }
            return;
        }

        var lines = new List<string>
        {
            Loc.F("resume.textKnown", "{0} · {1} files\n\nThe saved results of the run show the work that remains.", Loc.ActionTitle(action, targets.Count), targets.Count),
        };
        if (plan.Skipped.Count > 0)
            lines.Add(Loc.N("resume.skipped", plan.Skipped.Count, "{0} file is complete. CtxDrop will skip it", "{0} files are complete. CtxDrop will skip them"));
        if (plan.Changed.Count > 0)
            lines.Add(Loc.N("resume.changed", plan.Changed.Count, "{0} file changed since the run", "{0} files changed since the run"));
        if (plan.Uncertain.Count > 0)
            lines.Add(Loc.N("resume.uncertain", plan.Uncertain.Count, "{0} file has no recorded result", "{0} files have no recorded result"));
        prompt.Text = string.Join("\n", lines);

        TaskDialogButton? resumePlanned = null, resumeRetry = null;
        if (plan.ToRun.Count > 0)
        {
            resumePlanned = new TaskDialogButton(Loc.T("resume.resume", "Continue"));
            prompt.Buttons.Insert(0, resumePlanned);
        }
        if (plan.Uncertain.Count > 0)
        {
            resumeRetry = new TaskDialogButton(Loc.T("resume.resumeRetry", "Continue and try the uncertain files again"));
            prompt.Buttons.Insert(resumePlanned is null ? 0 : 1, resumeRetry);
        }
        if (!ShowTask(prompt, out var selected)) return;
        if (selected == discardRun) { PendingRuns.Remove(pending.Id); return; }
        List<string>? chosen = null;
        if (resumePlanned is not null && selected == resumePlanned) chosen = [.. plan.ToRun];
        else if (resumeRetry is not null && selected == resumeRetry) chosen = [.. plan.ToRun, .. plan.Uncertain];
        if (chosen is null) return; // Later, or the dialog was closed
        var chosenSet = chosen.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var runTargets = targets.Where(t => chosenSet.Contains(t.Path)).ToList();
        if (runTargets.Count > 0)
        {
            // The files the user did not choose — the held uncertain files —
            // stay in the saved run. The rewrite lands before the run starts,
            // so a crash during the run cannot lose them; the run leaves
            // exactly this remainder behind when it ends.
            var remainder = ResumePlanner.Remainder(pending.Paths, plan, chosen);
            PendingRuns.KeepOnly(pending.Id, remainder);
            RunSeeded(pending, action, runTargets, remainder);
        }
    }

    /// <summary>A run the caller already decided on (a resume the user approved,
    /// a retry from the Recent runs page): it starts at once, with the saved
    /// action and parameters, and no prompt. A seed whose action no longer fits
    /// its files falls back to the resume prompt, which explains why.</summary>
    void AutoResume()
    {
        if (_resumeRun is not { } pending || IsDisposed || _phase != Phase.Menu) return;
        var action = _actions.FirstOrDefault(a => a.Id == pending.ActionId);
        var targets = action?.Targets(_items) ?? [];
        if (action is null || targets.Count == 0 || SensitiveParameters.HasSensitiveParameters(action)) { OfferResume(); return; }
        _resumeRun = null;
        RunSeeded(pending, action, targets);
    }

    /// <summary>Runs a saved run's targets with its saved parameters over the
    /// action's defaults, under the saved run's own id — so the journal record
    /// and the queue entry both stay the same run. A <paramref name="remainder"/>
    /// names the saved run's files this run does not touch: they stay in the
    /// queue entry while the run works, and the entry is left holding exactly
    /// them when the run ends.</summary>
    void RunSeeded(PendingRun pending, DropAction action, List<InputItem> targets, IReadOnlyList<string>? remainder = null)
    {
        if (SensitiveParameters.HasSensitiveParameters(action)) return;
        var values = action.Params.ToDictionary(p => p.Key, p => p.Default);
        foreach (var (key, value) in pending.Parameters)
            if (values.ContainsKey(key)) values[key] = value;
        _pendingRemainder = remainder;
        _ = RunJobsAsync(action, targets, values, pending.Id);
    }

    string Summary()
    {
        var parts = _items.GroupBy(i => i.Kind).OrderByDescending(g => g.Count())
            .Select(g => KindCount(g.Key, g.Count())).ToList();
        if (_items.Count > 0) parts.Add(Fmt.Bytes(_items.Sum(i => i.Size)));
        int missing = _ingest!.Problems.Count, unreadable = _items.Count(i => !i.Readable);
        if (missing > 0) parts.Add(Loc.N("count.skipped", missing, "{0} skipped", "{0} skipped"));
        if (unreadable > 0) parts.Add(Loc.N("count.unreadable", unreadable, "{0} unreadable", "{0} unreadable"));
        if (_ingest.Truncated) parts.Add(Loc.F("menu.truncated", "first {0} files only", _settings.MaxFolderFiles));
        return string.Join("  ·  ", parts);
    }

    static string KindCount(FileKind k, int n) => k switch
    {
        FileKind.Video => Loc.N("count.video", n, "{0} video", "{0} videos"),
        FileKind.Image => Loc.N("count.image", n, "{0} image", "{0} images"),
        FileKind.Audio => Loc.N("count.audio", n, "{0} audio file", "{0} audio files"),
        FileKind.Archive => Loc.N("count.archive", n, "{0} archive", "{0} archives"),
        FileKind.Text => Loc.N("count.text", n, "{0} text file", "{0} text files"),
        FileKind.Document => Loc.N("count.document", n, "{0} document", "{0} documents"),
        _ => Loc.N("count.other", n, "{0} other file", "{0} other files"),
    };

    void RebuildRows() => RebuildMenuTree();

    /// <summary>A long file name for the header: the middle goes, the start and the
    /// extension stay, so the name is still recognizable at a glance.</summary>
    static string ShortName(string name)
    {
        const int max = 36;
        if (name.Length <= max) return name;
        int tail = Math.Clamp(Path.GetExtension(name).Length + 8, 8, 14);
        return name[..(max - 1 - tail)] + "…" + name[^tail..];
    }

    /// <summary>The registry by id, for resolving chain steps in the effect line and
    /// the review step.</summary>
    Dictionary<string, DropAction> RegistryById() =>
        _actions.ToDictionary(a => a.Id, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The footer's strip in the menu phase: what the marked action will do, in one
    /// sentence, before it runs. It replaces the key hints while the menu is up (the
    /// hints live on in the rows' number badges); other phases set their own footer.
    /// </summary>
    void UpdateEffectLine()
    {
        if (_phase != Phase.Menu) return;
        var row = _list.SelectedItem as Row;
        var effect = row?.Action is { } a
            ? EffectLine.For(a, row.Count, _settings.OutputLocation, RegistryById())
            : EffectLine.For(null, _items.Count, _settings.OutputLocation);
        var preview = row?.Action is { } selected ? OutputPreviewFor(selected) : null;
        _hint.Text = preview is null ? effect : effect + Environment.NewLine + preview;
        _tip.SetToolTip(_hint, preview ?? "");
    }

    string? OutputPreviewFor(DropAction action)
    {
        // Private inputs are entered only in the run dialog; preview must not resolve or replay them.
        if (SensitiveParameters.HasSensitiveParameters(action)) return null;
        if (action.PlannedOutput is null) return null;
        var targets = action.Targets(_items);
        if (targets.Count == 0) return null;
        var input = targets[0];
        var values = action.Params.ToDictionary(p => p.Key, p => p.Default);
        if (_settings.LastParams.TryGetValue(action.Id, out var last))
            foreach (var (key, value) in last) if (values.ContainsKey(key)) values[key] = value;
        var resolved = Automation.ResolveParams(action, values);
        var planned = action.PlannedOutput(input, resolved);
        if (planned is null) return null;

        var dir = _settings.OutputLocation switch
        {
            "subfolder" => Path.Combine(input.Dir, _settings.SubfolderName),
            "folder" when !string.IsNullOrWhiteSpace(_settings.OutputFolder) =>
                Environment.ExpandEnvironmentVariables(_settings.OutputFolder),
            _ => input.Dir,
        };
        var outputName = OutputPlanner.PickFreeName(dir, planned.Value.Stem, planned.Value.Ext,
            path => File.Exists(path) || Directory.Exists(path) || OutputPlanner.IsReserved(path));
        return Loc.F("preview.output", "Save to: {0} | Example: {1} | If the name is in use, CtxDrop adds _2, _3", dir, Path.GetFileName(outputName));
    }

    string PartialTitle(DropAction action, int acceptedCount) => acceptedCount < _items.Count
        ? Loc.F("menu.partialCount", "{0} {1} of {2} files", Loc.ActionTitle(action), acceptedCount, _items.Count)
        : Loc.ActionTitle(action, acceptedCount);

    static string? SkipDetailsFor(DropAction action, IReadOnlyList<InputItem> all, IReadOnlyList<InputItem> accepted)
    {
        var acceptedPaths = accepted.Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var skipped = all.Where(i => !acceptedPaths.Contains(i.Path)).ToList();
        if (skipped.Count == 0) return null;
        var details = skipped.Select(i => $"{i.Name}: {SkipReason(action, i)}");
        return Loc.F("menu.skippedDetails", "Skipped: {0}", string.Join("; ", details));
    }

    static string SkipReason(DropAction action, InputItem item)
    {
        if (!item.Readable) return Loc.T("menu.skipUnreadable", "CtxDrop cannot read the file");
        if (item.Size <= 0) return Loc.T("menu.skipEmpty", "file is empty");
        if (Sections.KindOf(action.Section) is { } kind && item.Kind != kind)
            return Loc.F("menu.skipKind", "not the expected {0} type", kind.ToString().ToLowerInvariant());
        return Loc.T("menu.skipUnsupported", "CtxDrop does not support this format or file state");
    }
    static bool Matches(DropAction a, string[] words)
    {
        return ActionIntentSearch.Matches(a, words);
    }
}
