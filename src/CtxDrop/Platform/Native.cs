using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CtxDrop.Platform;

internal static class Native
{
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(uint processId);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] public static extern int SetWindowTheme(IntPtr hwnd, string? appName, string? idList);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

    /// <summary>
    /// Sets a text box's cue banner and keeps it on show while the box holds the
    /// focus (the second argument of EM_SETCUEBANNER). The WinForms PlaceholderText
    /// property hides its banner on focus — and the menu's search box opens focused,
    /// so it read as a blank box.
    /// </summary>
    public static void SetCueBanner(IntPtr hWnd, string text) => SendMessage(hWnd, 0x1501, (IntPtr)1, text);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern uint GetLongPathNameW(string shortPath, StringBuilder? longPath, uint bufferLength);

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int MciSendString(string command, StringBuilder? reply, int replyLength, IntPtr callback);

    /// <summary>
    /// Sends one MCI command string (open, play, pause, close…) to the Windows
    /// multimedia interface. Zero means the command landed; anything else is an
    /// MCI error code. The sample step's video playback rides on this — the
    /// platform API, so no playback package is needed.
    /// </summary>
    public static int SendMci(string command) => MciSendString(command, null, 0, IntPtr.Zero);

    /// <summary>Reads one MCI status value (the playback mode, say) as text;
    /// null when the command fails.</summary>
    public static string? QueryMci(string command)
    {
        var reply = new StringBuilder(128);
        return MciSendString(command, reply, reply.Capacity, IntPtr.Zero) == 0 ? reply.ToString() : null;
    }

    public static bool IsWindows11 => Environment.OSVersion.Version.Build >= 22000;

    /// <summary>Dark title bar (bordered windows) and rounded corners + border color (Windows 11).</summary>
    public static void ApplyChrome(IntPtr hwnd, bool dark, bool rounded, Color? border = null)
    {
        try
        {
            int v = dark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, 20, ref v, sizeof(int));           // DWMWA_USE_IMMERSIVE_DARK_MODE
            if (rounded)
            {
                int corner = 2;                                             // DWMWCP_ROUND
                DwmSetWindowAttribute(hwnd, 33, ref corner, sizeof(int));  // DWMWA_WINDOW_CORNER_PREFERENCE
            }
            if (border is { } c)
            {
                int bgr = c.R | (c.G << 8) | (c.B << 16);
                DwmSetWindowAttribute(hwnd, 34, ref bgr, sizeof(int));     // DWMWA_BORDER_COLOR
            }
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    /// <summary>Expands 8.3 short names (C:\PROGRA~1\…) so output files get readable names.</summary>
    public static string LongPath(string path)
    {
        if (!OperatingSystem.IsWindows()) return path;
        if (!path.Contains('~')) return path;
        var sb = new StringBuilder(1024);
        uint n = GetLongPathNameW(path, sb, (uint)sb.Capacity);
        if (n == 0) return path;
        if (n > sb.Capacity)
        {
            sb = new StringBuilder((int)n);
            n = GetLongPathNameW(path, sb, (uint)sb.Capacity);
            if (n == 0) return path;
        }
        return sb.ToString();
    }

    // ── Job object: child processes (ffmpeg) die with us, even on a crash ─────────

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern SafeFileHandle CreateJobObjectW(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool SetInformationJobObject(SafeFileHandle job, int infoClass, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, int length);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);

    [StructLayout(LayoutKind.Sequential)]
    public struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct IO_COUNTERS
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }
}

#if CTXDROP_PORTABLE
internal static class WindowsChildProcessGuard
#else
internal static class ChildProcessGuard
#endif
{
    static readonly Lazy<SafeFileHandle?> Job = new(Create);

    static SafeFileHandle? Create()
    {
        try
        {
            var h = Native.CreateJobObjectW(IntPtr.Zero, null);
            if (h.IsInvalid) return null;
            var info = new Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            info.BasicLimitInformation.LimitFlags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            if (!Native.SetInformationJobObject(h, 9, ref info, Marshal.SizeOf<Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()))
            {
                h.Dispose();
                return null;
            }
            return h;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    public static void Track(Process p)
    {
        var job = Job.Value;
        if (job is null) return;
        try { Native.AssignProcessToJobObject(job, p.Handle); }
        catch (InvalidOperationException) { }
    }
}
