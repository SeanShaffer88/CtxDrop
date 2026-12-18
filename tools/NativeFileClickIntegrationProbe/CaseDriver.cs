using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using CtxDrop.Core;

internal static class CaseDriver
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly Type HostType = typeof(Settings).Assembly.GetType("CtxDrop.UI.AppHost", true)!;
    static readonly MethodInfo SetFileClick = HostType.GetMethod("SetFileClick", Hidden)!;
    static readonly FieldInfo HookField = HostType.GetField("fileClickHook", Hidden)!;
    static readonly FieldInfo CancellationField = HostType.GetField("fileClickCancellation", Hidden)!;

    internal static int Run(ProbeReceipt receipt, string kind, string scenario, RuntimeManifest runtime, string receiptPath, string receiptSha, string runtimeSha)
    {
        Fixtures.Require(scenario is "positive-txt" or "positive-pdf" or "ordinary-click" or "extra-modifier" or "wrong-key" or "blank" or "directory" or "disabled" or "reconfigure" or "default-chord" or "legacy-chord", "Unknown live scenario.");
        Fixtures.Require(IntPtr.Size == 8 && InputLease.NativeInputSize == 40, "Windows x64 INPUT ABI mismatch.");
        string baseDir = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar);
        string cases = Path.Combine(receipt.Root, "cases") + Path.DirectorySeparatorChar;
        Fixtures.Require(baseDir.StartsWith(cases, StringComparison.OrdinalIgnoreCase), "Each run must use a fresh private runtime copy under the receipt's cases directory.");
        Fixtures.NoReparseAncestors(baseDir); Fixtures.Verify(receipt); InputLease.RequireNoUserKeys();
        Fixtures.Require(!File.Exists(Path.Combine(baseDir, "CtxDrop.portable")) && !File.Exists(Path.Combine(baseDir, "config.json")), "Use a fresh case copy without existing state.");
        using (new FileStream(Path.Combine(baseDir, "CtxDrop.portable"), FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        Fixtures.Require(AppPaths.Portable && Path.GetFullPath(AppPaths.ConfigFile) == Path.Combine(baseDir, "config.json"), "Private portable boundary failed.");
        var settings = new Settings { Hotkey = HotkeyChord.Off, CloseOnFocusLoss = false, Language = "en", WatchRules = [], FileClick = new() { Enabled = scenario != "disabled", Modifiers = 3, VirtualKey = scenario == "default-chord" ? 0u : scenario == "legacy-chord" ? 0x46u : 0x87u } };
        Fixtures.Require(SettingsStore.TrySave(settings), "Cannot save private settings.");
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        var evidence = new Dictionary<string, object?>
        {
            ["schema"] = "ctxdrop.live-file-click-case/1", ["source"] = runtime.Revision, ["surface"] = kind, ["scenario"] = scenario,
            ["status"] = "Running", ["inputInjected"] = false, ["physicalHardwareQualified"] = false, ["generationRaceIntegrationQualified"] = false,
            ["requestedInputs"] = 0, ["acceptedInputs"] = 0,
            ["setupUiActions"] = true, ["applicationProductVersion"] = FileVersionInfo.GetVersionInfo(typeof(Settings).Assembly.Location).ProductVersion,
            ["limitations"] = new[] { "SendInput qualification, not physical hardware or screen-reader certification.", "A naturally pending generation race is not forced or claimed.", "UIA timeout does not cancel a blocked COM provider; the scenario aborts and no second provider request starts." }
        };
        var hooks = new List<object>(); Exception? failure = null; bool completed = false;
        CancellationTokenSource? bootstrapLifetime = null;
        using var surface = ShellSurface.Open(receipt, kind);
        using var observer = new MouseReceipts(); // Installed before the actual production hook; receipt only.
        var host = (ApplicationContext)Activator.CreateInstance(HostType, Hidden, null, [settings], null)!;
        var ui = (Control)HostType.GetField("_ui", Hidden)!.GetValue(host)!;
        using var menus = new MenuShows();
        using var readyGate = new ProbeReadyGate(Path.GetFileName(baseDir));
        string setupPhase = "app_host_start";
        if (HookField.GetValue(host) is { } initialHook) { RequireRunning(initialHook); hooks.Add(initialHook); }
        else Fixtures.Require(scenario == "disabled", "The real configured native hook did not start.");

        async Task Drive()
        {
            try
            {
                Fixtures.Require(SynchronizationContext.Current is WindowsFormsSynchronizationContext, "Real AppHost STA message pump is required.");
                setupPhase = "ready_publish";
                string readyPath = readyGate.Publish(baseDir, receiptPath, receiptSha, runtimeSha, runtime.Revision);
                Console.WriteLine("CASE_READY " + readyPath); Console.Out.Flush();
                setupPhase = "await_go"; await readyGate.Wait();
                if (kind == "Desktop" && !surface.IsForeground)
                {
                    bootstrapLifetime = new CancellationTokenSource();
                    var bootstrapToken = bootstrapLifetime.Token;
                    try
                    {
                    setupPhase = "desktop_bootstrap_observe";
                    surface.RequireVisibleView(); InputLease.RequireNoUserKeys();
                    var foreground = ShellSurface.CaptureForeground();
                    nint desktopRoot = surface.RootWindow;
                    Fixtures.Require(ShellSurface.AllowsDesktopBootstrap(kind, desktopRoot, surface.ProcessId, foreground), "Foreground is not an eligible Desktop Shell window.");
                    void RequireBootstrapState()
                    {
                        surface.RequireBootstrapForeground(foreground); InputLease.RequireNoUserKeys();
                        Fixtures.Require(surface.RootWindow == desktopRoot, "Desktop root changed before owned focus.");
                    }
                    var initial = await ViewObservation.Scan(surface);
                    RequireBootstrapState();
                    int index = ShellSurface.FindBootstrapFile(initial.Owned.Select(item => item.Name).ToArray(),
                        surface.Entries.Select(entry => (Path.GetFileName(entry.Path), entry.Kind)).ToArray());
                    var candidate = initial.Owned[index];
                    var file = surface.Entries.Single(entry => entry.Kind == "file" && Path.GetFileName(entry.Path) == candidate.Name);
                    surface.RequireUnoccluded(candidate.Center);
                    Fixtures.Require(await ViewObservation.AtPoint(surface, candidate.Center, candidate.RuntimeId), "Desktop bootstrap item identity changed.");
                    RequireBootstrapState(); surface.RequireUnoccluded(candidate.Center);
                    evidence["desktopBootstrap"] = GestureDiagnostics.BootstrapEvidence(foreground, file.Path, candidate.RuntimeId);
                    setupPhase = "desktop_bootstrap_focus";
                    await ViewObservation.SelectAndFocus(surface, candidate,
                        () => surface.RequireBootstrapNative(foreground, desktopRoot, candidate.Center), bootstrapToken);
                    surface.RequireForeground(); InputLease.RequireNoUserKeys();
                    Fixtures.Require(surface.RootWindow == desktopRoot, "Desktop root changed during owned focus.");
                    Fixtures.Require(surface.FocusedOwnedPath() == file.Path && surface.SoleSelectedOwnedPath() == file.Path, "Owned Desktop focus postcondition failed.");
                    evidence["desktopBootstrapSucceeded"] = true;
                    }
                    finally { bootstrapLifetime.Cancel(); }
                }
                setupPhase = "post_go_foreground"; surface.RequireForeground();
                var snapshot = await ViewObservation.Scan(surface);
                var map = new Dictionary<string, ItemPoint>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in snapshot.Owned)
                {
                    setupPhase = "map_item_before_focus"; surface.RequireForeground(); surface.RequireUnoccluded(item.Center); InputLease.RequireNoUserKeys();
                    await ViewObservation.SelectAndFocus(surface, item);
                    setupPhase = "map_item_after_focus"; surface.RequireForeground();
                    string? path = surface.FocusedOwnedPath();
                    Fixtures.Require(path is not null && map.TryAdd(path, item), "Owned UIA setup could not map one unique fixture item.");
                }
                var files = surface.Entries.Where(entry => entry.Kind == "file").ToArray();
                var target = files.Single(entry => Path.GetFileName(entry.Path).StartsWith("CtxDrop-held-", StringComparison.Ordinal) && Path.GetExtension(entry.Path) == (scenario == "positive-pdf" ? ".pdf" : ".txt"));
                var stale = files.Single(entry => Path.GetFileName(entry.Path).StartsWith("CtxDrop-held-", StringComparison.Ordinal) && Path.GetExtension(entry.Path) != Path.GetExtension(target.Path));
                Fixtures.Require(map.ContainsKey(target.Path) && map.ContainsKey(stale.Path), "Both same-stem file icons must be visible and unoccluded.");
                async Task SelectStale()
                {
                    setupPhase = "stale_before_focus"; surface.RequireForeground(); surface.RequireUnoccluded(map[stale.Path].Center); InputLease.RequireNoUserKeys();
                    await ViewObservation.SelectAndFocus(surface, map[stale.Path]); setupPhase = "stale_after_focus"; surface.RequireForeground();
                    Fixtures.Require(surface.FocusedOwnedPath() == stale.Path && surface.SoleSelectedOwnedPath() == stale.Path, "Stale different-file selection/focus setup did not take effect.");
                    evidence["staleSelectedPath"] = stale.Path;
                }
                async Task Gesture(Point point, int[]? itemId, ushort[] keys, string? expected, bool requireClickedFocus)
                {
                    setupPhase = "gesture"; ProbeRegisteredChord(keys);
                    using var clock = new GestureClock();
                    var lease = new InputLease(observer, surface, point, itemId);
                    await GestureDiagnostics.Execute(async () =>
                    {
                        InputReceipt input = await lease.Click(keys); evidence["inputInjected"] = true;
                        evidence["capturedPoint"] = input.Point; evidence["inputTime"] = input.Time;
                        if (expected is not null)
                        {
                            Form menu = await menus.First.WaitAsync(TimeSpan.FromSeconds(5));
                            ValidateMenu(menu, expected, input.Point, evidence);
                            await Task.Delay(TimeSpan.FromMilliseconds(400));
                            Fixtures.Require(menus.Count == 1, "One gesture opened multiple menus.");
                        }
                        else
                        {
                            Task result = await Task.WhenAny(menus.First, Task.Delay(TimeSpan.FromSeconds(3)));
                            Fixtures.Require(result != menus.First && menus.Count == 0, "A negative gesture unexpectedly opened a menu.");
                            Fixtures.Require((int)HostType.GetField("fileClickBusy", Hidden)!.GetValue(host)! == 0, "Lookup remains pending after the negative observation bound.");
                            Fixtures.Require(!(bool)HostType.GetField("fileClickTimedOut", Hidden)!.GetValue(host)!, "The real resolver timed out; negative behavior is not qualified.");
                        }
                        if (requireClickedFocus)
                            Fixtures.Require(surface.FocusedOwnedPath() == target.Path, "The ordinary click was not delivered to the exact Shell file item.");
                    }, () => lease.DisposeAsync(), lease.Snapshot, result =>
                    {
                        if (evidence.GetValueOrDefault("gestureResults") is not List<GestureResult> results)
                        { results = []; evidence["gestureResults"] = results; }
                        results.Add(result);
                        evidence["requestedInputs"] = (int)evidence["requestedInputs"]! + result.AfterCleanup.RequestedInputs;
                        evidence["acceptedInputs"] = (int)evidence["acceptedInputs"]! + result.AfterCleanup.AcceptedInputs;
                        evidence["inputInjected"] = (int)evidence["acceptedInputs"]! > 0;
                        evidence["allInjectedKeysReleased"] = result.AfterCleanup.Released; evidence["gestureMilliseconds"] = clock.ElapsedMilliseconds;
                    });
                }
                await SelectStale();
                if (scenario == "reconfigure")
                {
                    var oldHook = HookField.GetValue(host)!;
                    var oldToken = ((CancellationTokenSource)CancellationField.GetValue(host)!).Token;
                    Apply(host, true, 0x86); RequireStopped(oldHook);
                    Fixtures.Require(oldToken.IsCancellationRequested, "Old request generation was not canceled.");
                    var replacement = HookField.GetValue(host)!; RequireRunning(replacement); hooks.Add(replacement);
                    await Gesture(map[target.Path].Center, map[target.Path].RuntimeId, [0x11, 0x12, 0x87], null, true);
                    await SelectStale();
                    await Gesture(map[target.Path].Center, map[target.Path].RuntimeId, [0x11, 0x12, 0x86], target.Path, true);
                    evidence["oldChordRejected"] = true; evidence["newChordWorked"] = true; evidence["oldGenerationCanceled"] = true;
                }
                else
                {
                    Point point = map[target.Path].Center; int[]? runtimeId = map[target.Path].RuntimeId;
                    ushort[] keys = scenario == "ordinary-click" ? [] : scenario == "extra-modifier" ? [0x11, 0x12, 0x10, 0x87] : scenario == "wrong-key" ? [0x11, 0x12, 0x86] : scenario == "default-chord" ? [0x11, 0x12] : [0x11, 0x12, scenario == "legacy-chord" ? (ushort)0x46 : (ushort)0x87];
                    bool positive = scenario is "positive-txt" or "positive-pdf" or "default-chord" or "legacy-chord";
                    if (scenario == "blank") { point = await ViewObservation.Blank(surface, snapshot); runtimeId = null; }
                    if (scenario == "directory")
                    {
                        var directory = surface.Entries.Single(entry => entry.Kind == "directory");
                        Fixtures.Require(map.TryGetValue(directory.Path, out var item), "Owned directory icon is unavailable."); point = item!.Center; runtimeId = item.RuntimeId;
                    }
                    await Gesture(point, runtimeId, keys, positive ? target.Path : null, scenario is not ("blank" or "directory"));
                }
                evidence["ordinaryClickDelivered"] = scenario is not ("blank" or "directory");
                evidence["menuCount"] = menus.Count; evidence["hookStatus"] = HostType.GetProperty("FileClickStatus")!.GetValue(host);
                Fixtures.Verify(receipt); evidence["fixturesUnchanged"] = true; evidence["status"] = "Passed";
            }
            catch (Exception error)
            {
                failure = error; evidence["status"] = "Failed"; evidence["error"] = error.GetType().Name + ": " + error.Message;
                nint foreground = NativeWindows.GetForegroundWindow(); NativeWindows.GetWindowThreadProcessId(foreground, out uint foregroundPid);
                evidence["setupFailure"] = new { phase = setupPhase, expectedRootWindow = surface.RootWindow.ToInt64(), expectedProcessId = surface.ProcessId,
                    actualForegroundWindow = foreground.ToInt64(), actualForegroundProcessId = foregroundPid };
            }
            finally
            {
                try { Apply(host, false, 0x87); foreach (var hook in hooks) RequireStopped(hook); evidence["allOwnedHooksStopped"] = true; }
                catch (Exception error) { failure ??= error; evidence["status"] = "Failed"; evidence["cleanupError"] = error.Message; }
                evidence["uiaWorkerStillActive"] = ViewObservation.WorkerStillActive;
                completed = true;
                foreach (var menu in menus.Forms.ToArray()) if (!menu.IsDisposed) menu.Close();
                host.ExitThread();
            }
        }
        try
        {
            ui.BeginInvoke(async () => await Drive());
            Application.Run(host);
            Fixtures.Require(completed, "Real AppHost loop exited before the scenario completed.");
        }
        catch (Exception error) { failure ??= error; evidence["status"] = "Failed"; evidence["error"] = error.Message; }
        finally
        {
            // A provider may outlive its response timeout or the STA pump. It must not start a late focus action.
            bootstrapLifetime?.Cancel(); bootstrapLifetime?.Dispose();
            try { host.Dispose(); foreach (var hook in hooks) RequireStopped(hook); evidence["appHostUiDisposed"] = ui.IsDisposed; }
            catch (Exception error) { failure ??= error; evidence["status"] = "Failed"; evidence["hostDisposeError"] = error.Message; }
            try { observer.Dispose(); evidence["receiptObserverStopped"] = true; }
            catch (Exception error) { failure ??= error; evidence["status"] = "Failed"; evidence["observerDisposeError"] = error.Message; }
            if (File.Exists(AppPaths.LogFile) && new FileInfo(AppPaths.LogFile).Length != 0)
            { failure ??= new InvalidDataException("Private application log is nonempty; inspect owned evidence."); evidence["status"] = "Failed"; evidence["applicationLogNeedsReview"] = true; }
            using var file = new FileStream(Path.Combine(baseDir, "case-evidence.json"), FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            JsonSerializer.Serialize(file, evidence, Fixtures.Json);
        }
        Console.WriteLine(JsonSerializer.Serialize(evidence, Fixtures.Json)); return failure is null ? 0 : 1;
    }

    static void ValidateMenu(Form menu, string expected, Point captured, Dictionary<string, object?> evidence)
    {
        Fixtures.Require(menu.GetType().Assembly == typeof(Settings).Assembly && menu.GetType().FullName == "CtxDrop.UI.MenuForm", "The shown form is not the actual application's MenuForm.");
        var raw = (IReadOnlyList<string>)menu.GetType().GetField("_raw", Hidden)!.GetValue(menu)!;
        Fixtures.Require(raw.Count == 1 && raw[0] == expected, "Actual menu selected the wrong file or whole selection.");
        Fixtures.Require((Point)menu.GetType().GetField("_launchCursor", Hidden)!.GetValue(menu)! == captured, "Actual menu lost the immutable captured point.");
        var area = Screen.FromPoint(captured).WorkingArea; int Scale(int value) => (int)Math.Round(value * menu.DeviceDpi / 96.0);
        var expectedLocation = Placement.Clamp(new Point(captured.X - Scale(24), captured.Y - Scale(16)), menu.Size, area, Scale(8));
        Fixtures.Require(menu.Location == expectedLocation && area.Contains(menu.Bounds), "Actual menu does not match its DPI/work-area clamping.");
        evidence["exactMenuPath"] = raw[0]; evidence["menuBounds"] = menu.Bounds; evidence["workingArea"] = area; evidence["dpi"] = menu.DeviceDpi;
    }
    static void Apply(ApplicationContext host, bool enabled, uint key)
    {
        var error = SetFileClick.Invoke(host, [new FileClickSettings { Enabled = enabled, Modifiers = 3, VirtualKey = key }]);
        Fixtures.Require(error is null, "Actual gesture configuration failed: " + error);
    }
    static void RequireRunning(object hook)
    {
        var type = hook.GetType(); Fixtures.Require(type.GetProperty("Failure")!.GetValue(hook) is null && (nint)type.GetField("hook", Hidden)!.GetValue(hook)! != 0 && ((Thread)type.GetField("thread", Hidden)!.GetValue(hook)!).IsAlive, "Actual native hook is not running.");
    }
    static void RequireStopped(object hook)
    {
        var type = hook.GetType(); Fixtures.Require(!((Thread)type.GetField("thread", Hidden)!.GetValue(hook)!).IsAlive && (nint)type.GetField("hook", Hidden)!.GetValue(hook)! == 0, "Actual owned hook/thread survived disposal.");
    }
    static void ProbeRegisteredChord(ushort[] keys)
    {
        if (keys.Length == 0) return;
        uint modifiers = (keys.Contains((ushort)0x11) ? 2u : 0) | (keys.Contains((ushort)0x12) ? 1u : 0) | (keys.Contains((ushort)0x10) ? 4u : 0);
        uint key = keys.Last(); var window = new NativeWindow();
        try
        {
            window.CreateHandle(new CreateParams { Parent = new nint(-3) });
            Fixtures.Require(RegisterHotKey(window.Handle, 71, modifiers | 0x4000, key), "A registered shortcut conflict prevents this injected chord.");
            Fixtures.Require(UnregisterHotKey(window.Handle, 71), "Cannot release the owned shortcut probe.");
        }
        finally { window.DestroyHandle(); }
    }
    sealed class GestureClock : IDisposable { readonly Stopwatch clock = Stopwatch.StartNew(); internal long ElapsedMilliseconds => clock.ElapsedMilliseconds; public void Dispose() => clock.Stop(); }
    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint window, int id);
}

internal sealed class MenuShows : IDisposable
{
    readonly WinEvent callback;
    readonly nint hook;
    readonly int uiThread = Environment.CurrentManagedThreadId;
    readonly TaskCompletionSource<Form> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal List<Form> Forms { get; } = [];
    internal int Count => Forms.Count;
    internal Task<Form> First => first.Task;
    internal MenuShows()
    {
        callback = OnShow; hook = SetWinEventHook(0x8002, 0x8002, 0, callback, (uint)Environment.ProcessId, 0, 0);
        Fixtures.Require(hook != 0, "Owned process window-show observation unavailable.");
    }
    void OnShow(nint hook, uint kind, nint window, int objectId, int childId, uint thread, uint time)
    {
        try
        {
            if (objectId != 0 || childId != 0) return;
            Fixtures.Require(Environment.CurrentManagedThreadId == uiThread, "Menu-show receipt arrived outside the real UI thread.");
            if (Control.FromHandle(window) is Form form && form.GetType().FullName == "CtxDrop.UI.MenuForm" && !Forms.Contains(form))
            { Forms.Add(form); first.TrySetResult(form); }
        }
        catch (Exception error) { first.TrySetException(error); }
    }
    public void Dispose() => Fixtures.Require(UnhookWinEvent(hook), "Owned menu-show hook did not stop.");
    delegate void WinEvent(nint hook, uint kind, nint window, int objectId, int childId, uint thread, uint time);
    [DllImport("user32.dll")] static extern nint SetWinEventHook(uint first, uint last, nint module, WinEvent callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(nint hook);
}
