using System.Runtime.InteropServices;

internal sealed record ItemPoint(string Name, int[] RuntimeId, Rectangle Bounds)
{
    internal Point Center => new(Bounds.Left + Bounds.Width / 2, Bounds.Top + Bounds.Height / 2);
}
internal sealed record SurfaceItems(ItemPoint[] Owned, Rectangle[] AllItemBounds);

internal static class ViewObservation
{
    static int activeWorker;
    internal static bool WorkerStillActive => Volatile.Read(ref activeWorker) != 0;
    internal static Task<SurfaceItems> Scan(ShellSurface surface) => OnMta(() =>
    {
        using var automation = new Automation();
        var root = automation.Keep(automation.Client.FromHandle(surface.Window));
        var owned = new List<ItemPoint>(); var rectangles = new List<Rectangle>(); int visited = 0;
        void Visit(IElement element, int depth)
        {
            Fixtures.Require(++visited <= 4096 && depth <= 20, "UIA view exceeds bounded traversal.");
            int control = Convert.ToInt32(element.Property(30003));
            if (control is 50007 or 50029 && Convert.ToInt32(element.Property(30002)) == surface.ProcessId && Bounds(element) is { } rectangle)
            {
                rectangles.Add(rectangle);
                string? name = element.Property(30005) as string;
                if (name is not null && name.Length <= 512 && surface.Names.Contains(name) && !Convert.ToBoolean(element.Property(30022)))
                    owned.Add(new(name, element.RuntimeId(), rectangle));
            }
            var child = automation.Walker.FirstChild(element);
            while (child is not null)
            {
                automation.Keep(child); Visit(child, depth + 1); child = automation.Walker.NextSibling(child);
            }
        }
        Visit(root, 0); return new SurfaceItems(owned.ToArray(), rectangles.ToArray());
    });

    internal static Task<bool> AtPoint(ShellSurface surface, Point point, int[]? runtimeId) => OnMta(() =>
    {
        using var automation = new Automation();
        var item = automation.ItemAt(point);
        if (item is null) return runtimeId is null;
        return runtimeId is not null && Convert.ToInt32(item.Property(30002)) == surface.ProcessId &&
            surface.Names.Contains(item.Property(30005) as string ?? "") && item.RuntimeId().SequenceEqual(runtimeId) && Bounds(item)?.Contains(point) == true;
    });

    internal static void FocusActions(Action? preAction, Action select, Action focus, CancellationToken lifetime = default)
    {
        lifetime.ThrowIfCancellationRequested();
        preAction?.Invoke();
        lifetime.ThrowIfCancellationRequested();
        select();
        lifetime.ThrowIfCancellationRequested();
        focus();
    }

    internal static Task SelectAndFocus(ShellSurface surface, ItemPoint item, Action? preAction = null, CancellationToken lifetime = default) => OnMta(() =>
    {
        lifetime.ThrowIfCancellationRequested();
        using var automation = new Automation();
        var element = automation.ItemAt(item.Center);
        Fixtures.Require(element is not null && Convert.ToInt32(element.Property(30002)) == surface.ProcessId &&
            element.RuntimeId().SequenceEqual(item.RuntimeId) && surface.Names.Contains(element.Property(30005) as string ?? ""), "Owned setup item changed.");
        // Test setup only, after explicit input approval. This does not invoke the production resolver.
        var selection = (ISelectionItem)automation.Keep(element!.Pattern(10010));
        FocusActions(preAction, selection.Select, element.SetFocus, lifetime); return true;
    });

    internal static async Task<Point> Blank(ShellSurface surface, SurfaceItems snapshot)
    {
        var area = surface.ClientBounds();
        // Bounded geometry search over one fresh view snapshot; no repeated input or polling.
        foreach (var fraction in new[] { (9, 9), (8, 9), (9, 8), (7, 9), (5, 9), (9, 5), (5, 5), (2, 9) })
        {
            var point = new Point(area.Left + area.Width * fraction.Item1 / 10, area.Top + area.Height * fraction.Item2 / 10);
            if (snapshot.AllItemBounds.Any(rectangle => rectangle.Contains(point))) continue;
            surface.RequireUnoccluded(point);
            if (await AtPoint(surface, point, null)) return point;
        }
        throw new InvalidDataException("No fresh unoccluded blank point was found; stop for controlled observation.");
    }

    static Rectangle? Bounds(IElement element)
    {
        var values = element.Property(30001) as double[];
        if (values is not { Length: 4 } || values.Any(value => !double.IsFinite(value) || Math.Abs(value) > 100000) || values[2] < 3 || values[3] < 3) return null;
        return Rectangle.FromLTRB((int)Math.Ceiling(values[0]), (int)Math.Ceiling(values[1]), (int)Math.Floor(values[0] + values[2]), (int)Math.Floor(values[1] + values[3]));
    }

    static Task<T> OnMta<T>(Func<T> action)
    {
        Fixtures.Require(Interlocked.CompareExchange(ref activeWorker, 1, 0) == 0, "A prior UIA worker is still active; abort the run instead of starting another.");
        var signal = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            T? result = default; Exception? failure = null;
            try { result = action(); } catch (Exception error) { failure = error; }
            finally { Volatile.Write(ref activeWorker, 0); }
            if (failure is null) signal.TrySetResult(result!); else signal.TrySetException(failure);
        }) { IsBackground = true, Name = "Owned CtxDrop probe UIA" };
        thread.SetApartmentState(ApartmentState.MTA); thread.Start();
        return signal.Task.WaitAsync(TimeSpan.FromSeconds(3));
    }

    sealed class Automation : IDisposable
    {
        readonly List<object> held = [];
        internal IAutomation Client { get; }
        internal IWalker Walker { get; }
        internal Automation()
        {
            Client = Keep((IAutomation)Activator.CreateInstance(Type.GetTypeFromCLSID(new("FF48DBA4-60EF-4201-AA87-54103EEF594E"), true)!)!);
            Walker = Keep(Client.RawViewWalker());
        }
        internal T Keep<T>(T value) where T : class { held.Add(value); return value; }
        internal IElement? ItemAt(Point point)
        {
            var element = Keep(Client.FromPoint(point));
            for (int depth = 0; depth < 8; depth++)
            {
                if (Convert.ToInt32(element.Property(30003)) is 50007 or 50029) return element;
                var parent = Walker.Parent(element); if (parent is null) break; element = Keep(parent);
            }
            return null;
        }
        public void Dispose() { for (int i = held.Count - 1; i >= 0; i--) if (Marshal.IsComObject(held[i])) Marshal.ReleaseComObject(held[i]); }
    }

    // Windows SDK UIAutomationClient.idl vtable order, matching the canonical resolver.
    // Sources: IUIAutomation::ElementFromHandle, IUIAutomationTreeWalker and IUIAutomationElement::SetFocus.
    [ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IAutomation
    {
        void CompareElements(); void CompareRuntimeIds(); void Root(); IElement FromHandle(nint window);
        IElement FromPoint(Point point); IElement GetFocusedElement(); void RootCache(); void HandleCache(); void PointCache(); void FocusCache();
        void CreateWalker(); void ControlWalker(); void ContentWalker(); IWalker RawViewWalker();
    }
    [ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IElement
    {
        void SetFocus(); [return: MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_I4)] int[] RuntimeId();
        void FindFirst(); void FindAll(); void FindFirstCache(); void FindAllCache(); void UpdatedCache();
        [return: MarshalAs(UnmanagedType.Struct)] object Property(int id);
        void PropertyEx(); void CachedProperty(); void CachedPropertyEx(); void PatternAs(); void CachedPatternAs();
        [return: MarshalAs(UnmanagedType.IUnknown)] object Pattern(int id);
    }
    [ComImport, Guid("4042C624-389C-4AFC-A630-9DF854A541FC"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IWalker
    { IElement? Parent(IElement element); IElement? FirstChild(IElement element); void LastChild(); IElement? NextSibling(IElement element); }
    [ComImport, Guid("A8EFA66A-0FDA-421A-9194-38021F3578EA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ISelectionItem { void Select(); }
}
