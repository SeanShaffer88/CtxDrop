using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using CtxDrop.UI;

namespace CtxDrop.Tests;

public sealed class OffscreenBatchFactAttribute : FactAttribute
{
    public OffscreenBatchFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("CTXDROP_OFFSCREEN_NATIVE_TESTS") != "1")
            Skip = "Run this test with the off-screen Windows desktop harness.";
    }
}

[Collection("Native menu focus")]
public sealed class BatchOutputReviewNativeTests
{
    [OffscreenBatchFact]
    public async Task Desktop_menu_cancel_does_not_save_options_or_queue_and_confirm_runs_the_exact_subset()
    {
        Assert.True(AppPaths.Portable); // tests run beside the copied test-only marker
        using var data = new TestDir();
        var alpha = data.File("alpha.txt", "keep alpha\nremove alpha\n");
        var beta = data.File("beta.txt", "keep beta\nremove beta\n");
        var binary = data.File("other.bin", [0, 1, 2, 3]);
        var output = Path.Combine(data.Path, "output");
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
                    OutputLocation = "folder", OutputFolder = output, PluginDirectory = "",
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
                        { Action.Id: "text.filterlines" });
                }
                Pump(() => FindAction() != null);
                diagnostic = "leaf located";

                string? stage = null;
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
                        else if (stage == "review" && FindNativeReview() is { } dialog)
                        {
                            diagnostic = "review found";
                            Assert.False(Directory.Exists(output));
                            Assert.Equal(before, ReadState());
                            diagnostic = execute ? "clicked Run" : "clicked Cancel";
                            stage = "dismiss";
                            // Native button click in this dialog only; no global key or pointer input.
                            Click(dialog, execute);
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
                        else Application.OpenForms.OfType<ParamDialog>().SingleOrDefault()?.Close();
                    }
                };
                timer.Start();
                FindAction()!.PerformClick();
                Pump(() => reviewClosed || error != null);
                if (error != null) throw error;
                Assert.False(Directory.Exists(output));
                Assert.Equal(before, ReadState());
                Assert.Equal("not-committed", SettingsStore.Load().Settings.LastParams["text.filterlines"]["find"]);

                stage = null;
                reviewClosed = false;
                execute = true;
                FindAction()!.PerformClick();
                Pump(() => error != null ||
                    File.Exists(Path.Combine(output, "alpha_filtered.txt")) &&
                    File.Exists(Path.Combine(output, "beta_filtered.txt")) &&
                    !PendingRuns.Load().Any(r => r.ActionId == "text.filterlines" && r.Paths.Contains(alpha)));
                if (error != null) throw error;
                Assert.True(reviewClosed || stage == "dismiss");
                Assert.Equal(["alpha_filtered.txt", "beta_filtered.txt"], Directory.GetFiles(output).Select(Path.GetFileName).Order());
                Assert.Contains("keep alpha", File.ReadAllText(Path.Combine(output, "alpha_filtered.txt")));
                Assert.DoesNotContain("remove alpha", File.ReadAllText(Path.Combine(output, "alpha_filtered.txt")));
                Assert.Equal("keep", SettingsStore.Load().Settings.LastParams["text.filterlines"]["find"]);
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

    sealed record NativeReview(nint Run, nint Cancel);

    static void Click(NativeReview dialog, bool run) =>
        Assert.True(PostMessage(run ? dialog.Run : dialog.Cancel, 0x00f5, 0, 0)); // BM_CLICK

    static NativeReview? FindNativeReview()
    {
        NativeReview? found = null;
        EnumThreadWindows(GetCurrentThreadId(), (dialog, _) =>
        {
            if (WinText(dialog) != "CtxDrop") return true;
            nint cancel = 0;
            nint run = 0;
            EnumChildWindows(dialog, (child, _) =>
            {
                var label = WinText(child);
                if (label == "Run") run = child;
                if (label == "Cancel") cancel = child;
                return true;
            }, 0);
            if (run != 0 && cancel != 0) found = new(run, cancel);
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
