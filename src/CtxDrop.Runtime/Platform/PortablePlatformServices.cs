using System.Diagnostics;
using CtxDrop.Core;
namespace CtxDrop.Platform;

/// <summary>Host interactions for the portable runtime. The desktop host supplies clipboard access.</summary>
public sealed class PortablePlatformServices : IPlatformServices
{
    public static Action<string>? ClipboardWriter { get; set; }
    public void RevealInFileManager(string path) => ShellOps.Reveal(path);
    public void CopyText(string text) => ShellOps.CopyText(text);
    public void PrintFile(string path) => ShellOps.Print(path);
    public string GetUserDataDirectory() => AppPaths.LocalDir;
    public char PathSeparator => Path.DirectorySeparatorChar;
}
internal static class ShellOps
{
    internal static void StartProgram(string exe, IReadOnlyList<string> args)
    {
        var p = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var arg in args) p.ArgumentList.Add(arg);
        using var child = Process.Start(p) ?? throw new IOException("The system did not start the selected program.");
    }
    public static void Reveal(string path)
    {
        if (OperatingSystem.IsMacOS()) StartProgram("/usr/bin/open", ["-R", Path.GetFullPath(path)]);
        else if (OperatingSystem.IsWindows()) StartProgram("explorer.exe", ["/select,", Path.GetFullPath(path)]);
        else OpenFolder(Directory.Exists(path) ? path : Path.GetDirectoryName(Path.GetFullPath(path))!);
    }
    public static void OpenFolder(string path) => OpenFile(Path.GetFullPath(path));
    public static void OpenFile(string path)
    {
        if (OperatingSystem.IsWindows()) { using var p = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        else StartProgram(OperatingSystem.IsMacOS() ? "/usr/bin/open" : "xdg-open", [path]);
    }
    public static void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"))
            throw new ArgumentException("Only HTTP and HTTPS links can be opened.");
        OpenFile(url);
    }
    public static void OpenInNotepad(string path) => OpenFile(Path.GetFullPath(path));
    public static void OpenWith(string path) => OpenFile(Path.GetFullPath(path));
    public static void Print(string path)
    {
        if (OperatingSystem.IsWindows()) { using var p = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = "print" }); }
        else StartProgram("lp", ["--", Path.GetFullPath(path)]);
    }
    public static void CopyText(string text) => (PortablePlatformServices.ClipboardWriter
        ?? throw new ToolException("Clipboard access needs the desktop host. CLI results include clipboard text in their JSON output."))(text);
}
internal static class Native
{
    public static string LongPath(string path) => path;
}
/// <summary>Tracks owned subprocesses for graceful host exit. Cancellation also kills trees in ProcessRunner.</summary>
internal static class ChildProcessGuard
{
    static readonly System.Collections.Concurrent.ConcurrentDictionary<int, Process> Children = new();
    static ChildProcessGuard() => AppDomain.CurrentDomain.ProcessExit += (_, _) =>
    {
        foreach (var p in Children.Values) try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    };
    public static void Track(Process p)
    {
        int id = p.Id;
        Children[id] = p;
        p.EnableRaisingEvents = true;
        p.Exited += (_, _) => Children.TryRemove(id, out _);
        if (p.HasExited) Children.TryRemove(id, out _);
    }
}
