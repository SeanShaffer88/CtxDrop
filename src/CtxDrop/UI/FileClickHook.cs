using System.Runtime.InteropServices;

namespace CtxDrop.UI;

/// <summary>A pass-through event hook. Only matching clicks leave this dedicated message-loop thread.</summary>
internal sealed class FileClickHook : IDisposable
{
    readonly FileClickSettings settings;
    readonly Action<Point> click;
    readonly Thread thread;
    readonly HookProc callback;
    readonly ManualResetEventSlim ready = new();
    IntPtr hook;
    uint threadId, lastClick;
    bool hasClick;
    volatile bool disposed;
    int disposeStarted, readyDisposed;
    long latestPoint;
    public string? Failure { get; private set; }
    public Point LatestPoint { get { long point = Interlocked.Read(ref latestPoint); return new(unchecked((int)point), unchecked((int)(point >> 32))); } }

    public FileClickHook(FileClickSettings settings, Action<Point> click)
    {
        this.settings = settings.Copy(); this.click = click; callback = OnMouse;
        thread = new Thread(Run) { IsBackground = true, Name = "CtxDrop mouse events" };
        thread.Start();
        if (!ready.Wait(TimeSpan.FromSeconds(1))) { Failure = "Mouse event listener did not start."; Dispose(); }
    }
    void Run()
    {
        threadId = GetCurrentThreadId();
        // Create the queue before another thread can post its shutdown message.
        PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
        try
        {
            hook = SetWindowsHookEx(14, callback, GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero) Failure = "Mouse event listener is unavailable.";
            ready.Set();
            if (hook != IntPtr.Zero && !disposed) while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref message); DispatchMessage(ref message); }
        }
        finally { if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; } ready.Set(); if (disposed) DisposeReady(); }
    }
    IntPtr OnMouse(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0 && !disposed)
        {
            var input = Marshal.PtrToStructure<MouseInput>(data);
            Interlocked.Exchange(ref latestPoint, unchecked((long)(uint)input.Point.X | ((long)input.Point.Y << 32)));
            bool swapped = GetSystemMetrics(23) != 0;
            if ((int)message == (swapped ? 0x205 : 0x202))
            {
                uint modifiers = (Down(0x12) ? 1u : 0) | (Down(0x11) ? 2u : 0) | (Down(0x10) ? 4u : 0) | (Down(0x5B) || Down(0x5C) ? 8u : 0);
                if (FileClickGesture.Matches(settings, modifiers, settings.VirtualKey != 0 && Down((int)settings.VirtualKey)) &&
                    (!hasClick || !FileClickGesture.WithinDebounce(lastClick, input.Time)))
                {
                    hasClick = true; lastClick = input.Time;
                    // Consumer only enqueues the immutable point. No COM, UI or file reads here.
                    try { click(input.Point); } catch { /* Input must always continue through the hook chain. */ }
                }
            }
        }
        return CallNextHookEx(hook, code, message, data);
    }
    static bool Down(int key) => GetAsyncKeyState(key) < 0;
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposeStarted, 1) != 0) return;
        disposed = true;
        if (threadId != 0) PostThreadMessage(threadId, 0x12, IntPtr.Zero, IntPtr.Zero);
        if (Thread.CurrentThread != thread && thread.Join(1000)) DisposeReady();
        // A delayed startup thread disposes the event in its own finally after its last signal.
    }
    void DisposeReady() { if (Interlocked.Exchange(ref readyDisposed, 1) == 0) ready.Dispose(); }
    delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);
    [StructLayout(LayoutKind.Sequential)] struct MouseInput { public Point Point; public uint MouseData, Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] struct Message { public IntPtr Window; public uint Id; public UIntPtr WParam; public IntPtr LParam; public uint Time; public Point Point; public uint Private; }
    [DllImport("user32.dll", SetLastError=true)] static extern IntPtr SetWindowsHookEx(int kind, HookProc callback, IntPtr module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] static extern int GetMessage(out Message message, IntPtr window, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PeekMessage(out Message message, IntPtr window, uint min, uint max, uint remove);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref Message message);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref Message message);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint message, IntPtr wparam, IntPtr lparam);
}
