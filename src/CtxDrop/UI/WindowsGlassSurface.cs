using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace CtxDrop.UI;

/// <summary>A per-window Windows backdrop and alpha-aware frame. Child controls remain opaque.</summary>
internal sealed class WindowsGlassSurface : NativeWindow, IDisposable
{
    readonly Form form;
    readonly Func<string?> theme;
    readonly Func<int> opacity;
    readonly Func<Color> tint;
    readonly int logicalRim;
    readonly Action? refreshed;
    readonly Func<int>? headerBottom;
    readonly List<OpaqueIsland> islands = [];
    nint ownedHandle;
    bool pending, applying, disposed, paintInitialized, applied, paintFailed;
    internal GlassAppearancePolicy.State State { get; private set; }
    internal string? LastFailure { get; private set; }
    internal bool? ResetSucceeded { get; private set; }
    internal bool Requested => State == GlassAppearancePolicy.State.Requested && applied;
    internal string Description => State switch
    {
        GlassAppearancePolicy.State.Requested => Loc.T("glass.active", "Windows glass. Text stays opaque."),
        GlassAppearancePolicy.State.HighContrast => Loc.T("glass.highContrast", "Solid background: Windows high contrast is on."),
        GlassAppearancePolicy.State.TransparencyDisabled => Loc.T("glass.transparencyDisabled", "Solid background: Windows transparency is off."),
        GlassAppearancePolicy.State.TransparencyUnknown => Loc.T("glass.transparencyUnknown", "Solid background: Windows transparency is unavailable."),
        GlassAppearancePolicy.State.Unsupported => Loc.T("glass.unsupported", "Solid background: this Windows version does not support glass."),
        GlassAppearancePolicy.State.CompositionUnavailable => Loc.T("glass.compositionUnavailable", "Solid background: Windows composition is unavailable."),
        GlassAppearancePolicy.State.NativeFailure => Loc.T("glass.nativeFailure", "Solid background: Windows glass is unavailable."),
        _ => ""
    };

    internal WindowsGlassSurface(Form form, Func<string?> theme, Func<int> opacity, Func<Color> tint, int logicalRim = 8, Action? refreshed = null, Func<int>? headerBottom = null)
    {
        this.form = form; this.theme = theme; this.opacity = opacity; this.tint = tint;
        this.logicalRim = logicalRim; this.refreshed = refreshed;
        this.headerBottom = headerBottom;
        form.HandleCreated += Created; form.HandleDestroyed += Destroyed; form.Disposed += FormDisposed;
        form.Activated += Changed; form.DpiChanged += DpiChanged; form.Resize += Changed;
        if (form.IsHandleCreated) Created(form, EventArgs.Empty);
    }

    void Created(object? sender, EventArgs e)
    {
        if (disposed || form.Disposing) return;
        ownedHandle = form.Handle; AssignHandle(ownedHandle);
        paintFailed = false;
        paintInitialized = Api.BufferedPaintInit() == 0;
        if (!paintInitialized) LastFailure = "The Windows buffered-paint service could not be initialized.";
        Apply();
    }
    void Destroyed(object? sender, EventArgs e)
    {
        applied = false; pending = false; ownedHandle = 0;
        ReleaseHandle();
        if (paintInitialized) { Api.BufferedPaintUnInit(); paintInitialized = false; }
    }
    void FormDisposed(object? sender, EventArgs e) => Dispose();
    void Changed(object? sender, EventArgs e) => QueueApply();
    void DpiChanged(object? sender, DpiChangedEventArgs e) => QueueApply();
    internal void Refresh() => Apply();
    internal void SealOpaqueControls(params Control[] controls)
    {
        foreach (var control in controls)
        {
            if (control.FindForm() != form) throw new ArgumentException("A glass island must belong to this form.");
            islands.Add(new OpaqueIsland(this, control));
        }
    }
    void QueueApply()
    {
        if (disposed || applying || pending || ownedHandle == 0 || form.IsDisposed || form.Disposing) return;
        pending = true;
        try { form.BeginInvoke(() => { pending = false; if (!disposed && ownedHandle != 0 && !form.Disposing) Apply(); }); }
        catch (InvalidOperationException) { pending = false; }
    }
    internal static bool? ReadTransparency()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("EnableTransparency") is int value ? value != 0 : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }
    void Apply()
    {
        if (disposed || applying || ownedHandle == 0 || form.IsDisposed || form.Disposing) return;
        applying = true;
        try
        {
            Theme.Apply(Theme.Current);
            var palette = Theme.For(theme());
            Native.ApplyChrome(ownedHandle, palette.IsDark, rounded: true, border: Theme.RgbOf(palette.Border));
            bool supported = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621);
            bool composition = Api.DwmIsCompositionEnabled(out bool enabled) == 0 && enabled;
            State = GlassAppearancePolicy.Evaluate(theme(), supported, composition, ReadTransparency(), SystemInformation.HighContrast, !paintFailed && paintInitialized);
            if (theme() == "glass" && form.Opacity != 1) form.Opacity = 1;
            if (State == GlassAppearancePolicy.State.Requested)
            {
                int value = 3;
                int rim = Rim;
                var margins = new Api.Margins(rim, rim, TopMargin, rim);
                int set = Api.DwmSetWindowAttribute(ownedHandle, 38, ref value, sizeof(int));
                int extend = Api.DwmExtendFrameIntoClientArea(ownedHandle, ref margins);
                int read = Api.DwmGetWindowAttribute(ownedHandle, 38, out int actual, sizeof(int));
                bool success = set == 0 && extend == 0 && read == 0 && actual == 3;
                if (!success) { State = GlassAppearancePolicy.State.NativeFailure; LastFailure = $"DWM backdrop set={set:X8}, frame={extend:X8}, read={read:X8}, type={actual}"; }
                applied = success;
            }
            if (State != GlassAppearancePolicy.State.Requested) Reset();
            refreshed?.Invoke(); form.Invalidate();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or ExternalException)
        {
            State = GlassAppearancePolicy.State.NativeFailure; LastFailure = ex.Message;
            try { Reset(); } catch (Exception reset) when (reset is DllNotFoundException or EntryPointNotFoundException or ExternalException) { LastFailure += "; reset: " + reset.Message; }
            refreshed?.Invoke(); form.Invalidate();
        }
        finally { applying = false; }
    }
    int Rim => Math.Max(1, (int)Math.Round(logicalRim * form.DeviceDpi / 96.0));
    int TopMargin => Math.Clamp(headerBottom?.Invoke() ?? Rim, Rim, Math.Max(Rim, form.ClientSize.Height));
    void Reset()
    {
        if (ownedHandle == 0) return;
        int value = 1; int backdrop = Api.DwmSetWindowAttribute(ownedHandle, 38, ref value, sizeof(int));
        var margins = default(Api.Margins); int frame = Api.DwmExtendFrameIntoClientArea(ownedHandle, ref margins);
        ResetSucceeded = backdrop == 0 && frame == 0;
        if (!ResetSucceeded.Value)
        {
            string failure = $"DWM reset backdrop={backdrop:X8}, frame={frame:X8}";
            if (LastFailure is null) LastFailure = failure;
            else if (!LastFailure.Contains(failure, StringComparison.Ordinal)) LastFailure += "; " + failure;
        }
        applied = false;
    }
    protected override void WndProc(ref Message m)
    {
        int message = m.Msg;
        base.WndProc(ref m);
        if (message == 0x000F && Requested) PaintFrame();
        else if (message is 0x001A or 0x031A or 0x031E or 0x0320) QueueApply();
    }
    void PaintFrame()
    {
        if (ownedHandle == 0 || disposed || !paintInitialized) return;
        int rim = Math.Min(Rim, Math.Min(form.ClientSize.Width, form.ClientSize.Height) / 3);
        int width = form.ClientSize.Width, height = form.ClientSize.Height;
        if (rim <= 0) return;
        int top = TopMargin;
        var regions = new[] { new Rectangle(0, 0, width, top), new Rectangle(0, top, rim, height - top),
            new Rectangle(width - rim, top, rim, height - top), new Rectangle(rim, height - rim, width - rim * 2, rim) };
        nint dc = Api.GetDC(ownedHandle);
        bool success = dc != 0;
        try { if (success) foreach (var region in regions) if (!Api.PaintTint(dc, region, tint(), (byte)(GlassAppearancePolicy.BackgroundOpacity(opacity()) * 255 / 100))) { success = false; break; } }
        finally { if (dc != 0) Api.ReleaseDC(ownedHandle, dc); }
        if (!success) { paintFailed = true; applied = false; LastFailure = "The alpha-aware glass frame could not be painted. Solid fallback requested."; QueueApply(); }
    }
    internal void PaintHeader(Graphics graphics, Rectangle bounds, IEnumerable<Rectangle> opaqueIslands)
    {
        if (!Requested || disposed || ownedHandle == 0) return;
        nint dc = graphics.GetHdc(); int saved = Api.SaveDC(dc); bool success = saved != 0;
        try
        {
            if (success) foreach (var island in opaqueIslands)
                if (Api.ExcludeClipRect(dc, island.Left, island.Top, island.Right, island.Bottom) == 0) { success = false; break; }
            if (success) success = Api.PaintTint(dc, bounds, tint(), (byte)(GlassAppearancePolicy.BackgroundOpacity(opacity()) * 255 / 100));
        }
        finally { if (saved != 0 && !Api.RestoreDC(dc, saved)) success = false; graphics.ReleaseHdc(dc); }
        if (!success) { paintFailed = true; applied = false; LastFailure = "The alpha-aware header could not be painted. Solid fallback requested."; QueueApply(); }
    }
    void OpaqueFailure()
    {
        paintFailed = true; applied = false;
        LastFailure = "An owned glass content island could not retain opaque pixels. Solid fallback requested.";
        QueueApply();
    }
    const int WM_PAINT = 0x000F, WM_SETTEXT = 0x000C, WM_SETFOCUS = 0x0007, WM_KILLFOCUS = 0x0008;
    const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_CHAR = 0x0102, WM_HSCROLL = 0x0114, WM_VSCROLL = 0x0115;
    const int WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202, WM_LBUTTONDBLCLK = 0x0203;
    const int WM_CUT = 0x0300, WM_PASTE = 0x0302, WM_CLEAR = 0x0303, WM_UNDO = 0x0304;
    const int EM_SETSEL = 0x00B1, EM_REPLACESEL = 0x00C2, EM_UNDO = 0x00C7, EM_SCROLLCARET = 0x00B7;
    const int WM_IME_COMPOSITION = 0x010F, WM_IME_ENDCOMPOSITION = 0x010E;
    internal static bool ShouldSealIsland(bool requested, bool edit, int message, bool leftButtonDown = false) =>
        requested && (message == WM_PAINT || edit && (message switch
        {
            WM_CHAR or WM_KEYDOWN or WM_KEYUP or WM_SETTEXT or WM_SETFOCUS or WM_KILLFOCUS or
            WM_CUT or WM_PASTE or WM_CLEAR or WM_UNDO or EM_SETSEL or EM_REPLACESEL or EM_UNDO or EM_SCROLLCARET or
            WM_LBUTTONDOWN or WM_LBUTTONUP or WM_LBUTTONDBLCLK or WM_HSCROLL or WM_VSCROLL or
            WM_IME_COMPOSITION or WM_IME_ENDCOMPOSITION => true,
            WM_MOUSEMOVE => leftButtonDown,
            _ => false
        }));
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var island in islands) island.Dispose(); islands.Clear();
        form.HandleCreated -= Created; form.HandleDestroyed -= Destroyed; form.Disposed -= FormDisposed;
        form.Activated -= Changed; form.DpiChanged -= DpiChanged; form.Resize -= Changed;
        if (ownedHandle != 0) { try { Reset(); } catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { } }
        ReleaseHandle(); ownedHandle = 0;
        if (paintInitialized) { Api.BufferedPaintUnInit(); paintInitialized = false; }
    }

    sealed class OpaqueIsland : NativeWindow, IDisposable
    {
        readonly WindowsGlassSurface owner;
        readonly Control control;
        nint owned;
        bool disposed, sealing;
        internal OpaqueIsland(WindowsGlassSurface owner, Control control)
        {
            this.owner = owner; this.control = control;
            control.HandleCreated += Created; control.HandleDestroyed += Destroyed;
            if (control.IsHandleCreated) Created(control, EventArgs.Empty);
        }
        void Created(object? sender, EventArgs e)
        {
            if (disposed || owner.disposed || control.Disposing || control.FindForm() != owner.form || !control.IsHandleCreated) return;
            owned = control.Handle; AssignHandle(owned);
        }
        void Destroyed(object? sender, EventArgs e) { owned = 0; ReleaseHandle(); }
        protected override void WndProc(ref Message message)
        {
            nint dispatched = message.HWnd;
            int kind = message.Msg;
            bool leftButton = kind == WM_MOUSEMOVE && (message.WParam.ToInt64() & 1) != 0;
            base.WndProc(ref message);
            if (!ShouldSealIsland(owner.Requested, control is TextBoxBase, kind, leftButton) || sealing || disposed || owner.disposed ||
                owned == 0 || dispatched != owned || control.Disposing || control.IsDisposed || !control.IsHandleCreated || control.Handle != dispatched ||
                control.FindForm() != owner.form || owner.form.Disposing || owner.form.IsDisposed || !owner.form.IsHandleCreated || owner.form.Handle != owner.ownedHandle) return;
            sealing = true;
            try
            {
                var area = control.ClientRectangle;
                if (area.Width <= 0 || area.Height <= 0) return;
                nint dc = Api.GetDC(dispatched); bool success = dc != 0;
                try { if (success) success = Api.PreserveOpaque(dc, area); }
                finally { if (dc != 0 && Api.ReleaseDC(dispatched, dc) == 0) success = false; }
                if (!success) owner.OpaqueFailure();
            }
            finally { sealing = false; }
        }
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            control.HandleCreated -= Created; control.HandleDestroyed -= Destroyed;
            owned = 0; ReleaseHandle();
        }
    }

    static class Api
    {
        [StructLayout(LayoutKind.Sequential)] internal struct Margins
        {
            internal int Left, Right, Top, Bottom;
            internal Margins(int left, int right, int top, int bottom) { Left = left; Right = right; Top = top; Bottom = bottom; }
        }
        [StructLayout(LayoutKind.Sequential)] struct Rect { internal int Left, Top, Right, Bottom; }
        [DllImport("dwmapi.dll")] internal static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
        [DllImport("dwmapi.dll")] internal static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
        [DllImport("dwmapi.dll")] internal static extern int DwmExtendFrameIntoClientArea(nint hwnd, ref Margins margins);
        [DllImport("dwmapi.dll")] internal static extern int DwmIsCompositionEnabled([MarshalAs(UnmanagedType.Bool)] out bool enabled);
        [DllImport("uxtheme.dll")] internal static extern int BufferedPaintInit();
        [DllImport("uxtheme.dll")] internal static extern int BufferedPaintUnInit();
        [DllImport("uxtheme.dll")] static extern nint BeginBufferedPaint(nint dc, ref Rect rect, int format, nint parameters, out nint bufferDc);
        [DllImport("uxtheme.dll")] static extern int BufferedPaintSetAlpha(nint buffer, nint rect, byte alpha);
        [DllImport("uxtheme.dll")] static extern int EndBufferedPaint(nint buffer, [MarshalAs(UnmanagedType.Bool)] bool update);
        [DllImport("gdi32.dll")] static extern nint CreateSolidBrush(uint color);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(nint obj);
        [DllImport("gdi32.dll")] internal static extern int SaveDC(nint dc);
        [DllImport("gdi32.dll")] internal static extern bool RestoreDC(nint dc, int saved);
        [DllImport("gdi32.dll")] internal static extern int ExcludeClipRect(nint dc, int left, int top, int right, int bottom);
        [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool BitBlt(nint destination, int x, int y, int width, int height, nint source, int sourceX, int sourceY, uint operation);
        [DllImport("user32.dll")] static extern int FillRect(nint dc, ref Rect rect, nint brush);
        [DllImport("user32.dll")] internal static extern nint GetDC(nint window);
        [DllImport("user32.dll")] internal static extern int ReleaseDC(nint window, nint dc);
        internal static bool PaintTint(nint dc, Rectangle area, Color tint, byte alpha)
        {
            var rect = new Rect { Left = area.Left, Top = area.Top, Right = area.Right, Bottom = area.Bottom };
            nint buffer = BeginBufferedPaint(dc, ref rect, 2, 0, out nint target);
            if (buffer == 0 || target == 0) { if (buffer != 0) EndBufferedPaint(buffer, false); return false; }
            uint color = (uint)(tint.R * alpha / 255) | ((uint)(tint.G * alpha / 255) << 8) | ((uint)(tint.B * alpha / 255) << 16);
            nint brush = CreateSolidBrush(color); bool success = false;
            try { success = brush != 0 && FillRect(target, ref rect, brush) != 0 && BufferedPaintSetAlpha(buffer, 0, alpha) == 0; }
            finally { if (brush != 0 && !DeleteObject(brush)) success = false; if (EndBufferedPaint(buffer, success) != 0) success = false; }
            return success;
        }
        internal static bool PreserveOpaque(nint dc, Rectangle area)
        {
            var rect = new Rect { Left = area.Left, Top = area.Top, Right = area.Right, Bottom = area.Bottom };
            nint buffer = BeginBufferedPaint(dc, ref rect, 2, 0, out nint target);
            if (buffer == 0 || target == 0) { if (buffer != 0) EndBufferedPaint(buffer, false); return false; }
            bool success = false;
            try { success = BitBlt(target, area.Left, area.Top, area.Width, area.Height, dc, area.Left, area.Top, 0x00CC0020) && BufferedPaintSetAlpha(buffer, 0, 255) == 0; }
            finally { if (EndBufferedPaint(buffer, success) != 0) success = false; }
            return success;
        }
    }
}
