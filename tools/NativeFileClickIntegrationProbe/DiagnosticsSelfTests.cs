using System.Text.Json;

internal static class DiagnosticsSelfTests
{
    static void VerifyBootstrapEvidence()
    {
        const long window = 0x123456789;
        var payload = GestureDiagnostics.BootstrapEvidence(new((nint)window, 7, "WorkerW"), "owned.pdf", [3, 9]);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(payload, Fixtures.Json));
        var root = json.RootElement;
        Fixtures.Require(root.GetProperty("Window").ValueKind == JsonValueKind.Number && root.GetProperty("Window").GetInt64() == window &&
            root.GetProperty("ProcessId").GetUInt32() == 7 && root.GetProperty("ClassName").GetString() == "WorkerW" &&
            root.GetProperty("path").GetString() == "owned.pdf" && root.GetProperty("RuntimeId").EnumerateArray().Select(value => value.GetInt32()).SequenceEqual(new[] { 3, 9 }),
            "Bootstrap evidence lost its numeric 64-bit window or expected fields.");
    }

    static void VerifyFocusLifetime()
    {
        var steps = new List<string>();
        void Canceled(Action action)
        {
            bool canceled = false;
            try { action(); } catch (OperationCanceledException) { canceled = true; }
            Fixtures.Require(canceled, "Expired focus lifetime was accepted.");
        }
        using var expired = new CancellationTokenSource(); var expiredToken = expired.Token; expired.Cancel(); expired.Dispose();
        Canceled(() => ViewObservation.FocusActions(() => steps.Add("guard"), () => steps.Add("select"), () => steps.Add("focus"), expiredToken));
        Fixtures.Require(steps.Count == 0, "Expired worker started a new action.");
        using var duringGuard = new CancellationTokenSource();
        Canceled(() => ViewObservation.FocusActions(() => { steps.Add("guard"); duringGuard.Cancel(); }, () => steps.Add("select"), () => steps.Add("focus"), duringGuard.Token));
        Fixtures.Require(steps.SequenceEqual(new[] { "guard" }), "Guard cancellation allowed Select."); steps.Clear();
        using var duringSelect = new CancellationTokenSource();
        Canceled(() => ViewObservation.FocusActions(() => steps.Add("guard"), () => { steps.Add("select"); duringSelect.Cancel(); }, () => steps.Add("focus"), duringSelect.Token));
        Fixtures.Require(steps.SequenceEqual(new[] { "guard", "select" }), "Cancellation during Select allowed SetFocus."); steps.Clear();
        ViewObservation.FocusActions(() => steps.Add("guard"), () => steps.Add("select"), () => steps.Add("focus"));
        Fixtures.Require(steps.SequenceEqual(new[] { "guard", "select", "focus" }), "Default focus action order changed.");
    }
    static void VerifyDesktopPolicy()
    {
        foreach (string name in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW" })
            Fixtures.Require(ShellSurface.AllowsDesktopBootstrap("Desktop", 1, 7, new(2, 7, name)), "Allowed Shell class rejected.");
        foreach (var state in new[] { new ShellForeground(2, 8, "Progman"), new(0, 7, "Progman"), new(2, 0, "Progman"),
            new(1, 7, "Progman"), new(2, 7, "CabinetWClass"), new(2, 7, "unknown"), new(2, 7, "") })
            Fixtures.Require(!ShellSurface.AllowsDesktopBootstrap("Desktop", 1, 7, state), "Unsafe foreground accepted.");
        Fixtures.Require(!ShellSurface.AllowsDesktopBootstrap("Explorer", 1, 7, new(2, 7, "Progman")) &&
            !ShellSurface.AllowsDesktopBootstrap("Desktop", 0, 7, new(2, 7, "Progman")) &&
            !ShellSurface.AllowsDesktopBootstrap("Desktop", 1, 0, new(2, 0, "Progman")), "Wrong surface/zero identity accepted.");
        Fixtures.Require(ShellSurface.FindBootstrapFile(["owned.pdf"], [("owned.pdf", "file")]) == 0, "Exact file candidate rejected.");
        void Refuse(string[] names, (string Name, string Kind)[] entries)
        {
            bool rejected = false;
            try { ShellSurface.FindBootstrapFile(names, entries); } catch (InvalidDataException) { rejected = true; }
            Fixtures.Require(rejected, "Unsafe Desktop candidate accepted.");
        }
        Refuse(["owned"], [("owned.pdf", "file")]);
        Refuse(["owned.pdf", "owned.pdf"], [("owned.pdf", "file")]);
        Refuse(["directory"], [("directory", "directory")]);
        Refuse(["owned.pdf"], [("owned.pdf", "file"), ("owned.pdf", "file")]);
    }
    static T Roundtrip<T>(T value) where T : struct
    {
        nint buffer = System.Runtime.InteropServices.Marshal.AllocHGlobal(System.Runtime.InteropServices.Marshal.SizeOf<T>());
        try
        {
            System.Runtime.InteropServices.Marshal.StructureToPtr(value, buffer, false);
            return System.Runtime.InteropServices.Marshal.PtrToStructure<T>(buffer);
        }
        finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer); }
    }
    static void VerifyInputAbi()
    {
        InputLease.VerifyAbi();
        nuint tag = 0x12345678;
        var mouse = new InputLease.MouseInput { X = -123, Y = 456, Data = 0x19, Flags = 0xC001, Time = 12345, Extra = tag };
        var input = Roundtrip(new InputLease.Input { Type = 0, Data = new() { Mouse = mouse } });
        var got = input.Data.Mouse;
        Fixtures.Require(input.Type == 0 && got.X == mouse.X && got.Y == mouse.Y && got.Data == mouse.Data && got.Flags == mouse.Flags && got.Time == mouse.Time && got.Extra == tag, "INPUT mouse roundtrip changed the payload.");
        var keyboard = Roundtrip(new InputLease.Input { Type = 1, Data = new() { Keyboard = new() { VirtualKey = 0x87, Scan = 0x42, Flags = 2, Time = 9876, Extra = tag } } });
        Fixtures.Require(keyboard.Type == 1 && keyboard.Data.Keyboard.VirtualKey == 0x87 && keyboard.Data.Keyboard.Scan == 0x42 && keyboard.Data.Keyboard.Flags == 2 && keyboard.Data.Keyboard.Time == 9876 && keyboard.Data.Keyboard.Extra == tag, "INPUT keyboard roundtrip changed the payload.");
        var point = new Point(-219, 777);
        var hook = Roundtrip(new MouseReceipts.MouseData { Point = point, Data = 19, Flags = 1, Time = 2468, Extra = tag });
        Fixtures.Require(hook.Point == point && hook.Data == 19 && hook.Flags == 1 && hook.Time == 2468 && hook.Extra == tag, "MSLLHOOKSTRUCT roundtrip changed the payload.");
        var message = Roundtrip(new MouseReceipts.Message { Window = 0x1234, Id = 0x200, WParam = tag, LParam = -321, Time = 4321, Point = point, Private = 17 });
        Fixtures.Require(message.Window == 0x1234 && message.Id == 0x200 && message.WParam == tag && message.LParam == -321 && message.Time == 4321 && message.Point == point && message.Private == 17, "MSG roundtrip changed the payload.");
    }
    static async Task VerifyReadyGate(string root)
    {
        string id = Guid.NewGuid().ToString("N"), directory = Path.Combine(root, id); Fixtures.NewDirectory(directory);
        using var gate = new ProbeReadyGate(id);
        string readyPath = gate.Publish(directory, "owned-receipt", "receipt-hash", "runtime-hash", new string('a', 40));
        var ready = JsonSerializer.Deserialize<CaseReady>(File.ReadAllText(readyPath), Fixtures.Json)!;
        Fixtures.Require(ready.CaseId == id && ready.CaseDirectory == directory && ready.ReceiptPath == "owned-receipt" && ready.ReceiptSha256 == "receipt-hash" && ready.RuntimeManifestSha256 == "runtime-hash" && ready.SourceRevision == new string('a', 40) && ready.ProcessId == Environment.ProcessId && ready.EventName == gate.EventName && ready.ProcessStartUtc.Kind == DateTimeKind.Utc, "Ready pins changed.");
        string before = File.ReadAllText(readyPath);
        try { gate.Publish(directory, "changed", "changed", "changed", new string('b', 40)); throw new InvalidDataException("Ready overwrite accepted."); }
        catch (IOException) { }
        Fixtures.Require(File.ReadAllText(readyPath) == before, "Existing ready receipt was overwritten.");
        try { using var duplicate = new ProbeReadyGate(id); throw new InvalidDataException("Existing named event reused."); }
        catch (InvalidDataException error) when (error.Message.Contains("already exists", StringComparison.Ordinal)) { }
        using (var controller = EventWaitHandle.OpenExisting(gate.EventName)) Fixtures.Require(controller.Set(), "Owned test GO signal failed.");
        int simulatedUiOrInput = 0; await gate.Wait(); simulatedUiOrInput++;
        Fixtures.Require(simulatedUiOrInput == 1, "GO did not complete exactly once.");
        try { await gate.Wait(); throw new InvalidDataException("Second readiness wait accepted."); }
        catch (InvalidDataException error) when (error.Message.Contains("already used", StringComparison.Ordinal)) { }
        gate.Dispose(); gate.Dispose(); Fixtures.Require(gate.IsDisposed, "Readiness handle was not disposed.");
        using var canceledGate = new ProbeReadyGate(Guid.NewGuid().ToString("N"));
        using var cancel = new CancellationTokenSource();
        Task pending = canceledGate.Wait(cancel.Token); Fixtures.Require(!pending.IsCompleted && simulatedUiOrInput == 1, "Wait advanced UI/input before GO.");
        cancel.Cancel(); try { await pending; throw new InvalidDataException("Canceled readiness wait passed."); } catch (OperationCanceledException) { }
        canceledGate.Dispose();
        using var timeoutGate = new ProbeReadyGate(Guid.NewGuid().ToString("N"));
        try { await timeoutGate.Wait(timeout: TimeSpan.FromMilliseconds(20)); throw new InvalidDataException("Unsignaled readiness wait passed."); } catch (TimeoutException) { }
        timeoutGate.Dispose();
        Fixtures.Require(canceledGate.IsDisposed && timeoutGate.IsDisposed, "Cancellation/timeout handle cleanup failed.");
    }
    internal static async Task<int> Run(string parent)
    {
        parent = Fixtures.FullExistingDirectory(parent);
        string root = Path.Combine(parent, "followup-fileclick-diagnostics-" + Guid.NewGuid().ToString("N")); Fixtures.NewDirectory(root);
        var checks = new List<string>(); Exception? failure = null;
        try
        {
            VerifyBootstrapEvidence();
            checks.Add("Pure actual-producer bootstrap evidence serializes an exact numeric 64-bit HWND and expected fields without native APIs/UI/input.");
            VerifyFocusLifetime();
            checks.Add("Pure real-worker action ordering rejects expired focus, guard cancellation and cancellation during Select without UI/input.");
            VerifyDesktopPolicy();
            checks.Add("Pure Desktop bootstrap class/PID/surface and full receipt-file candidate policy passed without Shell/UIA/input.");
            await VerifyReadyGate(root);
            checks.Add("Owned readiness pins/atomic no-overwrite, new-only event, early signal, single wait, cancellation/timeout and disposal passed without UI/input.");
            VerifyInputAbi();
            checks.Add("Pure Windows x64 INPUT/MOUSEINPUT/MSLLHOOKSTRUCT/MSG layouts and original-payload marshal roundtrips passed; no input sent.");
            var tags = new HashSet<nuint>();
            for (int index = 0; index < 4096; index++)
            {
                int before = tags.Count; nuint tag = MouseReceipts.NewUniqueTag(tags);
                Fixtures.Require(tag > 0 && tag < 0x80000000 && tags.Count == before + 1, "Owned tag is outside nonzero 31-bit range or reused.");
            }
            checks.Add("Pure tag generation produced 4096 unique nonzero 31-bit values; full pointer-sized comparison remains unchanged.");
            GestureResult? result = null; int requested = 0, accepted = 0; string phase = "before_guard";
            var down = new List<ushort>(); bool released = false, attempted = false;
            LeaseDiagnostics Snapshot() => new(phase, requested, accepted, down.ToArray(), false, attempted, released, released ? "no_owned_input" : null, 0, null);
            try
            {
                await GestureDiagnostics.Execute(() => throw new InvalidDataException("foreground rejected"), () =>
                {
                    attempted = true;
                    if (GestureDiagnostics.NeedsCleanup(down.Count, false)) { requested++; accepted++; }
                    phase = "no_owned_input"; released = true; return ValueTask.CompletedTask;
                }, Snapshot, value => result = value);
                throw new InvalidDataException("Primary failure was swallowed.");
            }
            catch (InvalidDataException error) when (error.Message == "foreground rejected") { }
            Fixtures.Require(result is not null && result.PrimaryError!.Contains("foreground rejected", StringComparison.Ordinal) && result.CleanupError is null &&
                result.BeforeCleanup.Phase == "before_guard" && result.AfterCleanup.RequestedInputs == 0 && result.AfterCleanup.AcceptedInputs == 0,
                "No-owned-input cleanup sent a packet or lost the primary error.");
            checks.Add("Pre-guard failure retained; zero owned input causes zero cleanup packets.");

            requested = 1; accepted = 1; down.Add(0x11); phase = "before_mouse"; released = false; attempted = false; result = null;
            try
            {
                await GestureDiagnostics.Execute(() => throw new InvalidDataException("primary guard failed"), () =>
                {
                    attempted = true;
                    Fixtures.Require(GestureDiagnostics.NeedsCleanup(down.Count, false), "Owned fake key was not tracked.");
                    requested++; accepted++; down.Remove(0x11); phase = "cleanup_ack";
                    throw new TimeoutException("cleanup receipt timed out");
                }, Snapshot, value => result = value);
                throw new InvalidDataException("Combined failure was swallowed.");
            }
            catch (AggregateException error) { Fixtures.Require(error.InnerExceptions.Count == 2, "Combined errors were not both propagated."); }
            Fixtures.Require(result is not null && result.PrimaryError!.Contains("primary guard failed", StringComparison.Ordinal) && result.CleanupError!.Contains("cleanup receipt timed out", StringComparison.Ordinal) &&
                result.BeforeCleanup.Phase == "before_mouse" && result.AfterCleanup.Phase == "cleanup_ack" && result.AfterCleanup.RequestedInputs == 2 && result.AfterCleanup.AcceptedInputs == 2 && result.AfterCleanup.OwnedKeysDown.Length == 0,
                "Primary/cleanup failures or accepted-send accounting were lost.");
            checks.Add("Primary and cleanup failures retained separately with all counts and successful key-up ownership removal.");
        }
        catch (Exception error) { failure = error; }
        var evidence = new { schema = "ctxdrop.live-file-click-diagnostics-selftest/1", status = failure is null ? "Passed" : "Failed", checks, error = failure?.ToString(), inputInjected = false, desktopFixturesCreated = false, fakeSendOnly = true };
        using (var file = new FileStream(Path.Combine(root, "diagnostics-selftest.json"), FileMode.CreateNew, FileAccess.Write, FileShare.Read)) JsonSerializer.Serialize(file, evidence, Fixtures.Json);
        Console.WriteLine(JsonSerializer.Serialize(new { root, evidence }, Fixtures.Json)); return failure is null ? 0 : 1;
    }
}
