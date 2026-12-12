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
        if (File.Exists(lnkPath) && !CanReplaceShortcut(lnkPath, ReadShortcut(lnkPath), exe, arguments is not null))
            throw new InvalidOperationException("This shortcut belongs to another installation or has unrecognized settings. Choose another location or remove it explicitly first.");
        object? shell = null, link = null;
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell is unavailable");
            shell = Activator.CreateInstance(type)!;
            link = ((dynamic)shell).CreateShortcut(lnkPath);
            dynamic shortcut = link;
            shortcut.TargetPath = exe;
            shortcut.Arguments = arguments ?? "";
            shortcut.WorkingDirectory = Path.GetDirectoryName(exe);
            shortcut.Description = arguments is null ? PlainShortcutMarker : ChainShortcutMarker;
            shortcut.IconLocation = exe + ",0";
            shortcut.Save();
        }
        finally { ReleaseShortcutCom(link); ReleaseShortcutCom(shell); }
    }

    internal const string ChainShortcutMarker = "CtxDrop owned chain shortcut v1";
    internal const string PlainShortcutMarker = "CtxDrop owned application shortcut v1";
    const string LegacyShortcutDescription = "Drop files here for quick actions";
    internal sealed record ShortcutDetails(string TargetPath, string Arguments, string Description);

    static void ReleaseShortcutCom(object? value)
    {
        if (value is not null && System.Runtime.InteropServices.Marshal.IsComObject(value))
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(value);
    }

    static ShortcutDetails? ReadShortcut(string path)
    {
        object? shell = null, link = null;
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > 1024 * 1024 || (file.Attributes & FileAttributes.ReparsePoint) != 0) return null;
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null) return null;
            shell = Activator.CreateInstance(type)!;
            link = ((dynamic)shell).CreateShortcut(path);
            dynamic shortcut = link;
            return new ShortcutDetails((string)shortcut.TargetPath, (string)shortcut.Arguments, (string)shortcut.Description);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException)
        { Log.Info("A shortcut could not be inspected; it was preserved."); return null; }
        finally { ReleaseShortcutCom(link); ReleaseShortcutCom(shell); }
    }

    internal static bool CanReplaceShortcut(string path, ShortcutDetails? details, string currentExe, bool chain)
    {
        if (details is null || !SameShortcutTarget(details.TargetPath, currentExe)) return false;
        if (!chain) return details.Arguments.Length == 0 && details.Description is PlainShortcutMarker or LegacyShortcutDescription;
        if (details.Description is not (ChainShortcutMarker or LegacyShortcutDescription) || !TryChainArgument(details.Arguments, out var name)) return false;
        return string.Equals(Path.GetFileName(path), ChainLinks.LinkFileName(name), StringComparison.OrdinalIgnoreCase);
    }

    static bool SameShortcutTarget(string target, string currentExe)
    {
        try
        {
            target = Environment.ExpandEnvironmentVariables(target);
            if (!Path.IsPathFullyQualified(target) || !Path.IsPathFullyQualified(currentExe)) return false;
            return string.Equals(Path.GetFullPath(target), Path.GetFullPath(currentExe), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    static bool TryChainArgument(string arguments, out string name)
    {
        name = "";
        const string prefix = "run-chain \"";
        if (arguments.Length > 2048 || !arguments.StartsWith(prefix, StringComparison.Ordinal) || !arguments.EndsWith('"') || arguments.Any(char.IsControl)) return false;
        var value = new System.Text.StringBuilder();
        for (int i = prefix.Length; i < arguments.Length - 1; i++)
        {
            char character = arguments[i];
            if (character == '\\' && i + 1 < arguments.Length - 1 && arguments[i + 1] == '"') { value.Append('"'); i++; }
            else if (character == '"') return false;
            else value.Append(character);
        }
        name = value.ToString();
        return !string.IsNullOrWhiteSpace(name) && ChainLinks.ArgumentsFor(name) == arguments;
    }

    /// <summary>Synchronizes only verified shortcuts owned by this executable. Portable startup never inspects Send To.</summary>
    public static void SyncChainShortcuts(Settings settings)
    {
        if (AppPaths.Portable) return; // before registry action loading, Send To lookup, enumeration or COM
        try
        {
            var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Unknown exe path");
            var names = Automation.RunnableActions(settings).Where(a => a.Chain is not null).Select(a => a.Chain!.Name).ToArray();
            SyncChainShortcutsCore(false, names, exe, () => Environment.GetFolderPath(Environment.SpecialFolder.SendTo),
                dir => Directory.Exists(dir) ? Directory.EnumerateFiles(dir).Select(Path.GetFileName).OfType<string>().ToArray() : [],
                ReadShortcut, (path, arguments) => CreateShortcut(path, arguments), File.Delete);
        }
        catch (Exception ex) { Log.Error("Syncing the chain Send To links failed", ex); }
    }

    internal static void SyncChainShortcutsCore(bool portable, IEnumerable<string> names, string currentExe,
        Func<string> directory, Func<string, IReadOnlyList<string>> enumerate, Func<string, ShortcutDetails?> read,
        Action<string, string> write, Action<string> delete)
    {
        if (portable) return;
        string dir = directory();
        if (dir.Length == 0) return;
        var desired = ChainLinks.DesiredLinks(names);
        var existing = enumerate(dir).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var stale in ChainLinks.StaleLinks(desired.Select(x => x.ChainName), existing))
        {
            string path = Path.Combine(dir, stale);
            if (CanReplaceShortcut(path, read(path), currentExe, chain: true)) delete(path);
            else Log.Info("An unverified stale Send To shortcut was preserved.");
        }
        foreach (var (chainName, fileName) in desired)
        {
            string path = Path.Combine(dir, fileName);
            if (!existing.Contains(fileName) || CanReplaceShortcut(path, read(path), currentExe, chain: true))
                write(path, ChainLinks.ArgumentsFor(chainName));
            else Log.Info("A conflicting Send To shortcut was preserved.");
        }
    }
}