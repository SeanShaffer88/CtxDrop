using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

// Original owned test fixture. It has no CtxDrop/application dependencies or host-state writes.
// Simulate the actual verifier call shapes using a synthetic filename only. No input is read.
if (args.Length > 1 && args[0] is "-hide_banner" or "-v")
{
    int input = Array.IndexOf(args, "-i");
    if (input < 0 || input + 1 >= args.Length) return 2;
    string name = Path.GetFileName(args[input + 1]);
    bool header = args[0] == "-hide_banner";
    if (header)
    {
        if (name.StartsWith("no-stream-", StringComparison.Ordinal)) return 1;
        Console.Error.WriteLine("Duration: 00:00:02.00, start: 0.0");
        Console.Error.WriteLine("Stream #0:0: Video: h264, yuv420p, 160x96, synthetic");
        if (name.StartsWith("header-limit-", StringComparison.Ordinal))
            Console.Error.WriteLine(new string('x', 70 * 1024));
        return 1;
    }
    if (name.StartsWith("decode-limit-", StringComparison.Ordinal))
        Console.Error.WriteLine(new string('x', 70 * 1024));
    if (name.StartsWith("decode-fail-", StringComparison.Ordinal))
    {
        Console.Error.WriteLine("Invalid synthetic stream");
        return 1;
    }
    return 0;
}
if (!OperatingSystem.IsWindows() || args.Length != 4 || args[0] is not ("parent" or "parent-hold" or "child")) return 2;
using var ready = EventWaitHandle.OpenExisting(args[1]);
using var release = EventWaitHandle.OpenExisting(args[2]);
if (args[0] == "child")
{
    using var self = Process.GetCurrentProcess();
    File.WriteAllText(args[3] + ".tmp", JsonSerializer.Serialize(new { Pid = self.Id, StartTicks = self.StartTime.ToUniversalTime().Ticks }));
    File.Move(args[3] + ".tmp", args[3]);
    Console.Out.WriteLine("child-ready:" + self.Id.ToString(CultureInfo.InvariantCulture));
    Console.Error.WriteLine("child-error:" + self.Id.ToString(CultureInfo.InvariantCulture));
    Console.Out.Flush(); Console.Error.Flush(); ready.Set();
    return release.WaitOne(TimeSpan.FromSeconds(10)) ? 0 : 3;
}
var start = new ProcessStartInfo(Environment.ProcessPath!)
{
    UseShellExecute = false, CreateNoWindow = true,
    // Force STARTF_USESTDHANDLES while inheriting this parent's stdout/stderr writers.
    RedirectStandardInput = true,
};
foreach (var argument in new[] { "child", args[1], args[2], args[3] }) start.ArgumentList.Add(argument);
using var child = Process.Start(start)!;
child.StandardInput.Close();
if (!ready.WaitOne(TimeSpan.FromSeconds(10))) return 4;
if (args[0] == "parent-hold" && !release.WaitOne(TimeSpan.FromSeconds(10))) return 5;
Console.Out.WriteLine("parent-exit:" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
Console.Out.Flush();
return 0;
