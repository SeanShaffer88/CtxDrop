using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using CtxDrop.UI;

namespace CtxDrop.Tests;

public sealed class OffscreenBatchTheoryAttribute : TheoryAttribute
{
    public OffscreenBatchTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("CTXDROP_OFFSCREEN_NATIVE_TESTS") != "1")
            Skip = "Run this test with the off-screen Windows desktop harness.";
    }
}

[Collection("Native menu focus")]
public sealed class BatchOutputReviewNativeTests
{
    [OffscreenBatchTheory]
    [InlineData(false, "normal")]
    [InlineData(true, "normal")]
    [InlineData(false, "skip")]
    [InlineData(false, "keep")]
    public async Task Desktop_menu_cancel_does_not_save_options_or_queue_and_confirm_runs_the_exact_subset(bool chooseFolder, string policy)
    {
        Assert.True(AppPaths.Portable); // tests run beside the copied test-only marker
        using var data = new TestDir();
        var alpha = data.File("alpha.txt", "keep alpha\nremove alpha\n");
        var beta = data.File("beta.txt", "keep beta\nremove beta\n");
        var binary = data.File("other.bin", [0, 1, 2, 3]);
        var savedOutput = Path.Combine(data.Path, "output");
        bool conflict = policy != "normal", skip = policy == "skip";
        string actionId = conflict ? "text.txt.html" : "text.filterlines";
        var output = chooseFolder ? Directory.CreateDirectory(Path.Combine(data.Path, "this run")).FullName : savedOutput;
        if (conflict) Directory.CreateDirectory(output);
        string existing = Path.Combine(output, conflict ? "alpha.html" : "alpha_filtered.txt");
        if (chooseFolder || conflict) File.WriteAllText(existing, "keep existing output");
        string outputAlpha = conflict ? (skip ? "alpha.html" : "alpha_2.html") : chooseFolder ? "alpha_filtered_2.txt" : "alpha_filtered.txt";
        string outputBeta = conflict ? "beta.html" : "beta_filtered.txt";
        void AssertNoOutputs()
        {
            if (!conflict) Assert.False(Directory.Exists(savedOutput));
            if (chooseFolder || conflict) Assert.Equal([existing], Directory.GetFiles(output));
        }
        var baseline = ReadState();
        var language = Loc.Current;

        using var stop = new CancellationTokenSource();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string diagnostic = "starting";
        var sta = new Thread(() =>
        {
            try
            {
                var desktop = new StringBuilder(256);
                Assert.True(GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), 2,
                    desktop, desktop.Capacity * sizeof(char), out _) && desktop.ToString().StartsWith("aitools-test-", StringComparison.Ordinal),
                    "Use the aitools off-screen Windows desktop runner; this test must not take desktop focus.");
                diagnostic = "private desktop confirmed";
                Application.EnableVisualStyles();
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                var settings = new Settings
                {
                    Hotkey = "off", FileClick = new() { Enabled = false }, CloseOnFocusLoss = false,
                    OutputLocation = "folder", OutputFolder = savedOutput, PluginDirectory = "",
                    BackupDirectory = Path.Combine(data.Path, "backups"), MaxParallelJobs = 1,
                    LastParams = new() { ["text.filterlines"] = new() { ["find"] = "not-committed" } },
                };
                Assert.True(SettingsStore.TrySave(settings));
                var before = ReadState();
                diagnostic = "loading menu";
                Loc.Apply("en");
                using var host = new AppHost(settings);
                host.OpenMenu([alpha, beta, binary], null);
                using var menu = Assert.Single(Application.OpenForms.OfType<MenuForm>());

                void Pump(Func<bool> condition)
                {
                    var clock = Stopwatch.StartNew();
                    while (!condition())
                    {
                        stop.Token.ThrowIfCancellationRequested();
                        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(12),
                            "Timed out waiting for the desktop menu: " + diagnostic +
                            "; output=" + (Directory.Exists(output) ? string.Join(",", Directory.GetFiles(output).Select(Path.GetFileName)) : "(absent)") +
                            "; pending=" + PendingRuns.Load().Count);
                        Application.DoEvents();
                        Thread.Sleep(10);
                    }
                }

                ToolStripMenuItem? FindAction()
                {
                    var strip = Assert.Single(menu.Controls.OfType<MenuStrip>());
                    return Leaves(strip.Items).FirstOrDefault(leaf => leaf.Tag is ActionMenuLeaf
                        { Action.Id: var id } && id == actionId);
                }
                Pump(() => FindAction() != null);
                diagnostic = "leaf located";

                string? stage = conflict ? "review" : null;
                Exception? error = null;
                bool reviewClosed = false;
                bool execute = false;
                using var timer = new System.Windows.Forms.Timer { Interval = 100 };
                timer.Tick += (_, _) =>
                {
                    try
                    {
                        stop.Token.ThrowIfCancellationRequested();
                        if (Application.OpenForms.OfType<ParamDialog>().SingleOrDefault() is { } parameters
                            && stage is null)
                        {
                            var input = Flatten(parameters).OfType<TextBox>().Single(c =>
                                c.AccessibleName == "Text to find");
                            input.Text = "keep";
                            diagnostic = "submitted params";
                            stage = "review";
                            Flatten(parameters).OfType<Button>().Single(b => b.Text == "Review files").PerformClick();
                        }
                        else if (stage == "review" && chooseFolder && FindNativeReview() is { Choose: not 0 } firstReview)
                        {
                            AssertNoOutputs();
                            stage = "pick";
                            Assert.True(PostMessage(firstReview.Choose, 0x00f5, 0, 0));
                        }
                        else if (stage == "pick" && Application.OpenForms.OfType<BatchOutputFolderDialog>().SingleOrDefault() is { } picker)
                        {
                            var path = Flatten(picker).OfType<TextBox>().Single();
                            var use = Flatten(picker).OfType<Button>().Single(x => x.Text == "Use folder");
                            string bad = Path.Combine(data.Path, "not created");
                            path.Text = bad;
                            use.PerformClick();
                            Assert.Contains(Flatten(picker).OfType<Label>(), x => x.Text.StartsWith("Choose an existing", StringComparison.Ordinal));
                            Assert.False(Directory.Exists(bad));
                            path.Text = output;
                            stage = "revised";
                            use.PerformClick();
                        }
                        else if (stage is "review" or "revised" && FindNativeReview() is { } dialog)
                        {
                            diagnostic = "review found";
                            AssertNoOutputs();
                            Assert.Equal(before, ReadState());
                            diagnostic = execute ? "clicked Run" : "clicked Cancel";
                            stage = "dismiss";
                            // Native button click in this dialog only; no global key or pointer input.
                            if (conflict) Assert.NotEqual(0, dialog.Skip);
                            if (execute && skip) Assert.True(PostMessage(dialog.Skip, 0x00f5, 0, 0));
                            else Click(dialog, execute);
                        }
                        else if (stage == "dismiss" && FindNativeReview() is null)
                        {
                            reviewClosed = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                        if (FindNativeReview() is { } dialog) Click(dialog, false);
                        else if (Application.OpenForms.OfType<BatchOutputFolderDialog>().SingleOrDefault() is { } picker) picker.Close();
                        else Application.OpenForms.OfType<ParamDialog>().SingleOrDefault()?.Close();
                    }
                };
                timer.Start();
                FindAction()!.PerformClick();
                Pump(() => reviewClosed || error != null);
                if (error != null) throw error;
                AssertNoOutputs();
                Assert.Equal(before, ReadState());
                Assert.Equal("not-committed", SettingsStore.Load().Settings.LastParams["text.filterlines"]["find"]);

                stage = conflict ? "review" : null;
                reviewClosed = false;
                execute = true;
                FindAction()!.PerformClick();
                Pump(() => error != null ||
                    File.Exists(Path.Combine(output, outputAlpha)) &&
                    File.Exists(Path.Combine(output, outputBeta)) &&
                    !PendingRuns.Load().Any(r => r.ActionId == actionId && r.Paths.Contains(alpha)));
                if (error != null) throw error;
                Assert.True(reviewClosed || stage == "dismiss");
                string[] expected = conflict ? (skip ? ["alpha.html", "beta.html"] : ["alpha.html", "alpha_2.html", "beta.html"])
                    : chooseFolder ? ["alpha_filtered.txt", "alpha_filtered_2.txt", "beta_filtered.txt"] : ["alpha_filtered.txt", "beta_filtered.txt"];
                Assert.Equal(expected,
                    Directory.GetFiles(output).Select(Path.GetFileName).Order(StringComparer.Ordinal));
                if (!skip) Assert.Contains("keep alpha", File.ReadAllText(Path.Combine(output, outputAlpha)));
                if (!conflict) Assert.DoesNotContain("remove alpha", File.ReadAllText(Path.Combine(output, outputAlpha)));
                if (conflict) Assert.Equal("keep existing output", File.ReadAllText(existing));
                if (skip) Assert.DoesNotContain(RunHistory.Load(), r => r.Files.Any(f => f.InputPath == alpha));
                var savedSettings = SettingsStore.Load().Settings;
                Assert.Equal(savedOutput, savedSettings.OutputFolder);
                Assert.Equal(savedOutput, settings.OutputFolder);
                if (chooseFolder)
                {
                    Assert.False(Directory.Exists(savedOutput));
                    Assert.Equal("keep existing output", File.ReadAllText(existing));
                    Assert.Contains(RunHistory.Load(), run => run.ActionId == "text.filterlines" && run.OutputDir == output);

                    // Resume a synthetic queue entry through the actual desktop menu.
                    timer.Stop();
                    menu.Close();
                    var gamma = data.File("gamma.txt", "keep gamma\nremove gamma\n");
                    var pending = new PendingRun
                    {
                        ActionId = "text.filterlines", Paths = [gamma],
                        Parameters = new() { ["find"] = "keep" }, OutputDirectory = output,
                    };
                    Assert.True(PendingRuns.Save(pending));
                    var restored = Assert.Single(PendingRuns.Load(), r => r.Id == pending.Id);
                    Assert.Equal(output, restored.OutputDirectory);
                    host.OpenMenu([gamma], null, resumeRun: restored, autoResume: true);
                    using var resumedMenu = Assert.Single(Application.OpenForms.OfType<MenuForm>());
                    diagnostic = "continuing an explicit folder";
                    string resumed = Path.Combine(output, "gamma_filtered.txt");
                    Pump(() => File.Exists(resumed) && !PendingRuns.Load().Any(r => r.Id == pending.Id));
                    Assert.Contains("keep gamma", File.ReadAllText(resumed));
                    Assert.False(Directory.Exists(savedOutput));
                }
                Assert.Equal(conflict ? "not-committed" : "keep", SettingsStore.Load().Settings.LastParams["text.filterlines"]["find"]);
                Assert.Equal("keep alpha\nremove alpha\n", File.ReadAllText(alpha));
                Assert.Equal("keep beta\nremove beta\n", File.ReadAllText(beta));
                finished.TrySetResult();
            }
            catch (Exception ex) { finished.TrySetException(ex); }
        }) { IsBackground = true };
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        try
        {
            try { await finished.Task.WaitAsync(TimeSpan.FromSeconds(35)); }
            catch (TimeoutException) { throw new Xunit.Sdk.XunitException("Native UI test stalled at " + diagnostic); }
            Assert.True(sta.Join(3000));
        }
        finally
        {
            stop.Cancel();
            if (sta.Join(3000))
            {
                Loc.Apply(language);
                Restore(AppPaths.ConfigFile, baseline.Config);
                Restore(AppPaths.QueueFile, baseline.Queue);
                Restore(AppPaths.HistoryFile, baseline.History);
            }
        }
    }

    [OffscreenBatchTheory]
    [InlineData("later")]
    [InlineData("retry")]
    [InlineData("locked")]
    public async Task Missing_history_requires_explicit_retry_and_failed_queue_save_does_not_run(string mode)
    {
        Assert.True(AppPaths.Portable);
        using var data = new TestDir();
        string source = data.File("resume.txt", "keep resume\nremove resume\n");
        string output = Path.Combine(data.Path, "resume_filtered.txt");
        var baseline = ReadState();
        var language = Loc.Current;
        using var stop = new CancellationTokenSource();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sta = new Thread(() =>
        {
            FileStream? queueLock = null;
            try
            {
                var desktop = new StringBuilder(256);
                Assert.True(GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), 2,
                    desktop, desktop.Capacity * sizeof(char), out _) && desktop.ToString().StartsWith("aitools-test-", StringComparison.Ordinal));
                Application.EnableVisualStyles();
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                var settings = new Settings
                {
                    Hotkey = "off", FileClick = new() { Enabled = false }, CloseOnFocusLoss = false,
                    OutputLocation = "beside", PluginDirectory = "",
                    BackupDirectory = Path.Combine(data.Path, "backups"), MaxParallelJobs = 1,
                };
                Assert.True(SettingsStore.TrySave(settings));
                Loc.Apply("en");
                var pending = new PendingRun
                {
                    ActionId = "text.filterlines", Paths = [source],
                    Parameters = new() { ["find"] = "keep" },
                };
                Assert.True(PendingRuns.Save(pending));
                Assert.DoesNotContain(RunHistory.Load(), entry => entry.Id == pending.Id);
                string before = Read(AppPaths.QueueFile)!;
                using var host = new AppHost(settings);
                int stage = 0;
                bool staleOutput = false;
                bool lockedHistory = false;
                string? originalHistory = null;
                Exception? error = null;
                using var timer = new System.Windows.Forms.Timer { Interval = 100 };
                nint Button(string text)
                {
                    nint found = 0;
                    EnumThreadWindows(GetCurrentThreadId(), (dialog, _) =>
                    {
                        if (WinText(dialog) != "CtxDrop") return true;
                        EnumChildWindows(dialog, (child, _) =>
                        {
                            if (WinText(child) == text) found = child;
                            return found == 0;
                        }, 0);
                        return found == 0;
                    }, 0);
                    return found;
                }
                string retryLabel = Loc.T("resume.resumeRetry", "Continue and try the uncertain files again");
                string laterLabel = Loc.T("resume.later", "Later");
                timer.Tick += (_, _) =>
                {
                    try
                    {
                        stop.Token.ThrowIfCancellationRequested();
                        if (stage == 0 && Button(retryLabel) is var retry && retry != 0)
                        {
                            Assert.Equal(0, Button(Loc.T("resume.resume", "Continue")));
                            Assert.Equal(before, Read(AppPaths.QueueFile));
                            if (staleOutput) Assert.Equal("externally changed output", File.ReadAllText(output));
                            else Assert.False(File.Exists(output));
                            if (mode == "locked") queueLock = new FileStream(
                                lockedHistory ? AppPaths.HistoryFile : AppPaths.QueueFile, FileMode.Open, FileAccess.Read, FileShare.Read);
                            stage = 1;
                            Assert.True(PostMessage(mode == "later" || staleOutput ? Button(laterLabel) : retry, 0x00f5, 0, 0));
                        }
                        else if (stage == 1 && mode == "locked" && Button("OK") is var ok && ok != 0)
                        {
                            Assert.False(File.Exists(output));
                            queueLock!.Dispose(); queueLock = null;
                            if (lockedHistory)
                            {
                                Assert.Equal(originalHistory, Read(AppPaths.HistoryFile));
                                var queued = Assert.Single(PendingRuns.Load(), row => row.Id == pending.Id);
                                Assert.Equal([source], queued.Paths);
                            }
                            else Assert.Equal(before, Read(AppPaths.QueueFile));
                            stage = 2;
                            Assert.True(PostMessage(ok, 0x00f5, 0, 0));
                        }
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                        var close = Button(laterLabel); if (close == 0) close = Button("OK");
                        if (close != 0) PostMessage(close, 0x00f5, 0, 0);
                    }
                };
                timer.Start();
                host.OpenMenu([source], null, resumeRun: pending, autoResume: false);
                using var menu = Assert.Single(Application.OpenForms.OfType<MenuForm>());
                var clock = Stopwatch.StartNew();
                while (error is null && !(mode switch
                {
                    "later" => stage == 1 && Button(retryLabel) == 0,
                    "locked" => stage == 2 && Button("OK") == 0,
                    _ => stage == 1 && File.Exists(output) && !PendingRuns.Load().Any(entry => entry.Id == pending.Id),
                }))
                {
                    stop.Token.ThrowIfCancellationRequested();
                    Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), "Recovery dialog or action stalled.");
                    Application.DoEvents(); Thread.Sleep(10);
                }
                if (error is not null) throw error;
                timer.Stop();
                if (mode == "retry")
                {
                    Assert.Contains("keep resume", File.ReadAllText(output));
                    var completed = Assert.Single(RunHistory.Load(), entry => entry.Id == pending.Id);
                    Assert.Single(Assert.Single(completed.Files).OutputStamps!);
                    // A committed output modified outside the app must not be retried by ordinary resume.
                    menu.Close();
                    File.WriteAllText(output, "externally changed output");
                    Assert.True(PendingRuns.Save(pending));
                    before = Read(AppPaths.QueueFile)!;
                    var historyBefore = Read(AppPaths.HistoryFile);
                    string[] filesBefore = Directory.GetFiles(data.Path).Order(StringComparer.Ordinal).ToArray();
                    staleOutput = true;
                    stage = 0;
                    timer.Start();
                    host.OpenMenu([source], null, resumeRun: pending, autoResume: false);
                    using var staleMenu = Assert.Single(Application.OpenForms.OfType<MenuForm>());
                    clock.Restart();
                    while (error is null && !(stage == 1 && Button(retryLabel) == 0))
                    {
                        stop.Token.ThrowIfCancellationRequested();
                        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), "Modified-output recovery dialog stalled.");
                        Application.DoEvents(); Thread.Sleep(10);
                    }
                    if (error is not null) throw error;
                    timer.Stop();
                    Assert.Equal(before, Read(AppPaths.QueueFile));
                    Assert.Equal(historyBefore, Read(AppPaths.HistoryFile));
                    Assert.Equal(filesBefore, Directory.GetFiles(data.Path).Order(StringComparer.Ordinal));
                    Assert.Equal("externally changed output", File.ReadAllText(output));
                }
                else
                {
                    Assert.False(File.Exists(output));
                    Assert.Equal(before, Read(AppPaths.QueueFile));
                    Assert.DoesNotContain(RunHistory.Load(), entry => entry.Id == pending.Id);
                    if (mode == "locked")
                    {
                        // A second resume with a real prior, uncertain journal record.
                        // The queue is writable this time, but the history cannot be replaced.
                        menu.Close();
                        var action = ActionRegistry.Create(settings).Single(row => row.Id == pending.ActionId);
                        RunHistory.JobStarted(pending.Id, action, pending.Parameters, null, [Make.Item(source, data.Path)]);
                        originalHistory = Read(AppPaths.HistoryFile);
                        Assert.NotNull(originalHistory);
                        Assert.Equal(RunFileState.Uncertain, Assert.Single(Assert.Single(RunHistory.Load(),
                            row => row.Id == pending.Id).Files).State);
                        lockedHistory = true;
                        stage = 0;
                        timer.Start();
                        host.OpenMenu([source], null, resumeRun: pending, autoResume: false);
                        using var journalMenu = Assert.Single(Application.OpenForms.OfType<MenuForm>());
                        clock.Restart();
                        while (error is null && !(stage == 2 && Button("OK") == 0))
                        {
                            stop.Token.ThrowIfCancellationRequested();
                            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), "Locked history recovery dialog stalled.");
                            Application.DoEvents(); Thread.Sleep(10);
                        }
                        if (error is not null) throw error;
                        timer.Stop();
                        Assert.Equal(originalHistory, Read(AppPaths.HistoryFile));
                        Assert.Equal([source], Assert.Single(PendingRuns.Load(), row => row.Id == pending.Id).Paths);
                        Assert.False(File.Exists(output));
                        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(AppPaths.HistoryFile)!, "runs.json.*.tmp"));
                    }
                }
                Assert.Equal("keep resume\nremove resume\n", File.ReadAllText(source));
                finished.TrySetResult();
            }
            catch (Exception ex) { finished.TrySetException(ex); }
            finally { queueLock?.Dispose(); }
        }) { IsBackground = true };
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        try
        {
            await finished.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(sta.Join(3000));
        }
        finally
        {
            stop.Cancel();
            if (sta.Join(3000))
            {
                Loc.Apply(language);
                Restore(AppPaths.ConfigFile, baseline.Config);
                Restore(AppPaths.QueueFile, baseline.Queue);
                Restore(AppPaths.HistoryFile, baseline.History);
            }
        }
    }

    [OffscreenBatchTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Zip_selection_members_are_reviewed_without_persistent_retry(bool execute)
    {
        DemandOwnedZipTestDesktop();
        using var data = new TestDir();
        var source = Path.Combine(data.Path, "selected.zip");
        using (var archive = System.IO.Compression.ZipFile.Open(source, System.IO.Compression.ZipArchiveMode.Create))
            foreach (var (name, text) in new[] { ("folder/", ""), ("folder/keep.txt", "keep bytes"), ("folder/skip.txt", "skip bytes"), ("alpha.txt", "alpha bytes") })
            {
                var entry = archive.CreateEntry(name, System.IO.Compression.CompressionLevel.NoCompression);
                entry.ExternalAttributes = 0;
                using var writer = entry.Open(); writer.Write(Encoding.UTF8.GetBytes(text));
            }
        byte[] original = File.ReadAllBytes(source);
        string output = Directory.CreateDirectory(Path.Combine(data.Path, "output")).FullName;
        string result = Path.Combine(output, "selected_selected");
        (string? Config, string? Queue, string? History)? baseline = null; string? language = null;
        using var stop = new CancellationTokenSource();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string diagnostic = "starting ZIP review";
        var sta = new Thread(() =>
        {
            try
            {
                DemandOwnedZipTestDesktop();
                baseline = ReadState(); language = Loc.Current;
                Application.EnableVisualStyles();
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                Loc.Apply("en");
                var settings = new Settings { Hotkey = "off", FileClick = new() { Enabled = false }, CloseOnFocusLoss = false,
                    OutputLocation = "folder", OutputFolder = output, PluginDirectory = "", BackupDirectory = Path.Combine(data.Path, "backups"), MaxParallelJobs = 1 };
                Assert.True(SettingsStore.TrySave(settings));
                var before = ReadState();
                using var host = new AppHost(settings);
                host.OpenMenu([source], null);
                using var menu = Assert.Single(Application.OpenForms.OfType<MenuForm>());
                ToolStripMenuItem? FindAction() => Leaves(Assert.Single(menu.Controls.OfType<MenuStrip>()).Items)
                    .FirstOrDefault(leaf => leaf.Tag is ActionMenuLeaf { Action.Id: ZipSelection.ActionId });
                void Pump(Func<bool> condition)
                {
                    var clock = Stopwatch.StartNew();
                    while (!condition())
                    {
                        stop.Token.ThrowIfCancellationRequested();
                        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), "ZIP review timeout: " + diagnostic);
                        Application.DoEvents(); Thread.Sleep(10);
                    }
                }
                Pump(() => FindAction() is not null);
                Assert.NotNull(FindAction());
                string stage = "review"; Exception? error = null;
                using var timer = new System.Windows.Forms.Timer { Interval = 100 };
                timer.Tick += (_, _) =>
                {
                    try
                    {
                        stop.Token.ThrowIfCancellationRequested();
                        var dialog = Application.OpenForms.OfType<ZipSelectionDialog>().SingleOrDefault();
                        if (stage == "review" && dialog is not null)
                        {
                            var list = Assert.Single(Flatten(dialog).OfType<ListView>());
                            if (list.Items.Count != 4) return; // async read must finish before interacting
                            diagnostic = "loaded four validated members";
                            var search = Assert.Single(Flatten(dialog).OfType<TextBox>(), c => c.AccessibleName == "Filter ZIP members");
                            var destination = Assert.Single(Flatten(dialog).OfType<TextBox>(), c => c.AccessibleName == "Existing output folder");
                            var review = Assert.Single(Flatten(dialog).OfType<Button>(), b => b.Text.StartsWith("Review extraction", StringComparison.Ordinal));
                            var cancel = Assert.Single(Flatten(dialog).OfType<Button>(), b => b.Text == "Cancel");
                            var choose = Assert.Single(Flatten(dialog).OfType<Button>(), b => b.Text.StartsWith("Choose folder", StringComparison.Ordinal));
                            Assert.Equal("ZIP members", list.AccessibleName);
                            Assert.Equal(output, destination.Text);
                            Assert.False(review.Enabled);
                            foreach (Control c in new Control[] { search, list, destination, review, cancel, choose })
                            {
                                Assert.True(c.Visible && c.TabStop);
                                Assert.True(dialog.ClientRectangle.Contains(dialog.RectangleToClient(c.RectangleToScreen(c.ClientRectangle))), "Control clipped: " + c.AccessibleName);
                            }
                            search.Focus(); Assert.True(search.Focused);
                            search.Text = "folder"; Assert.Equal(3, list.Items.Count);
                            Assert.Single(list.Items.Cast<ListViewItem>(), row => row.Text == "folder").Checked = true;
                            Assert.Equal(3, list.CheckedItems.Count); Assert.True(review.Enabled);
                            search.Text = "skip"; Assert.Single(list.Items.Cast<ListViewItem>()).Checked = false;
                            search.Text = "alpha"; Assert.Single(list.Items.Cast<ListViewItem>()).Checked = true;
                            search.Text = "";
                            Assert.Equal(new[] { "alpha.txt", "folder/keep.txt" }, list.CheckedItems.Cast<ListViewItem>().Select(r => r.Text).Order(StringComparer.Ordinal));
                            Assert.Equal(before, ReadState()); Assert.Empty(Directory.GetFileSystemEntries(output));
                            diagnostic = "selected two files and opened review"; stage = "confirm";
                            review.PerformClick();
                        }
                        else if (stage == "confirm" && FindZipConfirmation() is { } confirmation)
                        {
                            Assert.Empty(Directory.GetFileSystemEntries(output)); Assert.Equal(before, ReadState());
                            diagnostic = execute ? "confirming selected files" : "canceling selected files";
                            stage = "dismiss";
                            Assert.True(PostMessage(execute ? confirmation.Ok : confirmation.Cancel, 0x00f5, 0, 0));
                        }
                        else if (stage == "dismiss" && FindZipConfirmation() is null)
                        {
                            if (!execute && dialog is not null)
                                Assert.Single(Flatten(dialog).OfType<Button>(), b => b.Text == "Cancel").PerformClick();
                            stage = "done";
                        }
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                        if (FindZipConfirmation() is { } confirmation) PostMessage(confirmation.Cancel, 0x00f5, 0, 0);
                        else Application.OpenForms.OfType<ZipSelectionDialog>().SingleOrDefault()?.Close();
                    }
                };
                timer.Start(); FindAction()!.PerformClick();
                Pump(() => error != null || stage == "done" && (execute ?
                    File.Exists(Path.Combine(result, "alpha.txt")) && RunHistory.Load().Any(r => r.ActionId == ZipSelection.ActionId && r.Files.Any(f => f.InputPath == source && f.State == RunFileState.Done)) :
                    !Application.OpenForms.OfType<ZipSelectionDialog>().Any()));
                if (error != null) throw error;
                timer.Stop();
                Assert.Equal(original, File.ReadAllBytes(source));
                Assert.DoesNotContain(PendingRuns.Load(), r => r.ActionId == ZipSelection.ActionId);
                if (execute)
                {
                    Assert.Equal(new[] { result }, Directory.GetFileSystemEntries(output));
                    Assert.Equal(new[] { "alpha.txt", "folder\\keep.txt" }, Directory.GetFiles(result, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(result, f)).Order(StringComparer.Ordinal));
                    Assert.Equal("alpha bytes", File.ReadAllText(Path.Combine(result, "alpha.txt")));
                    Assert.Equal("keep bytes", File.ReadAllText(Path.Combine(result, "folder", "keep.txt")));
                    Assert.True(Assert.Single(RunHistory.Load(), r => r.ActionId == ZipSelection.ActionId && r.Files.Any(f => f.InputPath == source)).RequiresPrivateInput);
                }
                else { Assert.Empty(Directory.GetFileSystemEntries(output)); Assert.Equal(before, ReadState()); }
                finished.TrySetResult();
            }
            catch (Exception ex) { finished.TrySetException(ex); }
        }) { IsBackground = true };
        sta.SetApartmentState(ApartmentState.STA); sta.Start();
        try { await finished.Task.WaitAsync(TimeSpan.FromSeconds(30)); Assert.True(sta.Join(3000)); }
        catch (TimeoutException) { throw new Xunit.Sdk.XunitException("Native ZIP dialog stalled: " + diagnostic); }
        finally
        {
            stop.Cancel();
            if (sta.Join(3000) && baseline is { } saved && language is not null) { DemandOwnedZipTestDesktop(); Loc.Apply(language); Restore(AppPaths.ConfigFile, saved.Config); Restore(AppPaths.QueueFile, saved.Queue); Restore(AppPaths.HistoryFile, saved.History); }
        }
    }


    static void DemandOwnedZipTestDesktop()
    {
        var desktop = new StringBuilder(256);
        Assert.True(GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), 2,
            desktop, desktop.Capacity * sizeof(char), out _) && desktop.ToString().StartsWith("aitools-test-", StringComparison.Ordinal),
            "Use the private off-screen Windows desktop; do not take visible desktop focus.");
        var temp = new DirectoryInfo(Path.GetFullPath(Path.GetTempPath()));
        var root = temp.Parent;
        var app = new DirectoryInfo(Path.GetFullPath(AppPaths.ExeDir));
        Assert.True(root is not null && root.Name.StartsWith("ctxdrop-native-batch-", StringComparison.Ordinal) &&
            temp.Name == "temp" && app.Name == "app" && app.Parent?.FullName == root.FullName &&
            File.Exists(Path.Combine(app.FullName, "CtxDrop.portable")) && AppPaths.PortableAppsDataDir is null &&
            new DirectoryInfo(AppPaths.ConfigDir).FullName.TrimEnd(Path.DirectorySeparatorChar) == app.FullName.TrimEnd(Path.DirectorySeparatorChar) &&
            new DirectoryInfo(AppPaths.LocalDir).FullName.TrimEnd(Path.DirectorySeparatorChar) == app.FullName.TrimEnd(Path.DirectorySeparatorChar) &&
            new[] { root, temp, app }.All(d => (d.Attributes & FileAttributes.ReparsePoint) == 0),
            "The native ZIP cases must use the harness-owned portable scratch copy.");
    }
    static (nint Ok, nint Cancel)? FindZipConfirmation()
    {
        (nint Ok, nint Cancel)? found = null;
        EnumThreadWindows(GetCurrentThreadId(), (dialog, _) =>
        {
            if (WinText(dialog) != "Confirm selected ZIP extraction") return true;
            nint ok = 0, cancel = 0;
            EnumChildWindows(dialog, (child, _) =>
            {
                var text = WinText(child).Replace("&", "");
                if (text == "OK") ok = child;
                if (text == "Cancel") cancel = child;
                return true;
            }, 0);
            if (ok != 0 && cancel != 0) found = (ok, cancel);
            return found is null;
        }, 0);
        return found;
    }

    static (string? Config, string? Queue, string? History) ReadState() =>
        (Read(AppPaths.ConfigFile), Read(AppPaths.QueueFile), Read(AppPaths.HistoryFile));

    static string? Read(string path) => File.Exists(path) ? Convert.ToHexString(File.ReadAllBytes(path)) : null;

    static void Restore(string path, string? value)
    {
        if (value is null) File.Delete(path);
        else File.WriteAllBytes(path, Convert.FromHexString(value));
    }

    static IEnumerable<ToolStripMenuItem> Leaves(ToolStripItemCollection items)
    {
        foreach (var item in items.OfType<ToolStripMenuItem>())
        {
            if (item.Tag is ActionMenuLeaf) yield return item;
            foreach (var leaf in Leaves(item.DropDownItems)) yield return leaf;
        }
    }

    static IEnumerable<Control> Flatten(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var control in Flatten(child)) yield return control;
        }
    }

    sealed record NativeReview(nint Run, nint Cancel, nint Choose, nint Skip);

    static void Click(NativeReview dialog, bool run) =>
        Assert.True(PostMessage(run ? dialog.Run : dialog.Cancel, 0x00f5, 0, 0)); // BM_CLICK

    static NativeReview? FindNativeReview()
    {
        NativeReview? found = null;
        EnumThreadWindows(GetCurrentThreadId(), (dialog, _) =>
        {
            if (WinText(dialog) != "CtxDrop") return true;
            nint cancel = 0;
            nint run = 0, choose = 0, skip = 0;
            EnumChildWindows(dialog, (child, _) =>
            {
                var label = WinText(child);
                if (label is "Run" or "Keep Both") run = child;
                if (label == "Cancel") cancel = child;
                if (label == "Choose output folder…") choose = child;
                if (label == "Skip Conflicts") skip = child;
                return true;
            }, 0);
            if (run != 0 && cancel != 0) found = new(run, cancel, choose, skip);
            return found is null;
        }, 0);
        return found;
    }

    static string WinText(nint window)
    {
        var text = new StringBuilder(8192);
        GetWindowText(window, text, text.Capacity);
        return text.ToString();
    }

    delegate bool EnumWindow(nint window, nint param);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern nint GetThreadDesktop(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformation(
        nint handle, int index, StringBuilder information, int bytes, out int needed);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread, EnumWindow callback, nint param);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(nint root, EnumWindow callback, nint param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(nint window, StringBuilder text, int max);
    [DllImport("user32.dll")] static extern bool PostMessage(nint window, uint message, nint wparam, nint lparam);
}
