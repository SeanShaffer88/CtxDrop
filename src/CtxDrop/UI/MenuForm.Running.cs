namespace CtxDrop.UI;

internal sealed partial class MenuForm
{
    string? _resultRunId;
    IReadOnlyList<CompletedOutputTransfer.OutputFile> _completedTransfer = [];

    // ── Running actions ──────────────────────────────────────────────────────────

    async void Execute(Row row)
    {
        if (_phase != Phase.Menu || _modal) return;
        if (row.Action is not { } action) return;
        try { await RunActionAsync(action, row.ExactTargets); }
        catch (Exception ex)
        {
            Log.Error($"Running {action.Id}", ex);
            ShowError(Loc.T("error.actionFailed", "That action failed"), ex.Message);
        }
    }

    async Task RunActionAsync(DropAction a, IReadOnlyList<InputItem>? exactTargets = null)
    {
        if (ActionSafetyGate.UiRefusal(a) is { } safetyRefusal)
        {
            ShowError(Loc.T("error.actionFailed", "That action failed"), safetyRefusal);
            return;
        }
        var targets = a.Targets(exactTargets ?? _items);
        if (targets.Count == 0) return;
        if (a.Id == TarBrowse.ActionId)
        {
            _modal = true;
            try
            {
                using var dialog = new TarBrowseDialog(targets[0]);
                dialog.ShowDialog(this);
            }
            catch (Exception)
            {
                // The archive inspection is not a job and its path or raw UI errors
                // must not be written to action diagnostics.
                ShowError(Loc.T("error.actionFailed", "That action failed"),
                    Loc.T("tarBrowse.refused", "Cannot inspect this TAR. Nothing was extracted."));
            }
            finally
            {
                _modal = false;
                if (!IsDisposed) _filter.Focus();
            }
            return;
        }
        if (a.Id == ZipSelection.ActionId)
        {
            using var dialog = new ZipSelectionDialog(targets[0], _settings);
            DialogResult result;
            _modal = true;
            try { result = dialog.ShowDialog(this); } finally { _modal = false; }
            if (result == DialogResult.OK && dialog.ConfirmedPlan is { } plan)
                await RunJobsAsync(ZipSelection.Action(plan), targets, new Dictionary<string,string>(),
                    allowOutputFallback: false, outputDirectory: plan.Directory);
            else if (!IsDisposed) _filter.Focus();
            return;
        }
        var changesOriginals = EffectLine.ChangesOriginals(a, RegistryById());
        var reviewBatch = BatchOutputReview.ShouldOffer(a, targets.Count, changesOriginals);
        bool ToolsReady()
        {
            if (_tools.Office is null && a.NeedsOffice) { ExplainOffice(); return false; }
            if (a.Id == LocalWhisper.TranscriptActionId && _tools.Ffmpeg is null)
                throw new ToolException("Speech extraction needs an existing local FFmpeg installation.");
            return _tools.Ffmpeg is not null || !targets.Any(a.NeedsFfmpeg) || PromptForFfmpeg();
        }
        // A canceled review must not install or configure a tool.
        if (!reviewBatch && !ToolsReady()) return;

        // Runs record themselves as recent in JobRunner (every surface passes through
        // it); instant actions run here instead, so they record at their own run point.
        var values = a.Params.ToDictionary(p => p.Key, p => p.Default);
        if (_settings.LastParams.TryGetValue(a.Id, out var last))
            foreach (var (k, v) in last) if (values.ContainsKey(k)) values[k] = v;

        if (a.Params.Count > 0)
        {
            using var dlg = new ParamDialog(a, values, targets.Count, _settings, Remember, reviewBatch);
            DialogResult res;
            _modal = true;
            try { res = dlg.ShowDialog(this); } finally { _modal = false; }
            Activate();
            if (res != DialogResult.OK) { _filter.Focus(); return; }
            values = dlg.Values;
            if (!reviewBatch) RememberValues();
        }

        void RememberValues()
        {
            var id = a.Id;
            var saved = SensitiveParameters.ForPersistence(a, values);
            _settings.LastParams[id] = saved;
            Remember(s => s.LastParams[id] = saved);
        }

        // Keep the existing destructive review separate from the no-write copy plan.
        if (changesOriginals && !ConfirmOriginals(a, targets))
        {
            _filter.Focus();
            return;
        }
        string? outputDirectory = null;
        bool skipExisting = false;
        if (reviewBatch)
        {
            var review = await ConfirmBatchOutputAsync(a, targets, values);
            if (!review.Accepted)
            {
                if (!IsDisposed) _filter.Focus();
                return;
            }
            outputDirectory = review.Directory;
            skipExisting = review.SkipExisting;
            if (IsDisposed || !ToolsReady()) return;
            if (a.Params.Count > 0) RememberValues();
        }

        if (a.Instant != null)
        {
            ActionLists.RecordRun(_settings, a.Id);
            a.Instant(targets);
            Close();
            return;
        }
        // A sample-capable action with a rest to decide on runs its first file
        // alone first; the sample step then offers the rest or ends the run.
        if (SampleFlow.ShouldOffer(a, targets.Count))
        {
            await RunSampleAsync(a, targets, values);
            return;
        }
        await RunJobsAsync(a, targets, values, outputDirectory: outputDirectory, skipExisting: skipExisting);
    }

    async Task<(bool Accepted, string? Directory, bool SkipExisting)> ConfirmBatchOutputAsync(DropAction action, List<InputItem> targets,
        IReadOnlyDictionary<string, string> values)
    {
        _modal = true;
        try
        {
            var ct = _inspectionCancellation.Token;
            var discovered = _items.Count;
            var truncated = _ingest?.Truncated == true;
            string? outputDirectory = null;
            while (true)
            {
                var settings = outputDirectory is null ? _settings : _settings.WithOutputDirectory(outputDirectory);
                var plan = await Task.Run(
                    () => BatchOutputReview.Describe(action, targets, discovered, truncated, settings, values, ct), ct);
                if (IsDisposed || Disposing || ct.IsCancellationRequested || _phase != Phase.Menu) return (false, null, false);
                var skip = Automation.CanSkipExisting(action) && plan.Checked > 0
                    ? new TaskDialogButton(Loc.T("review.skipConflicts", "Skip Conflicts")) : null;
                var run = new TaskDialogButton(skip is null ? Loc.T("review.run", "Run") : Loc.T("review.keepBoth", "Keep Both"));
                var choose = BatchOutputReview.CanChooseFolder(action)
                    ? new TaskDialogButton(Loc.T("review.batchChooseFolder", "Choose output folder…")) : null;
                var clicked = TaskDialog.ShowDialog(this, BatchOutputReview.Page(action, plan, run, choose, outputDirectory is not null, skip));
                if (clicked == run) return (true, outputDirectory, false);
                if (skip is not null && clicked == skip) return (true, outputDirectory, true);
                if (choose is null || clicked != choose || IsDisposed || Disposing) return (false, null, false);
                using var picker = new BatchOutputFolderDialog(outputDirectory);
                var selected = picker.ShowDialog(this);
                if (selected == DialogResult.OK) outputDirectory = picker.SelectedDirectory;
                else if (selected == DialogResult.Retry) outputDirectory = null;
            }
        }
        catch (OperationCanceledException) { return (false, null, false); }
        finally { _modal = false; }
    }

    /// <summary>The review step for an action that changes its original files: what it
    /// does (the same line the footer strip shows) and the files it will touch.</summary>
    bool ConfirmOriginals(DropAction a, List<InputItem> targets)
    {
        var run = new TaskDialogButton(Loc.T("review.run", "Run"));
        var names = targets.Take(12).Select(t => t.Name).ToList();
        var text = EffectLine.For(a, targets.Count, _settings.OutputLocation, RegistryById())
            + "\n\n" + string.Join("\n", names);
        if (targets.Count > names.Count)
            text += "\n" + Loc.F("watch.previewMore", "… and {0} more files", targets.Count - names.Count);
        var page = FileChangeConfirmation.Create(
            Loc.T("review.heading", "Change the original files?"), text, run);
        return ShowTask(page, out var clicked) && clicked == run;
    }

    /// <summary>Runs targets through the job pipeline. With <paramref name="finish"/>
    /// false the caller takes over when the jobs end (the sample step does); with
    /// <paramref name="append"/> the new job rows join the ones already listed
    /// (the sample's row stays for "Run the rest").</summary>
    async Task RunJobsAsync(DropAction a, List<InputItem> targets, IReadOnlyDictionary<string, string> values, string? resumeId = null, bool finish = true, bool append = false, bool allowOutputFallback = true, string? outputDirectory = null, bool skipExisting = false)
    {
        if (skipExisting && (!Automation.CanSkipExisting(a) || resumeId is not null))
            throw new InvalidOperationException("Skip Conflicts is only available for a fresh, supported per-file batch.");
        if (outputDirectory is not null &&
            (!BatchOutputReview.CanChooseFolder(a) || BatchOutputReview.ValidateFolder(outputDirectory) is null))
        {
            _pendingRemainder = null;
            ShowError(Loc.T("review.batchChooseFolder", "Choose output folder…"),
                Loc.T("review.batchInvalidFolder", "Choose an existing, regular local folder outside protected locations."));
            return;
        }
        var runSettings = outputDirectory is null ? _settings : _settings.WithOutputDirectory(outputDirectory);
        // A partial resume hands over the files it held back; take them now,
        // before anything can start a second run with a stale handover.
        var remainder = _pendingRemainder;
        _pendingRemainder = null;
        // Build the replacement before changing the phase. Do not trim the saved
        // queue before its atomic replacement succeeds.
        var queued = new PendingRun
        {
            Id = resumeId ?? Guid.NewGuid().ToString("N"),
            ActionId = a.Id,
            // The expanded target files, not the raw drop: a dropped folder must not be
            // expanded again at resume time, or the resumed run takes whatever the
            // folder holds then instead of the files this run started with. A resume's
            // held files ride along, so the saved run loses nothing if the app
            // closes mid-run; the cleanup below leaves it holding only them.
            Paths = remainder is null
                ? [.. targets.Select(t => t.Path)]
                : [.. targets.Select(t => t.Path).Union(remainder, StringComparer.OrdinalIgnoreCase)],
            Parameters = new Dictionary<string, string>(values),
            OutputDirectory = outputDirectory,
        };
        // A resumed menu may start only after the selected and held paths are
        // saved as one atomic replacement; on failure the old queue stays intact.
        bool savedResume = resumeId is not null && _phase == Phase.Menu;
        if (savedResume && (!PendingRuns.Save(queued) ||
            !JobRunner.TryPrepareRecoveryHistory(queued.Id, a, values, targets, runSettings)))
        {
            // The selected and held paths remain in the queue if the journal is
            // locked. Never start with an earlier Done/Failed verdict still recorded.
            ShowError(Loc.T("error.actionFailed", "That action failed"),
                Loc.T("resume.queueSaveFailed", "CtxDrop cannot save this run for recovery. Check the settings folder before trying again."));
            return;
        }
        if (!TryEnter(Phase.Running)) return;
        _resultRunId = null;
        _completedTransfer = [];
        // A Skip run must never resume with the default keep-both policy. It still
        // produces the normal undo receipt for each output that actually commits.
        _pendingRunId = skipExisting ? null : queued.Id;
        if (!savedResume && !skipExisting && !SensitiveParameters.HasSensitiveParameters(a) && !PendingRuns.Save(queued))
            Log.Error("The running action could not be added to the persistent queue.");
        TopMost = false;
        var groups = a.Mode == ActionMode.Batch
            ? [targets]
            : targets.Select(t => new List<InputItem> { t }).ToList();

        if (!append) _jobs.Clear();
        int offset = _jobs.Count;
        for (int i = 0; i < groups.Count; i++)
            _jobs.Add(new JobRow
            {
                Name = groups[i].Count == 1 ? groups[i][0].Name : Loc.N("count.files", groups[i].Count, "{0} file", "{0} files"),
                Index = offset + i, InputCount = groups[i].Count, BatchTotal = groups[i].Count,
                InputPath = groups[i].Count == 1 ? groups[i][0].Path : null,
                RunId = queued.Id,
            });

        _title.Text = Loc.ActionTitle(a, targets.Count);
        _bar.Value = 0;
        _bar.AccessibleName = Loc.T("a11y.jobsFinished", "Jobs finished");
        _bar.Visible = _jobs.Count > 1;
        SetFooter(Loc.T("footer.escCancel", "Esc to cancel"), (Loc.T("button.cancel", "Cancel"), () => RequestCancel()));
        SetListItems(_jobs);
        UpdateRunningSubtitle();
        Relayout();

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        if (skipExisting)
        {
            // A duplicate in this selection is offered to the first input in selection
            // order, not to whichever concurrent job first reserves the name.
            for (int i = 0; i < groups.Count; i++)
                await RunOneAsync(a, groups[i], values, _jobs[offset + i], ct, false, runSettings, skipExisting: true);
        }
        else
            await Task.WhenAll(groups.Select((g, i) => RunOneAsync(a, g, values, _jobs[offset + i], ct, allowOutputFallback && outputDirectory is null, runSettings)));
        if (_pendingRunId is { } pendingId)
        {
            // A partial resume leaves the saved run holding exactly the files
            // it held back (KeepOnly removes the entry when none are left);
            // any other run's saved entry is spent.
            if (remainder is not null) PendingRuns.KeepOnly(pendingId, remainder);
            else PendingRuns.Remove(pendingId);
        }
        // The result notice can use only this exact journal record, not the most
        // recent run (another window or a watcher may finish alongside it).
        _resultRunId = skipExisting ? null : queued.Id;
        _pendingRunId = null;
        if (finish) EnterDone();
    }

    async Task RunOneAsync(DropAction a, IReadOnlyList<InputItem> group, IReadOnlyDictionary<string, string> values, JobRow job, CancellationToken ct, bool allowOutputFallback, Settings runSettings, bool skipExisting = false)
    {
        var progress = new Progress<double>(_ =>
        {
            if (job.Finished || IsDisposed) return;
            if (!job.TryTransition(JobStatus.Running)) return;
            // Internal callbacks may be heartbeats, not measured work.
            InvalidateJob(job);
        });
        var batchProgress = new Progress<(int Completed, int Total, string? Current)>(v =>
        {
            if (job.Finished || IsDisposed) return;
            if (!job.TryTransition(JobStatus.Running)) return;
            job.BatchCompleted = v.Completed;
            job.BatchTotal = v.Total;
            job.CurrentItem = v.Current;
            InvalidateJob(job);
            UpdateRunningSubtitle();
        });
        var result = await _host.Runner.RunAsync(a, group, values, runSettings, _tools, progress, ct, batchProgress, _pendingRunId, allowOutputFallback, skipExisting: skipExisting);
        if (IsDisposed) return;
        job.Result = result;
        if (job.Status == JobStatus.Queued && result.Status != JobStatus.Canceled)
            job.TryTransition(JobStatus.Running);
        job.TryTransition(result.Status);
        InvalidateJob(job);
        UpdateOverall();
        UpdateRunningSubtitle();
    }

    void UpdateOverall()
    {
        _bar.Value = JobProgressFraction(_jobs.Count(j => j.Finished), _jobs.Count);
    }

    internal static double JobProgressFraction(int finished, int total) =>
        total <= 0 ? 0 : Math.Clamp(finished, 0, total) / (double)total;

    void UpdateRunningSubtitle()
    {
        if (_phase != Phase.Running) return;
        int done = _jobs.Count(j => j.Finished);
        int totalFiles = _jobs.Sum(j => Math.Max(1, j.InputCount));
        int doneFiles = _jobs.Sum(j => j.Finished ? Math.Max(1, j.InputCount) : j.BatchTotal > 1 ? j.BatchCompleted : 0);
        _sub.Text = Loc.F("run.progress", "{0} of {1} files · {2} of {3} jobs finished",
            doneFiles, totalFiles, done, _jobs.Count);
    }

    void EnterDone()
    {
        if (!TryEnter(Phase.Done)) return;
        _bar.Visible = false;
        int ok = _jobs.Count(j => j.Status == JobStatus.Done);
        int skipped = _jobs.Count(j => j.Status == JobStatus.Skipped);
        int failed = _jobs.Count(j => j.Status == JobStatus.Failed);
        int canceled = _jobs.Count(j => j.Status == JobStatus.Canceled);
        var outputs = Outputs();
        var clip = string.Join(Environment.NewLine, _jobs.Select(j => j.Result?.ClipboardText).OfType<string>());

        var parts = new List<string>();
        if (ok > 0) parts.Add(Loc.N("done.ok", ok, "{0} done", "{0} done"));
        if (outputs.Count > 0 && outputs.Count != ok)
            parts.Add(Loc.N("done.created", outputs.Count, "{0} file created", "{0} files created"));
        if (skipped > 0) parts.Add(Loc.N("count.skipped", skipped, "{0} skipped", "{0} skipped"));
        if (failed > 0) parts.Add(Loc.N("done.failed", failed, "{0} failed", "{0} failed"));
        if (canceled > 0) parts.Add(Loc.N("done.canceled", canceled, "{0} canceled", "{0} canceled"));
        if (_doneNote is { } note) { parts.Add(note); _doneNote = null; }
        if (clip.Length > 0)
        {
            try { ShellOps.CopyText(clip); parts.Add(Loc.T("done.copied", "copied to clipboard")); }
            catch (System.Runtime.InteropServices.ExternalException) { parts.Add(Loc.T("done.clipboardBusy", "the clipboard is busy, so CtxDrop did not copy")); }
        }

        _title.Text = failed > 0 ? Loc.T("done.errors", "Complete with errors") : canceled > 0 ? Loc.T("status.canceled", "Canceled") : Loc.T("status.done", "Done");
        _sub.Text = string.Join("  ·  ", parts);
        // Undo covers this run only, and only the batches it recorded as completed.
        var undoBatches = UndoNotice.BatchesForRun(_settings, _jobs.Select(j => j.Result).OfType<JobResult>());
        // Open outputs covers this run only, and only outputs a Done job left on disk.
        var openOutputs = OpenOutputsNotice.OutputsForRun(_jobs.Select(j => j.Result).OfType<JobResult>());
        _completedTransfer = CompletedOutputTransfer.Capture(_jobs.Select(job => job.Result).OfType<JobResult>());
        bool canRetry = failed > 0 && RetrySeedForResult() is not null;
        var buttons = new List<(string, Action)> { (Loc.T("button.close", "Close"), Close) };
        if (undoBatches.Count > 0)
            buttons.Add((Loc.T("button.undo", "&Undo"), () => UndoLastRun(undoBatches)));
        if (outputs.Count > 0)
            buttons.Add((outputs.Count == 1 ? Loc.T("button.copyPath", "Copy path") : Loc.T("button.copyPaths", "Copy paths"), CopyOutputs));
        // When no output survived, retry is the one useful action. For a mixed
        // result it belongs in the existing split menu, not another footer button.
        if (canRetry && openOutputs.Count == 0)
            buttons.Add((RetryFailedLabel(), RetryFailedResult));
        SetFooter(outputs.Count > 0 ? Loc.T("footer.done", "O folder  ·  C copy  ·  Esc close") : failed > 0 ? Loc.T("footer.failed", "Click a failed row for details") : Loc.T("footer.escClose", "Esc to close"), [.. buttons]);
        if (openOutputs.Count > 0) AddOpenOutputsButton(openOutputs, canRetry);
        _list.Invalidate();
        Relayout();

        if (_closeWhenStopped) { Close(); return; }
        Announce(_title, _title.Text + (parts.Count > 0 ? ". " + _sub.Text : ""));
        // No auto-close while Undo or Open outputs is on offer: the window would be gone before the click.
        if (_settings.CloseWhenDone && failed == 0 && canceled == 0 && undoBatches.Count == 0 && openOutputs.Count == 0)
        {
            var timer = new System.Windows.Forms.Timer { Interval = 1500 };
            timer.Tick += (_, _) => { timer.Dispose(); if (!IsDisposed && _phase == Phase.Done) Close(); };
            timer.Start();
        }
    }

    /// <summary>Undoes the run this notice reports, after the same kind of confirm the
    /// Backups window asks for a delete. The restore is BackupStore's own — the path the
    /// Backups window and the CLI share — and its report lines replace the done text.
    /// The Undo button goes away with them: a batch restores once from here.</summary>
    void UndoLastRun(List<BackupBatch> batches)
    {
        var live = batches.Where(UndoNotice.CanUndo).ToList();
        if (live.Count == 0) return;
        var undo = new TaskDialogButton(Loc.T("button.undo", "&Undo"));
        var page = FileChangeConfirmation.Create(
            Loc.T("done.undoHeading", "Undo this run?"),
            Loc.F("done.undoText", "{0} · {1} in, {2} out\n\nCtxDrop restores the original files. It deletes the files that this run made.",
                live[0].ActionTitle, live.Sum(b => b.Inputs.Count), live.Sum(b => b.Outputs.Count)), undo);
        if (!ShowTask(page, out var clicked) || clicked != undo) return;

        var lines = new List<string>();
        try
        {
            foreach (var batch in live) lines.AddRange(BackupStore.Restore(batch));
        }
        catch (Exception ex)
        {
            Log.Error("Undo from the done notice failed", ex);
            _sub.Text = ex.Message; // the button stays, so the user can retry or use the Backups window
            return;
        }
        _resultRunId = null;
        _completedTransfer = [];
        _title.Text = Loc.T("done.undone", "Undone");
        _sub.Text = string.Join("  ·  ", lines);
        SetFooter(Loc.T("footer.escClose", "Esc to close"), (Loc.T("button.close", "Close"), Close));
        _list.Invalidate();
        Relayout();
    }

    List<string> Outputs() => _jobs
        .Where(job => job.Status == JobStatus.Done)
        .SelectMany(job => job.Result?.Outputs ?? []).ToList();

    static string RetryFailedLabel() => Loc.T("recent.retry", "&Retry failed files");
    static string RetryUnavailableText() =>
        Loc.T("done.retryUnavailable", "These files cannot be retried now. Drop the files again.");

    PendingRun? RetrySeedForResult()
    {
        if (_resultRunId is not { } id) return null;
        // A resumed journal can contain older failures the current menu did not
        // run. The immediate retry may act only on failures that this result shows.
        var shownFailures = _jobs.Where(job => job.RunId == id && job.Status == JobStatus.Failed)
            .Select(job => job.InputPath).OfType<string>().ToHashSet(PathIdentity.Comparer);
        if (shownFailures.Count == 0) return null;
        var run = RunHistory.Load().FirstOrDefault(record => record.Id == id);
        var (current, _) = SettingsStore.Load();
        return current.LoadFailed ? null
            : FailedRunRetry.Seed(run, _actions.FirstOrDefault(action => action.Id == run?.ActionId), current,
                shownFailures: shownFailures);
    }

    void RetryFailedResult()
    {
        if (_phase != Phase.Done) return;
        if (RetrySeedForResult() is not { } seed)
        {
            _sub.Text = RetryUnavailableText();
            Announce(_sub, _sub.Text);
            return;
        }
        // Respect the existing focus-loss preference. The retry is a separate
        // run and never takes the original run's id or recovery records.
        _host.OpenMenu(seed.Paths, null, resumeRun: seed, autoResume: true);
    }

    string[] CompletedTransferPaths() => CompletedOutputTransfer.Revalidate(_completedTransfer);

    static string TransferUnavailableText() =>
        Loc.T("done.transferUnavailable", "No completed local files are available to copy.");

    void CopyCompletedFiles()
    {
        var paths = CompletedTransferPaths();
        if (paths.Length == 0) { _sub.Text = TransferUnavailableText(); return; }
        try
        {
            using var copy = new MemoryStream([1, 0, 0, 0]);
            Clipboard.SetDataObject(CompletedOutputTransfer.CopyData(paths, copy), copy: true,
                retryTimes: 10, retryDelay: 100);
            _sub.Text = Loc.T("done.copied", "copied to clipboard");
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            _sub.Text = Loc.T("done.clipboardBusy", "the clipboard is busy, so CtxDrop did not copy");
        }
        Announce(_sub, _sub.Text);
    }

    void DragCompletedFiles(Control source)
    {
        var paths = CompletedTransferPaths();
        if (paths.Length == 0) { _sub.Text = TransferUnavailableText(); return; }
        var oldModal = _modal;
        var formDrop = AllowDrop;
        var listDrop = _list.AllowDrop;
        _modal = true; // focus can leave the popup while a drop target accepts the files
        try
        {
            AllowDrop = false; // do not feed the result notice its own outputs
            _list.AllowDrop = false;
            using var copy = new MemoryStream([1, 0, 0, 0]);
            source.DoDragDrop(CompletedOutputTransfer.CopyData(paths, copy), DragDropEffects.Copy);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            _sub.Text = TransferUnavailableText();
        }
        finally
        {
            _modal = oldModal;
            if (!IsDisposed)
            {
                AllowDrop = formDrop;
                _list.AllowDrop = listDrop;
            }
        }
    }

    /// <summary>Adds the Open outputs button to the done footer, after SetFooter has
    /// placed the plain buttons. The button is a split button: a narrow arrow section
    /// at its right edge opens a menu for output actions and a mixed result's retry.
    /// The main button still opens on click and can drag ordinary local outputs.</summary>
    void AddOpenOutputsButton(List<string> openOutputs, bool canRetry)
    {
        // The footer flows right to left, so the arrow goes in first and lands at
        // the main button's right edge. Its tab stop still follows the main button.
        Button arrow = null!;
        arrow = Theme.MakeButton("▾", _fSmall ?? Font, (_, _) => ShowOpenMenu(arrow, openOutputs));
        arrow.TabIndex = _buttons.Controls.Count + 1;
        arrow.AccessibleName = Loc.T("done.moreOutputActions", "More result actions");
        if (canRetry) arrow.AccessibleDescription = RetryFailedLabel().Replace("&", "");
        _tip.SetToolTip(arrow, canRetry ? arrow.AccessibleDescription : arrow.AccessibleName);
        _buttons.Controls.Add(arrow);
        bool dragged = false;
        var main = Theme.MakeButton(Loc.T("button.openOutputs", "&Open outputs"), _fSmall ?? Font, (_, _) =>
        {
            if (!dragged) OpenOutputs();
        });
        if (_completedTransfer.Count > 0)
        {
            main.AccessibleDescription = Loc.T("done.dragOutputs", "Drag completed files to another app, or select Open outputs.");
            _tip.SetToolTip(main, main.AccessibleDescription);
            Point? start = null;
            main.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) start = e.Location; };
            main.MouseUp += (_, _) => start = null;
            main.MouseCaptureChanged += (_, _) => { if (!main.Capture) start = null; };
            main.MouseMove += (_, e) =>
            {
                if (start is not { } down || e.Button != MouseButtons.Left) return;
                var distance = SystemInformation.DragSize;
                var threshold = new Rectangle(down.X - distance.Width / 2, down.Y - distance.Height / 2,
                    distance.Width, distance.Height);
                if (threshold.Contains(e.Location)) return;
                start = null;
                dragged = true;
                main.Capture = false;
                try { DragCompletedFiles(main); }
                finally
                {
                    // OLE completes the mouse gesture. Clear the click guard after
                    // any pending button message; keyboard activation stays intact.
                    if (!main.IsDisposed && main.IsHandleCreated) main.BeginInvoke(() => dragged = false);
                }
            };
        }
        main.TabIndex = _buttons.Controls.Count - 1;
        _buttons.Controls.Add(main);
        if (_fSmall != null) StyleFooterButtons();
        // Join the two sections: no gap on the sides that face each other, and the
        // arrow keeps only the room its glyph needs.
        main.Margin = new Padding(main.Margin.Left, main.Margin.Top, 0, main.Margin.Bottom);
        arrow.Margin = new Padding(0, arrow.Margin.Top, arrow.Margin.Right, arrow.Margin.Bottom);
        arrow.Padding = new Padding(S(2), 0, S(2), 0);
    }

    void ShowOpenMenu(Control anchor, List<string> outputs)
    {
        var menu = new ContextMenuStrip { Renderer = new ThemedMenuRenderer() };
        if (_jobs.Any(job => job.Status == JobStatus.Failed) && RetrySeedForResult() is not null)
            menu.Items.Add(RetryFailedLabel(), null, (_, _) => RetryFailedResult());
        if (CompletedTransferPaths().Length > 0)
            menu.Items.Add(Loc.T("done.copyOutputFiles", "Copy completed files"), null, (_, _) => CopyCompletedFiles());
        if (menu.Items.Count > 0) menu.Items.Add(new ToolStripSeparator());
        var pins = ProgramPins.Clean(_settings.PinnedPrograms);
        foreach (var pin in pins)
        {
            var p = pin;
            // A pin name is user data: a doubled & shows as text, not a mnemonic.
            menu.Items.Add(p.Name.Replace("&", "&&"), null, (_, _) => OpenInProgram(p, outputs));
        }
        // Open With keeps its single-file rule: it is offered only for a one-file run.
        var openWith = OpenOutputsNotice.OpenWithTarget(outputs);
        if (openWith != null)
        {
            if (menu.Items.Count > 0) menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Loc.T("menu.openWith", "Open &with…"), null, (_, _) => ShellOps.OpenWith(openWith));
        }
        if (menu.Items.Count > 0) menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Loc.T("menu.pinProgram", "Pin a &program…"), null, (_, _) => PinProgram());
        if (pins.Count > 0)
        {
            var remove = new ToolStripMenuItem(Loc.T("menu.removePin", "&Remove a pin"));
            foreach (var pin in pins)
            {
                var p = pin;
                remove.DropDownItems.Add(p.Name.Replace("&", "&&"), null, (_, _) => RemovePin(p));
            }
            menu.Items.Add(remove);
        }
        _modal = true;
        menu.Closed += (_, _) => { _modal = false; BeginInvoke(menu.Dispose); };
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    void OpenInProgram(PinnedProgram pin, List<string> outputs)
    {
        var args = ProgramPins.ArgsFor(outputs);
        if (args.Count == 0) return;
        try { ShellOps.StartProgram(pin.Exe, args); }
        catch (Exception ex)
        {
            Log.Error("Opening a pinned program failed", ex);
            _sub.Text = ex.Message;
        }
    }

    void PinProgram()
    {
        using var dlg = new OpenFileDialog
        {
            Title = Loc.T("menu.pinProgram", "Pin a &program…").Replace("&", "").TrimEnd('…'),
            Filter = "Programs (*.exe)|*.exe",
            CheckFileExists = true,
        };
        DialogResult result;
        _modal = true;
        try { result = dlg.ShowDialog(this); }
        finally { _modal = false; }
        if (result != DialogResult.OK) return;

        var pins = ProgramPins.Clean(_settings.PinnedPrograms);
        switch (ProgramPins.TryAdd(pins, dlg.FileName))
        {
            case ProgramPins.AddResult.Added: SavePins(pins); break;
            case ProgramPins.AddResult.NotExe: _sub.Text = Loc.T("done.pinNotExe", "That file is not a program. Choose an .exe file."); break;
            case ProgramPins.AddResult.Duplicate: _sub.Text = Loc.T("done.pinDuplicate", "That program is already pinned."); break;
            case ProgramPins.AddResult.Full: _sub.Text = Loc.F("done.pinFull", "The pin list is full ({0}). Remove a pin first.", ProgramPins.MaxPins); break;
        }
    }

    void RemovePin(PinnedProgram pin)
    {
        var pins = ProgramPins.Clean(_settings.PinnedPrograms);
        pins.RemoveAll(p => string.Equals(p.Exe, pin.Exe, StringComparison.OrdinalIgnoreCase));
        SavePins(pins);
    }

    void SavePins(List<PinnedProgram> pins)
    {
        _settings.PinnedPrograms = pins;
        if (SettingsStore.Update(s => s.PinnedPrograms = pins) is { } why) _sub.Text = why;
    }

    void OpenOutputs()
    {
        var target = OpenOutputsNotice.TargetFor(
            OpenOutputsNotice.OutputsForRun(_jobs.Select(j => j.Result).OfType<JobResult>()));
        if (target is null) return;
        if (target.Kind == OpenOutputsNotice.TargetKind.RevealFile) ShellOps.Reveal(target.Path);
        else ShellOps.OpenFolder(target.Path);
    }

    void CopyOutputs()
    {
        var outputs = Outputs();
        if (outputs.Count == 0) return;
        ShellOps.CopyText(string.Join(Environment.NewLine, outputs));
        _sub.Text = Loc.N("done.copiedPaths", outputs.Count, "Copied {0} path", "Copied {0} paths");
    }

    bool RequestCancel()
    {
        if (_phase != Phase.Running || _cts is null) return true;
        if (_fileOperationActive) { _cts.Cancel(); return true; }
        int active = _jobs.Count(j => !j.Finished);
        var page = new TaskDialogPage
        {
            Caption = "CtxDrop",
            Heading = Loc.N("stop.heading", active, "Stop {0} job?", "Stop {0} jobs?"),
            Text = Loc.T("stop.text", "CtxDrop deletes the output files that are not complete. It keeps the files that are complete."),
            Buttons = { new TaskDialogButton(Loc.T("button.stop", "Stop")) { Tag = true }, TaskDialogButton.Cancel },
            Icon = TaskDialogIcon.Warning,
            AllowCancel = true,
        };
        if (!ShowTask(page, out var clicked) || clicked.Tag is not true) return false;
        _cts.Cancel();
        _sub.Text = Loc.T("run.stopping", "CtxDrop stops the jobs…");
        return true;
    }
}
