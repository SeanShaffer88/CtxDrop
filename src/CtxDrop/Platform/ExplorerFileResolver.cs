using System.Runtime.InteropServices;

namespace CtxDrop.Platform;

/// <summary>Read-only, fail-closed bridge between the actual hit-tested item and its active shell view.</summary>
internal static class ExplorerFileResolver
{
    sealed record Hit(int ProcessId, IntPtr ViewWindow, string Name, int[] RuntimeId);
    static int active;

    public static async Task<string?> ResolveAsync(Point point, CancellationToken cancellation, Action<string>? diagnostic = null)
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
            diagnostic?.Invoke(path is null ? "Shell item rejected" : "Shell item accepted");
            var after = await OnApartment(() => HitTest(point, diagnostic), ApartmentState.MTA, diagnostic).ConfigureAwait(false);
            return after is not null && hit.ProcessId == after.ProcessId && hit.ViewWindow == after.ViewWindow &&
                hit.RuntimeId.SequenceEqual(after.RuntimeId) ? path : null;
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
            if (item is null || Convert.ToInt32(item.Property(30002)) != processId) { diagnostic?.Invoke("Point has no Explorer file-item ancestor"); return null; }
            var rectangle = item.Property(30001) as double[];
            if (rectangle is not { Length: 4 } || !double.IsFinite(rectangle[0]) || !double.IsFinite(rectangle[1]) ||
                !new RectangleF((float)rectangle[0], (float)rectangle[1], (float)rectangle[2], (float)rectangle[3]).Contains(point)) { diagnostic?.Invoke("Point is outside item bounds"); return null; }
            var focus = Keep(automation.GetFocusedElement());
            var focusedItem = ItemAncestor(focus, walker, Keep);
            if (focusedItem is null || !item.RuntimeId().SequenceEqual(focusedItem.RuntimeId())) { diagnostic?.Invoke("Point item is not focused"); return null; }
            var name = item.Property(30005) as string;
            if (string.IsNullOrEmpty(name) || name.Length > 32768) return null;
            IntPtr viewWindow = IntPtr.Zero;
            var ancestor = item;
            for (int depth = 0; depth < 8; depth++)
            {
                int handle = Convert.ToInt32(ancestor.Property(30020));
                if (handle != 0) { viewWindow = new IntPtr(handle); break; }
                ancestor = walker.Parent(ancestor);
                if (ancestor is null) break;
                Keep(ancestor);
            }
            return viewWindow == IntPtr.Zero ? null : new Hit((int)processId, viewWindow, name, item.RuntimeId());
        }
        finally { for (int i = held.Count - 1; i >= 0; i--) Release(held[i]); }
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

    static string? ShellPath(Point point, Hit hit, Action<string>? diagnostic)
    {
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
                return TryBrowser(desktop, point, hit, diagnostic);
            }
            catch (COMException) { return null; }
            finally { Release(desktop); }
        }
        finally { Release(windows); }
    }

    static string? TryBrowser(object? browser, Point point, Hit hit, Action<string>? diagnostic)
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
            document = ((dynamic)browser).Document;
            diagnostic?.Invoke("Shell document acquired");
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
    [DllImport("user32.dll")] static extern bool IsChild(IntPtr parent,IntPtr child);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
}
