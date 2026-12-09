namespace CtxDrop.Platform;

internal static class ShellOps
{
    static string WinDir => Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    public static void Reveal(string path)
    {
        // Explorer parses its own command line: /select,"path" must be one raw string. Paths can't contain quotes.
        Process.Start(new ProcessStartInfo(Path.Combine(WinDir, "explorer.exe"), $"/select,\"{path}\"") { UseShellExecute = false });
    }

    public static void OpenFolder(string folder)
    {
        var psi = new ProcessStartInfo(Path.Combine(WinDir, "explorer.exe")) { UseShellExecute = false };
        psi.ArgumentList.Add(folder);
        Process.Start(psi);
    }

    public static void StartProgram(string exe, IReadOnlyList<string> args)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        Process.Start(psi);
    }

    public static void OpenWith(string path)
    {
        var psi = new ProcessStartInfo(Path.Combine(WinDir, "System32", "OpenWith.exe")) { UseShellExecute = false };
        psi.ArgumentList.Add(path);
        Process.Start(psi);
    }
    /// <summary>
    /// Sends a file to the default printer through the shell print verb: the program
    /// registered for the file type prints it. The path goes as the FileName property,
    /// never inside a command-line string. Throws when no program can print the type.
    /// </summary>
    public static void Print(string path) =>
        Process.Start(new ProcessStartInfo(path) { Verb = "print", UseShellExecute = true });

    public static void OpenInNotepad(string path)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "notepad.exe")) { UseShellExecute = false };
        psi.ArgumentList.Add(path);
        Process.Start(psi);
    }

    public static void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    public static void CopyText(string text)
    {
        // The clipboard is briefly locked by other apps now and then; retry rather than fail.
        Clipboard.SetDataObject(text, copy: true, retryTimes: 10, retryDelay: 100);
    }

    public static string SendToShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SendTo), "CtxDrop.lnk");

    public static string DesktopShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "CtxDrop.lnk");

    public static void CreateShortcut(string lnkPath)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Unknown exe path");
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell is unavailable");
        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            dynamic lnk = shell.CreateShortcut(lnkPath);
            lnk.TargetPath = exe;
            lnk.WorkingDirectory = Path.GetDirectoryName(exe);
            lnk.Description = "Drop files here for quick actions";
            lnk.IconLocation = exe + ",0";
            lnk.Save();
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }
}
