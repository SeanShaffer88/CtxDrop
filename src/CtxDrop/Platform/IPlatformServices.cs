namespace CtxDrop.Platform;

/// <summary>
/// OS-specific services consumed by Core and UI. Today only the Windows implementation
/// exists; a Linux/macOS port is a new implementation of this one interface
/// (see ROADMAP.md), not a rewrite of the actions.
/// </summary>
public interface IPlatformServices
{
    /// <summary>Reveals a file in the OS file manager (Explorer's /select on Windows).</summary>
    void RevealInFileManager(string path);

    /// <summary>Copies text to the OS clipboard.</summary>
    void CopyText(string text);

    /// <summary>Sends a file to the default printer (the shell print verb on Windows).</summary>
    void PrintFile(string path);

    /// <summary>The per-user data directory (Windows: %LOCALAPPDATA%\CtxDrop, honoring portable mode).</summary>
    string GetUserDataDirectory();

    /// <summary>The OS path separator.</summary>
    char PathSeparator { get; }
}

/// <summary>The platform implementation for the OS we're running on.</summary>
public static class PlatformServices
{
    static readonly IPlatformServices Real = OperatingSystem.IsWindows()
        ? new WindowsPlatformServices()
        : throw new PlatformNotSupportedException("CtxDrop runs on Windows today; Linux/macOS are on the roadmap (ROADMAP.md).");

    static IPlatformServices? _standIn;

    /// <summary>The current OS implementation (Windows today).</summary>
    public static IPlatformServices Current => _standIn ?? Real;

    /// <summary>Lets a test stand in for the OS services; pass null to restore the real one.</summary>
    internal static void SetForTests(IPlatformServices? services) => _standIn = services;
}
