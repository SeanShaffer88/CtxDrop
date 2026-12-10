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

    /// <summary>
    /// Opens a file in the program registered for its type — the default player
    /// or viewer. The path goes as the FileName property, never inside a
    /// command-line string.
    /// </summary>
    public static void OpenFile(string path) =>
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

    public static void CopyText(string text)
    {
        // The clipboard is briefly locked by other apps now and then; retry rather than fail.
        Clipboard.SetDataObject(text, copy: true, retryTimes: 10, retryDelay: 100);
    }

    public static string SendToShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SendTo), "CtxDrop.lnk");

    public static string DesktopShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "CtxDrop.lnk");

    public static void CreateShortcut(string lnkPath) => CreateShortcut(lnkPath, null);

    /// <summary>Creates a shortcut to the running exe, with fixed arguments when
    /// given. Explorer appends the selected files after the arguments, which is
    /// how the chain links get their file list.</summary>
    public static void CreateShortcut(string lnkPath, string? arguments)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Unknown exe path");
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell is unavailable");
        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            dynamic lnk = shell.CreateShortcut(lnkPath);
            lnk.TargetPath = exe;
            if (arguments is not null) lnk.Arguments = arguments;
            lnk.WorkingDirectory = Path.GetDirectoryName(exe);
            lnk.Description = "Drop files here for quick actions";
            lnk.IconLocation = exe + ",0";
            lnk.Save();
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }

    /// <summary>
    /// Brings the Send To folder's chain links in line with the saved chains: one
    /// "CtxDrop - &lt;name&gt;.lnk" per live chain, stale chain links deleted. The
    /// plain "CtxDrop.lnk" app link is never touched. A failure is logged and
    /// swallowed: the links are a convenience, never a reason to break a save or
    /// the startup.
    /// </summary>
    public static void SyncChainShortcuts(Settings settings)
    {
        try
        {
            var names = Automation.RunnableActions(settings)
                .Where(a => a.Chain is not null).Select(a => a.Chain!.Name).ToList();
            var dir = Environment.GetFolderPath(Environment.SpecialFolder.SendTo);
            if (dir.Length == 0) return;
            var existing = Directory.Exists(dir)
                ? Directory.EnumerateFiles(dir).Select(Path.GetFileName).OfType<string>().ToList()
                : [];
            foreach (var stale in ChainLinks.StaleLinks(names, existing))
            {
                try { File.Delete(Path.Combine(dir, stale)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { Log.Error($"Deleting the stale chain link {stale} failed", ex); }
            }
            foreach (var (chainName, fileName) in ChainLinks.DesiredLinks(names))
                CreateShortcut(Path.Combine(dir, fileName), ChainLinks.ArgumentsFor(chainName));
        }
        catch (Exception ex) { Log.Error("Syncing the chain Send To links failed", ex); }
    }
}
