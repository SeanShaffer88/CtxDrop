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
            var (settings, warning, tools, ingest) = await Task.Run(() =>
            {
                var (s, w) = SettingsStore.Load();
                var t = new Tools(FfmpegLocator.Find(s), OfficeLocator.Find(s));
                var ing = PathIngest.Ingest(raw, s.MaxFolderFiles);
                Parallel.ForEach(ing.Items, new ParallelOptions { MaxDegreeOfParallelism = 4 }, Detector.Classify);
                return (s, w, t, ing);
            });
            if (IsDisposed) return;
            _settings = settings;
            _settingsWarning = warning;
            _tools = tools;
            _ingest = ingest;
            _items = ingest.Items;
            EnterMenu();
        }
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
        if (_items.Count > 0)
            Announce(_title, _items.Count == 1 ? _items[0].Name : _title.Text);
        if (_resumeRun != null) BeginInvoke(() => { if (_autoResume) AutoResume(); else OfferResume(); });
        if (_preferredActionId is { } preferred)
            BeginInvoke(() =>
            {
                if (IsDisposed || _phase != Phase.Menu) return;
                Row? FindRow() => _list.Items.OfType<Row>().FirstOrDefault(r => r.Action?.Id == preferred && r.Selectable);
                var row = FindRow();
                // The start view is short: an action it leaves out is in the full list,
                // not a mismatch — swap views and look again before saying so.
                if (row is null && _startView) { _startView = false; RebuildRows(); row = FindRow(); }
                if (row != null) Execute(row);
                else _sub.Text = Loc.T("menu.mismatch", "The dropped action cannot use those files. Choose an action below.");
            });
    }

    void OfferResume()
    {
        if (_resumeRun is not { } pending || IsDisposed || _phase != Phase.Menu) return;
        _resumeRun = null;
        var action = _actions.FirstOrDefault(a => a.Id == pending.ActionId);
        var targets = action?.Targets(_items) ?? [];
        if (action is null || targets.Count == 0)
        {
            var discard = new TaskDialogButton(Loc.T("resume.discardRun", "Delete saved run"));
            var page = new TaskDialogPage
            {
                Caption = "CtxDrop",
                Heading = Loc.T("resume.cantHeading", "CtxDrop cannot continue a saved run"),
                Text = Loc.T("resume.cantText", "Its action is not available for these files now. You can delete the saved run. If you do not delete it, it stays in the queue."),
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
        if (action is null || targets.Count == 0) { OfferResume(); return; }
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

    void RebuildRows()
    {
        var words = _filter.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var rows = new List<Row>();
        if (_settingsWarning != null) rows.Add(new Row { Info = _settingsWarning, Warn = true });
        if (_items.Count == 0)
            rows.AddRange(_ingest!.Problems.Take(12).Select(p => new Row { Info = p, Warn = true }));

        int shortcut = 1;
        var hidden = _settings.HiddenActions.ToHashSet();
        var usable = _actions
            .Select(a => (Action: a, Accepted: a.Targets(_items)))
            .Where(x => x.Accepted.Count > 0 && Matches(x.Action, words) && (_showHidden || !hidden.Contains(x.Action.Id)))
            .ToList();
        void AddGroup(string header, int count, IEnumerable<(DropAction Action, List<InputItem> Accepted)> acts)
        {
            var list = acts.ToList();
            if (list.Count == 0) return;
            rows.Add(new Row { Header = header, Count = count });
            foreach (var (a, accepted) in list)
            {
                rows.Add(new Row
                {
                    Action = a,
                    Count = accepted.Count,
                    Title = PartialTitle(a, accepted.Count),
                    SkipDetails = SkipDetailsFor(a, _items, accepted),
                    Shortcut = shortcut <= 9 ? shortcut++ : 0,
                    FfmpegMissing = _tools.Ffmpeg is null && accepted.Any(a.NeedsFfmpeg),
                    OfficeMissing = _tools.Office is null && a.NeedsOffice,
                    Hidden = hidden.Contains(a.Id),
                });
            }
        }

        // The start view: a short list of pinned and suggested actions, then the row
        // that opens the full list. SuggestedActions does the picking; the favorites
        // keep their own header, the rest sit under Suggested.
        void AddStartRows()
        {
            var byTool = new Dictionary<Capability, bool>();
            bool IsReady(DropAction action, IReadOnlyList<InputItem> accepted)
            {
                if (_tools.Ffmpeg is null && accepted.Any(action.NeedsFfmpeg)) return false;
                if (_tools.Office is null && action.NeedsOffice) return false;
                if (action.Chain is not null) return false; // Steps can need different tools and output types.
                if (action.RequiredCapability == Capability.None) return true;
                // Poppler is a suite. Finding pdftotext alone does not make its other tools usable.
                if (action.Id == "doc.pdf.ocr" && ToolResolver.Resolve(Capability.Tesseract, _settings) is null)
                    return false;
                var sibling = action.Id switch
                {
                    "doc.pdf.merge" => "pdfunite.exe",
                    "doc.pdf.ocr" => "pdftoppm.exe",
                    _ => action.Descriptor?.ExeName,
                };
                if (sibling is not null)
                    return ToolResolver.ResolveSibling(action.RequiredCapability, _settings, sibling) is not null;
                if (!byTool.TryGetValue(action.RequiredCapability, out var ready))
                    byTool[action.RequiredCapability] = ready = ToolResolver.Resolve(action.RequiredCapability, _settings) is not null;
                return ready;
            }

            var picked = SuggestedActions.Pick(usable.Select(x => x.Action).ToList(), _items, _settings.PinnedActions, IsReady);
            var pinned = _settings.PinnedActions.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var favs = picked.Where(a => pinned.Contains(a.Id)).ToList();
            var rest = picked.Where(a => !pinned.Contains(a.Id)).ToList();
            if (favs.Count > 0)
            {
                rows.Add(new Row { Header = Loc.T("menu.favorites", "Favorites") });
                foreach (var a in favs) rows.Add(StartRow(a));
            }
            if (rest.Count > 0)
            {
                rows.Add(new Row { Header = Loc.T("menu.suggested", "Suggested") });
                foreach (var a in rest) rows.Add(StartRow(a));
            }
            if (usable.Count > picked.Count)
                rows.Add(new Row { AllActions = true, Title = Loc.T("menu.allActions", "All actions"), Shortcut = shortcut });

            Row StartRow(DropAction a)
            {
                var accepted = a.Targets(_items);
                return new Row
                {
                    Action = a,
                    Count = accepted.Count,
                    Title = PartialTitle(a, accepted.Count),
                    SkipDetails = SkipDetailsFor(a, _items, accepted),
                    Shortcut = shortcut <= 9 ? shortcut++ : 0,
                    FfmpegMissing = _tools.Ffmpeg is null && accepted.Any(x => a.NeedsFfmpeg(x)),
                    OfficeMissing = _tools.Office is null && a.NeedsOffice,
                    Hidden = hidden.Contains(a.Id),
                };
            }
        }

        if (_startView && words.Length == 0 && _items.Count > 0)
        {
            AddStartRows();
        }
        else
        {
            // Favorites come first, then the recent actions; neither group is repeated below.
            // An action can sit in both groups — it ran lately and the user pinned it.
            var top = new HashSet<string>();
            var favorites = _settings.PinnedActions.Select(id => usable.FirstOrDefault(x => x.Action.Id == id)).Where(x => x.Action != null).ToList();
            AddGroup(Loc.T("menu.favorites", "Favorites"), 0, favorites);
            foreach (var f in favorites) top.Add(f.Action.Id);
            var recents = _settings.RecentActions.Where(id => !top.Contains(id))
                .Select(id => usable.FirstOrDefault(x => x.Action.Id == id)).Where(x => x.Action != null).ToList();
            AddGroup(Loc.T("menu.recent", "Recent"), 0, recents);
            foreach (var r in recents) top.Add(r.Action.Id);

            // Saved chains follow, under their own header; a chain never repeats in its
            // section group below (its section is File, like any file action).
            var chainRows = usable.Where(x => x.Action.Chain != null && !top.Contains(x.Action.Id)).ToList();
            AddGroup(Loc.T("menu.chains", "Chains"), 0, chainRows);
            foreach (var c in chainRows) top.Add(c.Action.Id);

            foreach (var section in Sections.Ordered(_items))
            {
                var kind = Sections.KindOf(section);
                AddGroup(Loc.Section(section), kind is { } k ? _items.Count(i => i.Kind == k) : 0,
                    usable.Where(x => x.Action.Section == section && x.Action.Chain is null && !top.Contains(x.Action.Id)));
            }
        }
        if (_items.Count > 0 && !rows.Any(r => r.Selectable))
            rows.Add(new Row { Info = words.Length > 0 ? Loc.F("menu.noMatch", "No actions match “{0}”", _filter.Text.Trim()) : Loc.T("menu.noActions", "No actions for these files") });

        SetListItems(rows);
        var first = rows.FindIndex(r => r.Selectable);
        if (first >= 0) Select(first);
        UpdateEffectLine();
        if (IsHandleCreated && _phase == Phase.Menu) Relayout();
    }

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
        _hint.AccessibleName = _hint.Text;
        _tip.SetToolTip(_hint, _hint.Text);
    }

    string? OutputPreviewFor(DropAction action)
    {
        if (action.PlannedOutput is null) return null;
        var targets = action.Targets(_items);
        if (targets.Count == 0 || (action.Mode == ActionMode.Batch && targets.Count != 1)) return null;
        var input = targets[0];
        var values = action.Params.ToDictionary(p => p.Key, p => p.Default);
        if (_settings.LastParams.TryGetValue(action.Id, out var last))
            foreach (var (key, value) in last) if (values.ContainsKey(key)) values[key] = value;
        // The planner tests write access only when a job runs. The preview does not
        // make a directory or reserve a name; another job can take this name first.
        if (action.Mode == ActionMode.Batch && input.BaseDir != input.Dir) return null;
        try
        {
            var resolved = Automation.ResolveParams(action, values);
            if (action.PlannedOutput(input, resolved) is not { } planned) return null;
            var planner = new OutputPlanner(_settings);
            var dir = planner.ConfiguredDir(input.Dir);
            var outputName = planner.PreviewPath(dir, planned);
            return Loc.F("preview.output", "Expected folder: {0} | Example: {1} | The actual folder or name can change", dir, Path.GetFileName(outputName));
        }
        catch (Exception ex) when (ex is AutomationException or ToolException or ArgumentException or NotSupportedException)
        {
            Log.Error($"Could not preview output for {action.Id}", ex);
            return null; // Selecting an action must not fail because a preview cannot name the output.
        }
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
