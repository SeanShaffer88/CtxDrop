using System.Runtime.InteropServices;

namespace CtxDrop.Platform;

internal sealed record ExplorerClickTarget(string Path, bool IsBackground);
/// <summary>Read-only, fail-closed bridge from an actual hit-testing result to its active shell view.</summary>
internal static class ExplorerFileResolver
{
    sealed record Hit(int ProcessId, IntPtr ViewWindow, string? Name, int[] RuntimeId, bool IsBackground);
    static int active;

    // Retain the file-only contract for the independent probe and other file-only callers.
    public static async Task<string?> ResolveAsync(Point point, CancellationToken cancellation, Action<string>? diagnostic = null)
    {
        var target = await ResolveTargetAsync(point, cancellation, diagnostic).ConfigureAwait(false);
        return target is { IsBackground: false } ? target.Path : null;
    }

    public static async Task<ExplorerClickTarget?> ResolveTargetAsync(Point point, CancellationToken cancellation, Action<string>? diagnostic = null)
    {
        if (Interlocked.CompareExchange(ref active, 1, 0) != 0) return null;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            var hit = await OnApartment(() => HitTest(point, diagnostic), ApartmentState.MTA, diagnostic).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            if (hit is null) return null;
            diagnostic?.Invoke("UIA hit accepted");
            var path = await OnApartment(() => ShellPath(point, hit, diagnostic), ApartmentState.STA, diagnostic).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            if (path is null) return null;
            // Shell and UIA use separate apartments. Reject focus/view changes across the path lookup,
            // including same visible names with different hidden extensions.
            diagnostic?.Invoke("Shell target accepted");
            var after = await OnApartment(() => HitTest(point, diagnostic), ApartmentState.MTA, diagnostic).ConfigureAwait(false);
            return after is not null && hit.ProcessId == after.ProcessId && hit.ViewWindow == after.ViewWindow &&
                hit.IsBackground == after.IsBackground && hit.RuntimeId.SequenceEqual(after.RuntimeId)
                ? new ExplorerClickTarget(path, hit.IsBackground) : null;
        }
        finally { Volatile.Write(ref active, 0); }
    }

    static Task<T> OnApartment<T>(Func<T> work, ApartmentState apartment, Action<string>? diagnostic)
    {
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => { try { result.TrySetResult(work()); } catch (Exception error) { diagnostic?.Invoke($"{apartment}: {error.GetType().Name} 0x{error.HResult:X8}"); result.TrySetResult(default!); } })
            { IsBackground = true, Name = "CtxDrop file hit test" };
        thread.SetApartmentState(apartment); thread.Start(); return result.Task;
    }

    static Hit? HitTest(Point point, Action<string>? diagnostic)
    {
        var held = new List<object>();
        T Keep<T>(T value) where T:class { held.Add(value); return value; }
        try
        {
            var window = WindowFromPoint(point);
            if (window == IntPtr.Zero) return null;
            GetWindowThreadProcessId(window, out uint processId);
            using var process = Process.GetProcessById((int)processId);
            if (!process.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase)) { diagnostic?.Invoke("Point is outside Explorer"); return null; }
            var automation = Keep((IAutomation)Activator.CreateInstance(Type.GetTypeFromCLSID(new("FF48DBA4-60EF-4201-AA87-54103EEF594E"), true)!)!);
            var walker = Keep(automation.RawViewWalker());
            var element = Keep(automation.ElementFromPoint(point));
            var item = ItemAncestor(element, walker, Keep);
            if (item is null)
            {
                var kind = Convert.ToInt32(element.Property(30003));
                var className = element.Property(30012) as string;
                if (Convert.ToInt32(element.Property(30002)) != processId ||
                    !IsBackgroundElement(kind, className) || !ContainsPoint(element, point))
                { diagnostic?.Invoke("Point is not a verified Explorer canvas"); return null; }
                var view = NearestHandle(element, walker, Keep);
                return view == IntPtr.Zero ? null : new Hit((int)processId, view, null, element.RuntimeId(), true);
            }
            if (Convert.ToInt32(item.Property(30002)) != processId) return null;
            if (!ContainsPoint(item, point)) { diagnostic?.Invoke("Point is outside item bounds"); return null; }
            var focus = Keep(automation.GetFocusedElement());
            var focusedItem = ItemAncestor(focus, walker, Keep);
            if (focusedItem is null || !item.RuntimeId().SequenceEqual(focusedItem.RuntimeId())) { diagnostic?.Invoke("Point item is not focused"); return null; }
            var name = item.Property(30005) as string;
            if (string.IsNullOrEmpty(name) || name.Length > 32768) return null;
            var viewWindow = NearestHandle(item, walker, Keep);
            return viewWindow == IntPtr.Zero ? null : new Hit((int)processId, viewWindow, name, item.RuntimeId(), false);
        }
        finally { for (int i = held.Count - 1; i >= 0; i--) Release(held[i]); }
    }

    // Require an actual items-view surface, not any Explorer UIA Pane (which includes chrome).
    internal static bool IsBackgroundElement(int type, string? className) =>
        type is 50008 or 50028 || (type == 50033 && className is ("UIItemsView" or "SysListView32"));

    static bool ContainsPoint(IElement element, Point point) =>
        element.Property(30001) is double[] { Length: 4 } r && r.All(double.IsFinite) &&
        new RectangleF((float)r[0], (float)r[1], (float)r[2], (float)r[3]).Contains(point);

    static IntPtr NearestHandle(IElement? element, IWalker walker, Func<IElement, IElement> keep)
    {
        for (int depth = 0; depth < 8 && element is not null; depth++)
        {
            int handle = Convert.ToInt32(element.Property(30020));
            if (handle != 0) return new IntPtr(handle);
            element = walker.Parent(element);
            if (element is not null) keep(element);
        }
        return IntPtr.Zero;
    }

    static IElement? ItemAncestor(IElement element, IWalker walker, Func<IElement,IElement> keep)
    {
        for (int depth = 0; depth < 8; depth++)
        {
            int kind = Convert.ToInt32(element.Property(30003));
            if (kind is 50007 or 50029) return element; // ListItem / DataItem; never pane background.
            element = walker.Parent(element);
            if (element is null) return null;
            keep(element);
        }
        return null;
    }

    // ShellWindows does not always resolve the real Desktop. Prove its native
    // SysListView32 -> SHELLDLL_DefView -> Progman/WorkerW chain instead.
    internal static bool IsDesktopCanvasClasses(string canvas, string view, string root) =>
        canvas == "SysListView32" && view == "SHELLDLL_DefView" && root is ("Progman" or "WorkerW");

    static bool IsDesktopCanvas(Point point, Hit hit)
    {
        var canvas = WindowFromPoint(point);
        if (canvas == IntPtr.Zero || canvas != hit.ViewWindow) return false;
        var view = GetParent(canvas);
        var root = GetParent(view);
        if (view == IntPtr.Zero || root == IntPtr.Zero ||
            !IsDesktopCanvasClasses(WindowClass(canvas), WindowClass(view), WindowClass(root))) return false;
        GetWindowThreadProcessId(canvas, out uint canvasPid);
        GetWindowThreadProcessId(view, out uint viewPid);
        GetWindowThreadProcessId(root, out uint rootPid);
        return canvasPid == hit.ProcessId && viewPid == canvasPid && rootPid == canvasPid;
    }

    static string WindowClass(IntPtr window)
    {
        var value = new System.Text.StringBuilder(128);
        return GetClassName(window, value, value.Capacity) > 0 ? value.ToString() : "";
    }

    static string? ShellPath(Point point, Hit hit, Action<string>? diagnostic)
    {
        if (hit.IsBackground && IsDesktopCanvas(point, hit))
            return ExistingLocalFolder(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        object? windows = null;
        try
        {
            windows = Activator.CreateInstance(Type.GetTypeFromCLSID(new("9BA05972-F6A8-11CF-A442-00A0C90A8F39"), true)!);
            diagnostic?.Invoke("Shell windows created");
            dynamic collection = windows!;
            int count = Math.Min(64, (int)collection.Count);
            diagnostic?.Invoke("Shell windows enumerated");
            for (int index = 0; index < count; index++)
            {
                object? browser = null;
                try { browser = collection.Item(index); if (TryBrowser(browser, point, hit, diagnostic) is { } path) return path; }
                catch (COMException) { }
                finally { Release(browser); }
            }
            object location = 0, root = 0;
            object? desktop = null;
            try
            {
                int desktopWindow;
                desktop = collection.FindWindowSW(ref location, ref root, 8, out desktopWindow, 1);
                return TryBrowser(desktop, point, hit, diagnostic, isDesktop: true);
            }
            catch (COMException) { return null; }
            finally { Release(desktop); }
        }
        finally { Release(windows); }
    }

    static string? TryBrowser(object? browser, Point point, Hit hit, Action<string>? diagnostic, bool isDesktop = false)
    {
        if (browser is not IServiceProvider service) return null;
        object? shellBrowser = null, document = null, focused = null;
        IShellView? view = null;
        try
        {
            var serviceId = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
            var browserId = new Guid("000214E2-0000-0000-C000-000000000046");
            if (service.QueryService(ref serviceId, ref browserId, out shellBrowser) != 0 || shellBrowser is not IShellBrowser active) return null;
            diagnostic?.Invoke("Active shell browser acquired");
            active.ActiveView(out view);
            diagnostic?.Invoke("Active shell view acquired");
            view.GetWindow(out var window);
            diagnostic?.Invoke("Active shell window acquired");
            var underPoint = WindowFromPoint(point);
            if (window == IntPtr.Zero || !(window == hit.ViewWindow || IsChild(window, hit.ViewWindow)) ||
                !(window == underPoint || IsChild(window, underPoint))) return null;
            GetWindowThreadProcessId(window, out uint processId);
            if (processId != hit.ProcessId) return null;
            if (hit.IsBackground && isDesktop) return null;
            document = ((dynamic)browser).Document;
            diagnostic?.Invoke("Shell document acquired");
            // Never consult FocusedItem on the background path. A selected item may
            // remain focused even after the user points at otherwise empty space.
            if (hit.IsBackground) return LocalDocumentFolder(document);
            focused = ((dynamic)document).FocusedItem;
            diagnostic?.Invoke("Shell focused item acquired");
            if (focused is null || (bool)((dynamic)focused).IsFolder || !(bool)((dynamic)focused).IsFileSystem) return null;
            string path = (string)((dynamic)focused).Path;
            string name = (string)((dynamic)focused).Name;
            if (!string.Equals(hit.Name, name, StringComparison.Ordinal) &&
                !string.Equals(hit.Name, Path.GetFileName(path), StringComparison.Ordinal) &&
                !string.Equals(hit.Name, Path.GetFileNameWithoutExtension(path), StringComparison.Ordinal)) return null;
            if (path.Length > 32768 || !Path.IsPathFullyQualified(path)) return null;
            var attributes = File.GetAttributes(path);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Offline | (FileAttributes)0x400000 | (FileAttributes)0x40000)) != 0) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            return Path.GetFullPath(path);
        }
        finally { Release(focused); Release(document); Release(view); Release(shellBrowser); }
    }

    static string? LocalDocumentFolder(object? document)
    {
        object? folder = null, self = null;
        try
        {
            if (document is null) return null;
            folder = ((dynamic)document).Folder;
            if (folder is null) return null;
            self = ((dynamic)folder).Self;
            return self is not null && (bool)((dynamic)self).IsFileSystem && (bool)((dynamic)self).IsFolder
                ? ExistingLocalFolder((string)((dynamic)self).Path) : null;
        }
        finally { Release(self); Release(folder); }
    }

    internal static string? ExistingLocalFolder(string path)
    {
        // Exclude network/virtual targets, extended namespaces, redirection links and cloud placeholders.
        // Only inspect attributes of the path chain: never enumerate a directory to open the menu.
        if (path.Length is < 3 or > 32767 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || !Path.IsPathFullyQualified(path))
            return null;
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full)!;
            if (new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram))
                return null;
            var folder = root;
            foreach (var part in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                folder = Path.Combine(folder, part);
                var attributes = File.GetAttributes(folder);
                if ((attributes & FileAttributes.Directory) == 0 ||
                    (attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline | (FileAttributes)0x440000)) != 0)
                    return null;
            }
            return full;
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        { return null; }
    }

    static void Release(object? value) { if (value is not null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value); }
    // COM vtable order is taken from Windows SDK 10.0.26100 UIAutomationClient.idl / ShObjIdl_core.idl.
    // Unused slots are never invoked; they retain offsets without introducing external UI runtime dependencies.
    [ComImport,Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IAutomation
    {
        void CompareElements(); void CompareRuntimeIds(); void Root(); void FromHandle();
        IElement ElementFromPoint(Point point); IElement GetFocusedElement();
        void RootCache(); void HandleCache(); void PointCache(); void FocusCache(); void CreateWalker(); void ControlWalker(); void ContentWalker(); IWalker RawViewWalker();
    }
    [ComImport,Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IElement
    {
        void SetFocus(); [return:MarshalAs(UnmanagedType.SafeArray,SafeArraySubType=VarEnum.VT_I4)] int[] RuntimeId();
        void FindFirst(); void FindAll(); void FindFirstCache(); void FindAllCache(); void UpdatedCache();
        [return:MarshalAs(UnmanagedType.Struct)] object Property(int id);
    }
    [ComImport,Guid("4042C624-389C-4AFC-A630-9DF854A541FC"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IWalker { IElement Parent(IElement element); }
    [ComImport,Guid("6D5140C1-7436-11CE-8034-00AA006009FA"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IServiceProvider { [PreserveSig] int QueryService(ref Guid service,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out object result); }
    [ComImport,Guid("000214E3-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IShellView { void GetWindow(out IntPtr window); void Help(); }
    [ComImport,Guid("000214E2-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IShellBrowser
    {
        void GetWindow(); void Help(); void InsertMenus(); void SetMenu(); void RemoveMenus(); void StatusText(); void EnableModeless(); void TranslateAccelerator(); void BrowseObject(); void ViewState(); void ControlWindow(); void ControlMessage();
        void ActiveView(out IShellView view);
    }
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int maxCount);
    [DllImport("user32.dll")] static extern bool IsChild(IntPtr parent,IntPtr child);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
}
