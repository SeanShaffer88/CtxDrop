using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using CtxDrop.Core;

internal static class Program
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static readonly List<WeakReference<object>> hooks = [];

    [STAThread]
    static int Main()
    {
        var root = AppContext.BaseDirectory;
        using var process = Process.GetCurrentProcess();
        _ = process.Handle; // One owned observation handle, reused and disposed by this probe.
        string marker = Path.Combine(root, "CtxDrop.portable");
        if (File.Exists(marker) || File.Exists(Path.Combine(root, "config.json"))) throw new InvalidOperationException("Use a fresh private probe output directory.");
        using (File.Create(marker)) { }
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        if (!AppPaths.Portable || !Path.GetFullPath(AppPaths.ConfigFile).StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new Exception("Private portable state boundary failed.");
        var settings = new Settings { Hotkey = HotkeyChord.Off, CloseOnFocusLoss = false, FileClick = new() { Enabled = false }, WatchRules = [] };
        if (!SettingsStore.TrySave(settings)) throw new Exception("Cannot initialize private fixture settings.");
        var hostType = typeof(Settings).Assembly.GetType("CtxDrop.UI.AppHost", true)!;
        object host = Activator.CreateInstance(hostType, Hidden, null, [settings], null)!;
        var set = hostType.GetMethod("SetFileClick", Hidden)!;
        var hookField = hostType.GetField("fileClickHook", Hidden)!;
        var cancellation = hostType.GetField("fileClickCancellation", Hidden)!;
        if (hookField.GetValue(host) is not null) throw new Exception("Disabled host installed a hook.");
        uint[] keys = [0x85, 0x86, 0x87];
        void Apply(bool enabled, uint key)
        {
            var result = set.Invoke(host, [new FileClickSettings { Enabled = enabled, Modifiers = 3, VirtualKey = key }]);
            if (result is not null) throw new Exception("Owned hook lifecycle cannot use its fixture chord: " + result);
        }
        object EnabledHook()
        {
            var hook = hookField.GetValue(host) ?? throw new Exception("Enabled hook missing.");
            var type = hook.GetType();
            if (type.GetProperty("Failure")!.GetValue(hook) is not null || (nint)type.GetField("hook", Hidden)!.GetValue(hook)! == 0 ||
                !((Thread)type.GetField("thread", Hidden)!.GetValue(hook)!).IsAlive) throw new Exception("Actual native hook installation failed.");
            hooks.Add(new(hook)); return hook;
        }
        try
        {
            Apply(true, keys[0]); var first = EnabledHook();
            var oldToken = ((CancellationTokenSource)cancellation.GetValue(host)!).Token;
            Apply(true, keys[1]); var second = EnabledHook();
            if (ReferenceEquals(first, second) || !oldToken.IsCancellationRequested) throw new Exception("Reconfiguration did not invalidate the prior request generation.");
            CheckStopped(first);
            Apply(false, keys[1]); CheckStopped(second);
            if (hookField.GetValue(host) is not null) throw new Exception("Disable retained a native hook.");
            Application.DoEvents();
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            uint userBefore = GetGuiResources(process.Handle, 1);
            process.Refresh(); int handlesBefore = process.HandleCount;
            for (int cycle = 0; cycle < 12; cycle++) RepeatCycle(Apply, EnabledHook, keys[cycle % keys.Length]);
            Application.DoEvents();
            uint userAfter = GetGuiResources(process.Handle, 1);
            process.Refresh(); int handlesAfter = process.HandleCount;
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            process.Refresh(); int handlesAfterCollection = process.HandleCount;
            if (userAfter != userBefore) throw new Exception($"Owned message-window count grew: {userBefore} to {userAfter}.");
            var anchors = VerifyCapturedPoints(root);
            Apply(true, keys[2]); var last = EnabledHook();
            ((ApplicationContext)host).ExitThread();
            ((IDisposable)host).Dispose(); ((IDisposable)host).Dispose();
            CheckStopped(last);
            foreach (var reference in hooks) if (reference.TryGetTarget(out var hook)) CheckStopped(hook);
            var evidence = new { schema = "ctxdrop.native-gesture-probe/1", ok = true, disabledStartup = true, reconfigured = true, cycles = 12,
                disabled = true, repeatedDispose = true, allOwnedHookThreadsExited = true, userBefore, userAfter, handlesBefore, handlesAfter, handlesAfterCollection,
                capturedPointChecks = anchors, inputInjected = false, visibleWindowShown = false, physicalGestureQualified = false,
                note = "Actual OS hook installation/removal and hidden native window placement; no Explorer/Desktop hit test or physical held shortcut was simulated." };
            File.WriteAllText(Path.Combine(root, "gesture-evidence.json"), JsonSerializer.Serialize(evidence, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine(JsonSerializer.Serialize(evidence));
            return 0;
        }
        finally { ((IDisposable)host).Dispose(); }
    }

    static object[] VerifyCapturedPoints(string root)
    {
        var menuType = typeof(Settings).Assembly.GetType("CtxDrop.UI.MenuForm", true)!;
        var area = Screen.PrimaryScreen!.WorkingArea;
        var results = new List<object>();
        foreach (var point in new[] { new Point(area.Left + area.Width / 2, area.Top + area.Height / 2), new Point(area.Right - 2, area.Bottom - 2) })
        {
            using var menu = (Form)Activator.CreateInstance(menuType, Hidden, null, [null, new[] { Path.Combine(root, "inert.txt") }, null, null, null, false, point], null)!;
            menu.Location = point; _ = menu.Handle;
            menu.Size = new Size(Math.Min(320, area.Width - 16), Math.Min(280, area.Height - 16));
            menuType.GetMethod("PlaceWindow", Hidden)!.Invoke(menu, null);
            int Scale(double value) => (int)Math.Round(value * menu.DeviceDpi / 96.0);
            var expected = Placement.Clamp(new Point(point.X - Scale(24), point.Y - Scale(16)), menu.Size, area, Scale(8));
            if (menu.Location != expected || (Point)menuType.GetField("_launchCursor", Hidden)!.GetValue(menu)! != point) throw new Exception("Menu placement did not use the immutable captured point.");
            if (!area.Contains(menu.Bounds)) throw new Exception("Menu escaped its working area.");
            results.Add(new { point.X, point.Y, menu.Left, menu.Top, menu.Width, menu.Height, dpi = menu.DeviceDpi });
        }
        return results.ToArray();
    }

    static void CheckStopped(object hook)
    {
        var type = hook.GetType(); var thread = (Thread)type.GetField("thread", Hidden)!.GetValue(hook)!;
        if (!thread.Join(1000) || thread.IsAlive || (nint)type.GetField("hook", Hidden)!.GetValue(hook)! != 0 ||
            (int)type.GetField("readyDisposed", Hidden)!.GetValue(hook)! != 1) throw new Exception("Owned hook, worker or synchronization event survived disposal.");
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void RepeatCycle(Action<bool,uint> apply, Func<object> enabledHook, uint key)
    {
        apply(true, key); var hook = enabledHook(); apply(false, key); CheckStopped(hook);
        // A separate frame prevents this measurement from rooting the last completed Thread object.
    }
    [DllImport("user32.dll")] static extern uint GetGuiResources(nint process, uint flags);
}
