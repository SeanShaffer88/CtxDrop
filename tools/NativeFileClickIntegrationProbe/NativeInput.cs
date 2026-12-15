using System.Runtime.InteropServices;

internal sealed record InputReceipt(Point Point, uint Time, uint Message);

/// <summary>Pass-through receipt observer. It ignores every event except this process's random injected tag.</summary>
internal sealed class MouseReceipts : IDisposable
{
    readonly Thread thread;
    readonly HookProc callback;
    readonly ManualResetEventSlim ready = new();
    nint hook;
    uint threadId;
    TaskCompletionSource<InputReceipt>? pending;
    int expectedMessage;
    long expectedTag;
    volatile bool disposed;
    readonly HashSet<nuint> issuedTags = [];
    internal nuint Tag => NewUniqueTag(issuedTags);
    internal static nuint NewUniqueTag(HashSet<nuint> issued)
    {
        nuint tag;
        do { tag = (nuint)System.Security.Cryptography.RandomNumberGenerator.GetInt32(1, int.MaxValue); } while (!issued.Add(tag));
        return tag;
    }
    internal string? Failure { get; private set; }

    internal MouseReceipts()
    {
        InputLease.VerifyAbi();
        callback = OnMouse;
        thread = new Thread(Run) { IsBackground = true, Name = "Owned CtxDrop input receipts" };
        thread.Start();
        try { Fixtures.Require(ready.Wait(TimeSpan.FromSeconds(2)) && hook != 0 && Failure is null, "Input receipt observer did not start."); }
        catch { Dispose(); throw; }
    }
    internal Task<InputReceipt> Expect(uint message, out nuint tag)
    {
        Fixtures.Require(pending is null, "An input receipt is already pending.");
        expectedMessage = (int)message;
        tag = Tag;
        Interlocked.Exchange(ref expectedTag, unchecked((long)tag));
        var signal = new TaskCompletionSource<InputReceipt>(TaskCreationOptions.RunContinuationsAsynchronously);
        Volatile.Write(ref pending, signal); return Wait(signal);
    }
    async Task<InputReceipt> Wait(TaskCompletionSource<InputReceipt> signal)
    {
        try { return await signal.Task.WaitAsync(TimeSpan.FromSeconds(2)); }
        finally { Interlocked.CompareExchange(ref pending, null, signal); }
    }
    void Run()
    {
        threadId = GetCurrentThreadId(); PeekMessage(out _, 0, 0, 0, 0);
        try
        {
            if (disposed) return;
            hook = SetWindowsHookEx(14, callback, GetModuleHandle(null), 0);
            if (hook == 0) Failure = "Owned mouse receipt hook unavailable.";
            ready.Set();
            while (hook != 0 && !disposed && GetMessage(out var message, 0, 0, 0) > 0) { TranslateMessage(ref message); DispatchMessage(ref message); }
        }
        catch (Exception error) { Failure = error.GetType().Name; }
        finally { if (hook != 0) { UnhookWindowsHookEx(hook); hook = 0; } ready.Set(); }
    }
    nint OnMouse(int code, nint message, nint data)
    {
        try
        {
            if (code >= 0 && !disposed && (int)message == Volatile.Read(ref expectedMessage))
            {
                var input = Marshal.PtrToStructure<MouseData>(data);
                if ((input.Flags & 1) != 0 && input.Extra == unchecked((nuint)Interlocked.Read(ref expectedTag)))
                    Interlocked.Exchange(ref pending, null)?.TrySetResult(new(input.Point, input.Time, unchecked((uint)message)));
            }
        }
        catch { /* Observation must never alter or block the input chain. */ }
        return CallNextHookEx(hook, code, message, data);
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        if (threadId != 0) PostThreadMessage(threadId, 0x12, 0, 0);
        Fixtures.Require(thread.Join(2000) && hook == 0, "Owned receipt hook/thread did not stop."); ready.Dispose();
    }
    delegate nint HookProc(int code, nint message, nint data);
    [StructLayout(LayoutKind.Explicit, Size = 32)] internal struct MouseData
    {
        [FieldOffset(0)] public Point Point;
        [FieldOffset(8)] public uint Data;
        [FieldOffset(12)] public uint Flags;
        [FieldOffset(16)] public uint Time;
        [FieldOffset(24)] public nuint Extra;
    }
    [StructLayout(LayoutKind.Explicit, Size = 48)] internal struct Message
    {
        [FieldOffset(0)] public nint Window;
        [FieldOffset(8)] public uint Id;
        [FieldOffset(16)] public nuint WParam;
        [FieldOffset(24)] public nint LParam;
        [FieldOffset(32)] public uint Time;
        [FieldOffset(36)] public Point Point;
        [FieldOffset(44)] public uint Private;
    }
    [DllImport("user32.dll", SetLastError = true)] static extern nint SetWindowsHookEx(int kind, HookProc callback, nint module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern nint GetModuleHandle(string? name);
    [DllImport("user32.dll")] static extern int GetMessage(out Message message, nint window, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PeekMessage(out Message message, nint window, uint min, uint max, uint remove);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref Message message);
    [DllImport("user32.dll")] static extern nint DispatchMessage(ref Message message);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint message, nuint wparam, nint lparam);
}

/// <summary>One owned gesture; successful key-downs are the only keys this lease releases.</summary>
internal sealed class InputLease : IAsyncDisposable
{
    static readonly ushort[] Critical = [0x10, 0x11, 0x12, 0x5B, 0x5C, 0x86, 0x87, 0x46, 0x1B, 1, 2, 4, 5, 6];
    readonly List<ushort> down = [];
    readonly MouseReceipts observer;
    readonly ShellSurface surface;
    readonly Point target;
    readonly int[]? runtimeId;
    bool mouseDown;
    bool releaseAttempted;
    string phase = "ready";
    string? releaseKind;
    int lastSendError;
    Dictionary<string, bool>? knownStates;
    internal int RequestedInputs { get; private set; }
    internal int AcceptedInputs { get; private set; }
    internal static int NativeInputSize => Marshal.SizeOf<Input>();
    internal bool Released { get; private set; }
    internal InputReceipt? ClickReceipt { get; private set; }
    internal LeaseDiagnostics Snapshot() => new(phase, RequestedInputs, AcceptedInputs, down.ToArray(), mouseDown, releaseAttempted, Released, releaseKind, lastSendError, knownStates);

    internal InputLease(MouseReceipts observer, ShellSurface surface, Point target, int[]? runtimeId)
    {
        this.observer = observer; this.surface = surface; this.target = target; this.runtimeId = runtimeId;
        RequireNoUserKeys();
    }
    internal static void RequireNoUserKeys() => Fixtures.Require(Critical.All(key => GetAsyncKeyState(key) >= 0), "A modifier, chord key, Escape or mouse button is already down; no input was sent.");

    async Task Guard(Point? observed = null)
    {
        Point checkedPoint = observed ?? target;
        surface.RequireForeground(); surface.RequireUnoccluded(checkedPoint);
        Fixtures.Require(Critical.Where(key => !down.Contains(key)).All(key => GetAsyncKeyState(key) >= 0), "Unexpected user key/button state; stop input.");
        Fixtures.Require(await ViewObservation.AtPoint(surface, checkedPoint, runtimeId), "Fresh owned item/blank hit identity changed.");
        surface.RequireForeground(); surface.RequireUnoccluded(checkedPoint);
        Fixtures.Require(Critical.Where(key => !down.Contains(key)).All(key => GetAsyncKeyState(key) >= 0), "User state changed during target observation.");
    }
    internal async Task<InputReceipt> Click(ushort[] keys)
    {
        foreach (ushort key in keys)
        {
            Fixtures.Require(key is 0x11 or 0x12 or 0x10 or 0x86 or 0x87 or 0x46, "Unapproved injected key.");
            phase = "before_keydown_guard"; await Guard(); phase = "keydown_packet"; Send([Keyboard(key, false)]); down.Add(key); phase = "keydown_accepted";
        }
        phase = "before_move_guard"; await Guard(); var moved = observer.Expect(0x200, out nuint moveTag); phase = "move_packet"; Send([MouseMove(target, moveTag)]);
        phase = "move_receipt_wait"; var movement = await moved; phase = "move_receipt_received";
        Fixtures.Require(Math.Abs(movement.Point.X - target.X) <= 1 && Math.Abs(movement.Point.Y - target.Y) <= 1, "Injected pointer differs from the owned point.");
        Fixtures.Require(down.All(key => GetAsyncKeyState(key) < 0), "Held chord was not delivered; refuse the click.");
        phase = "before_button_guard"; await Guard(movement.Point); bool swapped = GetSystemMetrics(23) != 0;
        Fixtures.Require(GetCursorPos(out var cursor) && cursor == movement.Point, "Pointer moved before the button packet; no click sent.");
        var clicked = observer.Expect(swapped ? 0x205u : 0x202u, out nuint clickTag);
        var pair = new[] { Mouse(swapped ? 0x8u : 0x2u, clickTag), Mouse(swapped ? 0x10u : 0x4u, clickTag) };
        RequestedInputs += pair.Length;
        uint sent = SendInput((uint)pair.Length, pair, Marshal.SizeOf<Input>()); AcceptedInputs += (int)sent;
        lastSendError = Marshal.GetLastPInvokeError(); phase = "button_packet_returned";
        mouseDown = sent == 1;
        Fixtures.Require(sent == pair.Length, "Mouse packet was partially refused; owned cleanup follows.");
        phase = "button_up_receipt_wait"; ClickReceipt = await clicked; phase = "button_up_receipt_received";
        Fixtures.Require(Math.Abs(ClickReceipt.Point.X - target.X) <= 1 && Math.Abs(ClickReceipt.Point.Y - target.Y) <= 1, "Clicked point changed.");
        return ClickReceipt;
    }

    public async ValueTask DisposeAsync()
    {
        if (releaseAttempted) return; releaseAttempted = true;
        if (!GestureDiagnostics.NeedsCleanup(down.Count, mouseDown))
        {
            phase = "cleanup_no_owned_input"; releaseKind = "no_owned_input"; ReadKnownStates(); Released = true; return;
        }
        releaseKind = "owned_input"; phase = "cleanup_owned_input";
        Exception? failure = null;
        ushort[] ownedKeys = down.ToArray();
        if (mouseDown)
        {
            try { Send([Mouse(GetSystemMetrics(23) != 0 ? 0x10u : 0x4u)]); mouseDown = false; }
            catch (Exception error) { failure = error; }
        }
        foreach (ushort key in ownedKeys.Reverse())
            try { Send([Keyboard(key, true)]); down.Remove(key); } catch (Exception error) { failure ??= error; }
        // A tagged move on the same owned point acknowledges preceding key-ups without polling.
        try
        {
            nint hit = NativeWindows.WindowFromPoint(target); NativeWindows.GetWindowThreadProcessId(hit, out uint pid);
            Fixtures.Require(pid == Environment.ProcessId || (pid == surface.ProcessId && (hit == surface.Window || NativeWindows.IsChild(surface.Window, hit))), "Point became unrelated during key cleanup; no extra pointer packet sent.");
            var moved = observer.Expect(0x200, out nuint moveTag); phase = "cleanup_move_packet"; Send([MouseMove(target, moveTag)]); phase = "cleanup_move_receipt_wait"; await moved;
            Fixtures.Require(ownedKeys.All(key => GetAsyncKeyState(key) >= 0), "An injected key remains down after its key-up acknowledgment.");
            Released = failure is null;
        }
        catch (Exception error) { failure ??= error; }
        finally { ReadKnownStates(); }
        if (failure is not null) throw new InvalidOperationException("Owned input release could not be fully verified.", failure);
    }

    void Send(Input[] inputs)
    {
        RequestedInputs += inputs.Length;
        uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()); AcceptedInputs += (int)sent;
        lastSendError = Marshal.GetLastPInvokeError();
        Fixtures.Require(sent == inputs.Length, "SendInput refused an owned packet (integrity restrictions may apply); no retry or elevation.");
    }
    void ReadKnownStates() => knownStates = new() { ["Ctrl"] = GetAsyncKeyState(0x11) < 0, ["Alt"] = GetAsyncKeyState(0x12) < 0,
        ["F24"] = GetAsyncKeyState(0x87) < 0, ["PrimaryButton"] = GetAsyncKeyState(GetSystemMetrics(23) != 0 ? 2 : 1) < 0 };
    Input Keyboard(ushort key, bool up) => new() { Type = 1, Data = new() { Keyboard = new() { VirtualKey = key, Flags = up ? 2u : 0, Extra = observer.Tag } } };
    Input Mouse(uint flags, nuint? tag = null) => new() { Type = 0, Data = new() { Mouse = new() { Flags = flags, Extra = tag ?? observer.Tag } } };
    Input MouseMove(Point point, nuint tag)
    {
        int left = GetSystemMetrics(76), top = GetSystemMetrics(77), width = GetSystemMetrics(78), height = GetSystemMetrics(79);
        Fixtures.Require(width > 1 && height > 1 && point.X >= left && point.X < left + width && point.Y >= top && point.Y < top + height, "Point is outside the virtual screen.");
        return new() { Type = 0, Data = new() { Mouse = new() { X = (int)Math.Round((point.X - left) * 65535.0 / (width - 1)), Y = (int)Math.Round((point.Y - top) * 65535.0 / (height - 1)), Flags = 0xC001, Extra = tag } } };
    }
    [StructLayout(LayoutKind.Explicit, Size = 40)] internal struct Input { [FieldOffset(0)] public uint Type; [FieldOffset(8)] public InputUnion Data; }
    [StructLayout(LayoutKind.Explicit, Size = 32)] internal struct InputUnion { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyboardInput Keyboard; }
    [StructLayout(LayoutKind.Explicit, Size = 32)] internal struct MouseInput
    {
        [FieldOffset(0)] public int X;
        [FieldOffset(4)] public int Y;
        [FieldOffset(8)] public uint Data;
        [FieldOffset(12)] public uint Flags;
        [FieldOffset(16)] public uint Time;
        [FieldOffset(24)] public nuint Extra;
    }
    [StructLayout(LayoutKind.Explicit, Size = 24)] internal struct KeyboardInput
    {
        [FieldOffset(0)] public ushort VirtualKey;
        [FieldOffset(2)] public ushort Scan;
        [FieldOffset(4)] public uint Flags;
        [FieldOffset(8)] public uint Time;
        [FieldOffset(16)] public nuint Extra;
    }
    internal static void VerifyAbi()
    {
        Fixtures.Require(IntPtr.Size == 8 && Marshal.SizeOf<Input>() == 40 && Marshal.OffsetOf<Input>(nameof(Input.Data)) == 8 &&
            Marshal.SizeOf<MouseInput>() == 32 && Marshal.OffsetOf<MouseInput>(nameof(MouseInput.Extra)) == 24 &&
            Marshal.SizeOf<MouseReceipts.MouseData>() == 32 && Marshal.OffsetOf<MouseReceipts.MouseData>(nameof(MouseReceipts.MouseData.Extra)) == 24 &&
            Marshal.SizeOf<MouseReceipts.Message>() == 48, "The probe requires the declared Windows x64 input ABI.");
    }
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
}
