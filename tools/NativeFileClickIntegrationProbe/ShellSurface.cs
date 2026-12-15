using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

internal sealed record ShellForeground(nint Window, uint ProcessId, string ClassName);

/// <summary>Owned Shell view observation. No production resolver or menu entry point is called.</summary>
internal sealed class ShellSurface : IDisposable
{
    readonly object browser, document, shellBrowser;
    readonly IShellView view;
    internal string Kind { get; }
    internal nint Window { get; }
    internal nint RootWindow => NativeWindows.GetAncestor(Window, 2);
    internal uint ProcessId { get; }
    internal OwnedEntry[] Entries { get; }
    internal HashSet<string> Names { get; }

    ShellSurface(string kind, object browser, object document, object shellBrowser, IShellView view, nint window, OwnedEntry[] entries)
    {
        Kind = kind; this.browser = browser; this.document = document; this.shellBrowser = shellBrowser; this.view = view;
        Window = window; NativeWindows.GetWindowThreadProcessId(window, out uint pid); ProcessId = pid; Entries = entries;
        Names = new(entries.SelectMany(entry => entry.Kind == "file" ? new[] { Path.GetFileName(entry.Path), Path.GetFileNameWithoutExtension(entry.Path) } : new[] { Path.GetFileName(entry.Path) }), StringComparer.Ordinal);
        using var process = Process.GetProcessById((int)pid);
        Fixtures.Require(process.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase), "Target view is not Explorer.");
    }

    internal static ShellSurface Open(ProbeReceipt receipt, string kind)
    {
        Fixtures.Require(kind is "Explorer" or "Desktop", "Surface must be Explorer or Desktop.");
        string root = kind == "Explorer" ? receipt.ExplorerRoot : receipt.DesktopRoot ?? throw new InvalidDataException("No direct Desktop fixtures were prepared.");
        var entries = receipt.Entries.Where(entry => Path.GetDirectoryName(entry.Path)!.Equals(root, StringComparison.OrdinalIgnoreCase)).ToArray();
        object? windows = null;
        try
        {
            windows = Activator.CreateInstance(Type.GetTypeFromCLSID(new("9BA05972-F6A8-11CF-A442-00A0C90A8F39"), true)!)!;
            dynamic collection = windows;
            if (kind == "Desktop")
            {
                object location = 0, rootVariant = 0;
                object? desktop = collection.FindWindowSW(ref location, ref rootVariant, 8, out int _, 1);
                return Bind(kind, desktop, entries) ?? throw new InvalidDataException("Actual Desktop Shell view is unavailable.");
            }
            var matches = new List<ShellSurface>();
            for (int index = 0, count = Math.Min((int)collection.Count, 64); index < count; index++)
            {
                object? candidate = null, candidateDocument = null, folder = null, self = null; bool transferred = false;
                try
                {
                    candidate = collection.Item(index); candidateDocument = ((dynamic)candidate!).Document;
                    folder = ((dynamic)candidateDocument!).Folder; self = ((dynamic)folder!).Self;
                    if (((string)((dynamic)self!).Path).Equals(root, StringComparison.OrdinalIgnoreCase) && Bind(kind, candidate, entries) is { } surface)
                    { matches.Add(surface); transferred = true; }
                }
                catch (Exception error) when (error is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
                finally { Release(self); Release(folder); Release(candidateDocument); if (!transferred) Release(candidate); }
            }
            if (matches.Count == 1) return matches[0];
            foreach (var match in matches) match.Dispose();
            throw new InvalidDataException("Exactly one Explorer window must display the owned fixture folder; found " + matches.Count + ".");
        }
        finally { Release(windows); }
    }

    static ShellSurface? Bind(string kind, object? browser, OwnedEntry[] entries)
    {
        object? shellBrowser = null, document = null; IShellView? view = null; bool transferred = false;
        try
        {
            if (browser is not IServiceProvider service) return null;
            Guid serviceId = new("4C96BE40-915C-11CF-99D3-00AA004AE837"), browserId = new("000214E2-0000-0000-C000-000000000046");
            if (service.QueryService(ref serviceId, ref browserId, out shellBrowser) != 0 || shellBrowser is not IShellBrowser active) return null;
            active.ActiveView(out view); view.GetWindow(out nint window);
            if (window == 0 || !NativeWindows.IsWindowVisible(window)) return null;
            document = ((dynamic)browser).Document;
            var result = new ShellSurface(kind, browser, document, shellBrowser, view, window, entries); transferred = true; return result;
        }
        finally { if (!transferred) { Release(document); Release(view); Release(shellBrowser); if (kind == "Desktop") Release(browser); } }
    }

    internal string? FocusedOwnedPath()
    {
        object? focused = null;
        try
        {
            focused = ((dynamic)document).FocusedItem;
            if (focused is null || !(bool)((dynamic)focused).IsFileSystem) return null;
            string path = (string)((dynamic)focused).Path;
            // Do not retain or log a focused path outside the receipt-listed fixture set.
            return Entries.SingleOrDefault(entry => entry.Path.Equals(path, StringComparison.OrdinalIgnoreCase))?.Path;
        }
        finally { Release(focused); }
    }

    internal string? SoleSelectedOwnedPath()
    {
        object? items = null, selected = null;
        try
        {
            items = ((dynamic)document).SelectedItems();
            if ((int)((dynamic)items).Count != 1) return null;
            selected = ((dynamic)items).Item(0);
            string path = (string)((dynamic)selected).Path;
            return Entries.SingleOrDefault(entry => entry.Path.Equals(path, StringComparison.OrdinalIgnoreCase))?.Path;
        }
        finally { Release(selected); Release(items); }
    }

    internal void RequireForeground()
    {
        Fixtures.Require(NativeWindows.IsWindowVisible(Window) && NativeWindows.GetForegroundWindow() == RootWindow, "Foreground is not the intended Explorer/Desktop view; stop for fresh observation.");
        RequireVisibleView();
    }
    internal void RequireVisibleView()
    {
        Fixtures.Require(NativeWindows.IsWindowVisible(Window), "Bound Shell view is not visible.");
        view.GetWindow(out nint actual); Fixtures.Require(actual == Window, "Active Shell view changed.");
    }
    internal bool IsForeground => NativeWindows.GetForegroundWindow() == RootWindow;
    internal static ShellForeground CaptureForeground()
    {
        nint window = NativeWindows.GetForegroundWindow();
        NativeWindows.GetWindowThreadProcessId(window, out uint pid);
        var name = new StringBuilder(256);
        int length = NativeWindows.GetClassNameW(window, name, name.Capacity);
        Fixtures.Require(window != 0 && pid != 0 && length > 0 && length < name.Capacity - 1 && NativeWindows.GetForegroundWindow() == window,
            "Foreground class observation failed, changed or was truncated.");
        return new(window, pid, name.ToString());
    }
    internal static bool AllowsDesktopBootstrap(string kind, nint root, uint pid, ShellForeground foreground) =>
        kind == "Desktop" && root != 0 && foreground.Window != 0 && foreground.Window != root && pid != 0 && foreground.ProcessId == pid &&
        foreground.ClassName is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW";
    internal void RequireBootstrapForeground(ShellForeground expected)
    {
        RequireVisibleView();
        Fixtures.Require(CaptureForeground() == expected, "Captured Shell foreground changed before owned focus.");
    }
    internal void RequireBootstrapNative(ShellForeground expected, nint root, Point point)
    {
        Fixtures.Require(NativeWindows.IsWindowVisible(Window) && RootWindow == root, "Bound Desktop native view changed before focus.");
        NativeWindows.GetWindowThreadProcessId(Window, out uint pid);
        Fixtures.Require(pid == ProcessId && CaptureForeground() == expected, "Desktop native foreground/PID changed before focus.");
        RequireUnoccluded(point); InputLease.RequireNoUserKeys();
    }
    internal static int FindBootstrapFile(IReadOnlyList<string> names, IReadOnlyList<(string Name, string Kind)> entries)
    {
        for (int index = 0; index < names.Count; index++)
        {
            string name = names[index];
            if (names.Count(value => value == name) == 1 && entries.Count(entry => entry.Name == name) == 1 &&
                entries.Single(entry => entry.Name == name).Kind == "file") return index;
        }
        throw new InvalidDataException("No unambiguous full receipt file basename is visible for Desktop focus.");
    }
    internal void RequireUnoccluded(Point point)
    {
        nint hit = NativeWindows.WindowFromPoint(point);
        Fixtures.Require(hit == Window || NativeWindows.IsChild(Window, hit), "Owned target point is occluded or outside its Shell view.");
        NativeWindows.GetWindowThreadProcessId(hit, out uint pid); Fixtures.Require(pid == ProcessId, "Point process changed.");
    }
    internal Rectangle ClientBounds()
    {
        Fixtures.Require(NativeWindows.GetClientRect(Window, out var rect), "View client bounds unavailable.");
        var point = new Point(rect.Left, rect.Top); Fixtures.Require(NativeWindows.ClientToScreen(Window, ref point), "View coordinates unavailable.");
        return new(point, new Size(rect.Right - rect.Left, rect.Bottom - rect.Top));
    }
    public void Dispose() { Release(view); Release(document); Release(shellBrowser); Release(browser); }
    static void Release(object? item) { if (item is not null && Marshal.IsComObject(item)) Marshal.ReleaseComObject(item); }

    // Windows SDK ShObjIdl_core.idl vtable order, identical to the canonical resolver's bindings.
    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IServiceProvider { [PreserveSig] int QueryService(ref Guid service, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object result); }
    [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IShellView { void GetWindow(out nint window); void Help(); }
    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IShellBrowser { void GetWindow(); void Help(); void InsertMenus(); void SetMenu(); void RemoveMenus(); void StatusText(); void EnableModeless(); void TranslateAccelerator(); void BrowseObject(); void ViewState(); void ControlWindow(); void ControlMessage(); void ActiveView(out IShellView view); }
}

internal static class NativeWindows
{
    [StructLayout(LayoutKind.Sequential)] internal struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] internal static extern int GetClassNameW(nint window, StringBuilder text, int capacity);
    [DllImport("user32.dll")] internal static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] internal static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] internal static extern bool IsChild(nint parent, nint child);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] internal static extern bool GetClientRect(nint window, out Rect rectangle);
    [DllImport("user32.dll")] internal static extern bool ClientToScreen(nint window, ref Point point);
}
