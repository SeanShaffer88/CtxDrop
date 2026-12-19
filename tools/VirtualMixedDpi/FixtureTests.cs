namespace VirtualMixedDpi;

internal static class FixtureTests
{
    public static int Run()
    {
        var hash = new string('a', 64);
        var monitors = new List<Display> { new("A", new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), 96), new("B", new(1920, 0, 3840, 1080), new(1920, 0, 3840, 1040), 144) };
        Receipt Row(string checkpoint, string monitor) => new("Captured", "Synthetic parser fixture", "RuntimeVirtualBox", "test", checkpoint,
            "2026-12-15T06:01:00.0000000Z", hash, hash, 42, "2026-12-15T06:00:00.0000000Z", @"C:\fixture\CtxDrop.exe", hash, true, true,
            monitors, [new(12, 1, 0, false, monitor, monitor == "A" ? 96U : 144U, 2, monitor == "A" ? new(10, 10, 300, 300) : new(1930, 10, 2220, 300), null)]);
        var rows = new[] { Row("a", "A"), Row("b", "B"), Row("c", "A") };
        var visuals = new HashSet<string>(["a", "b", "c"]);
        var passed = 0;
        void Check(bool value) { if (!value) throw new InvalidOperationException("Policy fixture failed at index " + passed); passed++; }
        void Expect<T>(Action action) where T : Exception
        {
            var threw = false;
            try { action(); } catch (T) { threw = true; }
            Check(threw);
        }
        string State(Receipt changed) => Policy.Evaluate([rows[0], changed, rows[2]], visuals).State;
        try
        {
            Check(Policy.Evaluate(rows, visuals).State == "Pass");
            Check(State(rows[1] with { Origin = "Synthetic" }) == "Blocked");
            Check(State(rows[1] with { RunId = "other" }) == "Fail");
            Check(State(rows[1] with { Pid = 99 }) == "Fail");
            Check(State(rows[1] with { StartUtc = "2026-12-15T06:00:01Z" }) == "Fail");
            Check(State(rows[1] with { ImageSha256 = new string('b', 64) }) == "Fail");
            Check(State(rows[1] with { SourceSha256 = new string('b', 64) }) == "Fail");
            Check(State(rows[1] with { ToolSha256 = new string('b', 64) }) == "Fail");
            Check(State(rows[1] with { Stable = false }) == "Blocked");
            Check(State(rows[1] with { Extended = false }) == "Unsupported");
            Check(State(rows[1] with { Displays = [monitors[0]] }) == "Unsupported");
            Check(State(rows[1] with { Displays = [monitors[0], monitors[1] with { Dpi = 96 }] }) == "Unsupported");
            Check(State(rows[1] with { Displays = [monitors[0], monitors[1] with { Id = "A" }] }) == "Unsupported");
            Check(State(rows[1] with { Displays = [monitors[0], monitors[1] with { Bounds = monitors[0].Bounds }] }) == "Unsupported");
            Check(State(rows[1] with { Windows = [] }) == "Blocked");
            Check(State(rows[1] with { Windows = [rows[1].Windows[0] with { Dpi = 96 }] }) == "Fail");
            Check(State(rows[1] with { Windows = [rows[1].Windows[0] with { Awareness = 1 }] }) == "Fail");
            Check(State(rows[1] with { Windows = [rows[1].Windows[0] with { Bounds = new(int.MinValue, 0, int.MaxValue, 10) }] }) == "Fail");
            Check(State(rows[1] with { Windows = [rows[1].Windows[0] with { Bounds = new(1900, 0, 2400, 500) }] }) == "Fail");
            Check(State(rows[1] with { TimeUtc = "invalid" }) == "Fail");
            Check(Policy.Evaluate(rows, new HashSet<string>()).State == "Incomplete");
            Check(State(rows[1] with { Checkpoint = "a" }) == "Fail");
            Check(Policy.Evaluate([rows[0], rows[1] with { Windows = [rows[1].Windows[0] with { Handle = 44 }] }, rows[2]], visuals).State == "Blocked");
            Check(State(rows[1] with { Displays = [monitors[0] with { Dpi = 0 }, monitors[1]] }) == "Fail");
            Check(State(rows[1] with { Displays = Enumerable.Repeat(monitors[0], 33).ToList() }) == "Unsupported");
            Check(State(rows[1] with { Windows = Enumerable.Repeat(rows[1].Windows[0], 513).ToList() }) == "Blocked");
            var third = new Display("C", new(3840, 0, 5760, 1080), new(3840, 0, 5760, 1040), 96);
            var trio = new List<Display>(monitors) { third };
            Check(Policy.Evaluate([rows[0] with { Displays = trio }, rows[1] with { Displays = trio, Windows = [rows[1].Windows[0] with { Monitor = "C", Dpi = 96, Bounds = new(3850, 10, 4150, 300) }] }, rows[2] with { Displays = trio }], visuals).State == "Blocked");
            foreach (var unsafePath in new[] { "relative.json", @"\\host\share\verdict.json", @"\\?\C:\verdict.json", @"C:\verdict.json:stream" })
                Expect<InvalidDataException>(() => Policy.LocalPath(unsafePath));
            var request = new Request("bad/run", "a", 42, rows[0].StartUtc, rows[0].Image, hash, @"C:\unrelated.json");
            Expect<InvalidDataException>(() => Tool.Validate(request));
            Expect<InvalidDataException>(() => Tool.Validate(request with { RunId = "test", DelayMs = 30001 }));
            Expect<InvalidDataException>(() => Tool.Validate(request with { RunId = "test" }));
            var root = Path.Combine(Path.GetTempPath(), "CtxDrop-virtualdpi-fixtures-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var file = Path.Combine(root, "fixture.json");
                File.WriteAllText(file, "{");
                Expect<System.Text.Json.JsonException>(() => Policy.Read<Receipt>(file));
                File.WriteAllBytes(file, new byte[Policy.Limit + 1]);
                Expect<InvalidDataException>(() => Policy.Read<Receipt>(file));
                Expect<IOException>(() => Policy.WriteNew(file, new Verdict("Synthetic", "fixture")));
                File.Delete(file);
            }
            finally { Directory.Delete(root); }
            return passed == 37 ? 0 : 2;
        }
        catch { return 2; }
    }
}
