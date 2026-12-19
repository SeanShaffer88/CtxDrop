using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace VirtualMixedDpi;

internal static class NativeCapture
{
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; public readonly Box Box => new(Left, Top, Right, Bottom); }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct MonitorInfo
    {
        public int Size; public Rect Monitor, Work; public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }
    private delegate bool MonitorCallback(nint monitor, nint dc, ref Rect rect, nint data);
    private delegate bool WindowCallback(nint window, nint data);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool EnumDisplayMonitors(nint dc, nint rect, MonitorCallback callback, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool EnumWindows(WindowCallback callback, nint data);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool EnumChildWindows(nint parent, WindowCallback callback, nint data);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] private static extern nint GetWindowDpiAwarenessContext(nint window);
    [DllImport("user32.dll")] private static extern int GetAwarenessFromDpiAwarenessContext(nint context);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint CreateWindowEx(uint extended, string className, string name, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DestroyWindow(nint window);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, uint attribute, out Rect value, int size);
    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint paths, nint pathArray, ref uint modes, nint modeArray, nint topology);

    public static bool IsGuest()
    {
        using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS", false);
        return OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && Environment.Is64BitOperatingSystem &&
            (bios?.GetValue("SystemProductName") as string)?.Contains("VirtualBox", StringComparison.OrdinalIgnoreCase) == true;
    }
    public static string Hash(string path)
    {
        Policy.LocalPath(path);
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length > 512L * 1024 * 1024) throw new InvalidDataException("Image exceeds 512 MiB.");
        return Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant();
    }
    private static MonitorInfo Info(nint handle)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>(), Device = "" };
        if (!GetMonitorInfo(handle, ref info)) throw new Win32Exception();
        return info;
    }
    private static bool ExtendedTopology()
    {
        var error = GetDisplayConfigBufferSizes(2, out var paths, out var modes);
        if (error != 0 || paths is < 2 or > 32 || modes > 96) throw new NotSupportedException("Active display topology unavailable or outside bounds.");
        // DISPLAYCONFIG_PATH_INFO is 72 bytes; DISPLAYCONFIG_MODE_INFO is 64 bytes on Windows x64.
        nint p = 0, m = 0;
        try
        {
            p = Marshal.AllocHGlobal(checked((int)paths * 72));
            m = Marshal.AllocHGlobal(checked((int)Math.Max(modes, 1) * 64));
            error = QueryDisplayConfig(2, ref paths, p, ref modes, m, 0);
            if (error != 0) throw new NotSupportedException("Active topology changed or could not be queried.");
            var sources = new HashSet<string>(); var targets = new HashSet<string>();
            for (var i = 0; i < paths; i++)
            {
                var row = p + i * 72;
                sources.Add($"{Marshal.ReadInt64(row)}:{Marshal.ReadInt32(row, 8)}");
                targets.Add($"{Marshal.ReadInt64(row, 20)}:{Marshal.ReadInt32(row, 28)}");
            }
            return sources.Count == paths && targets.Count == paths;
        }
        finally { if (m != 0) Marshal.FreeHGlobal(m); if (p != 0) Marshal.FreeHGlobal(p); }
    }
    private static List<Display> Displays(Stopwatch deadline)
    {
        var result = new List<Display>(); Exception? failure = null;
        MonitorCallback callback = (nint handle, nint dc, ref Rect rect, nint data) =>
        {
            try
            {
                if (result.Count >= 32 || deadline.ElapsedMilliseconds > 5000) throw new InvalidDataException("Monitor count or capture deadline exceeded.");
                var info = Info(handle);
                // WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, WS_POPUP | WS_DISABLED; never focus this helper window.
                var probe = CreateWindowEx(0x08000080, "STATIC", "", 0x88000000, info.Work.Left + 8, info.Work.Top + 8, 16, 16, 0, 0, 0, 0);
                if (probe == 0) throw new Win32Exception();
                try
                {
                    if (!SetWindowPos(probe, 0, info.Work.Left + 8, info.Work.Top + 8, 16, 16, 0x0010 | 0x0040 | 0x0004)) throw new Win32Exception();
                    var dpi = GetDpiForWindow(probe);
                    if (dpi == 0 || Info(MonitorFromWindow(probe, 0)).Device != info.Device) throw new InvalidDataException("Calibration probe monitor or DPI unavailable.");
                    result.Add(new(info.Device, info.Monitor.Box, info.Work.Box, dpi));
                }
                finally { if (!DestroyWindow(probe)) throw new Win32Exception(); }
                return true;
            }
            catch (Exception ex) { failure = ex; return false; }
        };
        var ok = EnumDisplayMonitors(0, 0, callback, 0); GC.KeepAlive(callback);
        if (failure is not null) throw failure;
        if (!ok) throw new Win32Exception();
        return result;
    }
    private static Window Snapshot(nint handle, bool child, int selectedPid)
    {
        var thread = GetWindowThreadProcessId(handle, out var pid);
        if (thread == 0 || pid != selectedPid) throw new InvalidDataException("Window ownership changed.");
        if (!GetWindowRect(handle, out var rect)) throw new Win32Exception();
        var monitor = Info(MonitorFromWindow(handle, 0));
        var dpi = GetDpiForWindow(handle);
        var awareness = GetAwarenessFromDpiAwarenessContext(GetWindowDpiAwarenessContext(handle));
        if (dpi == 0 || awareness < 0) throw new NotSupportedException("Target DPI awareness unavailable.");
        Box? frame = DwmGetWindowAttribute(handle, 9, out var extended, Marshal.SizeOf<Rect>()) == 0 ? extended.Box : null;
        return new(handle, thread, GetWindow(handle, 4), child, monitor.Device, dpi, awareness, rect.Box, frame);
    }
    private static List<Window> Windows(int pid, Stopwatch deadline)
    {
        var result = new List<Window>(); Exception? failure = null;
        WindowCallback Make(bool child) => (handle, data) =>
        {
            try
            {
                if (deadline.ElapsedMilliseconds > 5000) throw new TimeoutException();
                GetWindowThreadProcessId(handle, out var owner);
                if (owner == pid && IsWindowVisible(handle))
                {
                    if (result.Count >= 512) throw new InvalidDataException("Owned window count exceeds 512.");
                    result.Add(Snapshot(handle, child, pid));
                }
                return true;
            }
            catch (Exception ex) { failure = ex; return false; }
        };
        var top = Make(false);
        var ok = EnumWindows(top, 0); GC.KeepAlive(top);
        if (failure is not null) throw failure;
        if (!ok) throw new Win32Exception();
        foreach (var window in result.ToArray())
        {
            var child = Make(true);
            // Microsoft documents that EnumChildWindows' return value is unused; callback failures are retained explicitly.
            _ = EnumChildWindows((nint)window.Handle, child, 0); GC.KeepAlive(child);
            if (failure is not null) throw failure;
        }
        return result;
    }
    public static Receipt Capture(Request request, string sourceSha)
    {
        if (!IsGuest()) throw new NotSupportedException("Approved VirtualBox Windows 11 x64 guest required.");
        if (!Policy.ValidHash(sourceSha) || !Policy.ValidHash(request.ImageSha256)) throw new InvalidDataException("Missing source or image hash.");
        var path = Path.GetFullPath(request.Image);
        using var process = Process.GetProcessById(request.Pid);
        void ValidateProcess()
        {
            process.Refresh();
            if (process.HasExited || !string.Equals(process.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase) ||
                process.StartTime.ToUniversalTime().ToString("o") != request.StartUtc || Hash(path) != request.ImageSha256)
                throw new InvalidDataException("Target PID/start/image identity mismatch.");
        }
        ValidateProcess();
        var context = SetThreadDpiAwarenessContext(-4);
        if (context == 0) throw new NotSupportedException("PMv2 thread context unavailable.");
        try
        {
            var clock = Stopwatch.StartNew();
            var extended = ExtendedTopology();
            var displays = Displays(clock);
            var windows = Windows(request.Pid, clock);
            ValidateProcess();
            var stable = windows.All(w => Snapshot((nint)w.Handle, w.Child, request.Pid) == w);
            var endDisplays = Displays(clock);
            stable &= displays.SequenceEqual(endDisplays) && extended == ExtendedTopology();
            if (clock.ElapsedMilliseconds > 5000) throw new TimeoutException("Capture exceeded five seconds.");
            return new(stable ? "Captured" : "Blocked", stable ? "One-shot geometry captured." : "Window/topology changed during capture.", "RuntimeVirtualBox",
                request.RunId, request.Checkpoint, DateTime.UtcNow.ToString("o"), Hash(Environment.ProcessPath!), sourceSha,
                request.Pid, request.StartUtc, path, request.ImageSha256, stable, extended, displays, windows);
        }
        finally { if (SetThreadDpiAwarenessContext(context) == 0) throw new Win32Exception(); }
    }
}
