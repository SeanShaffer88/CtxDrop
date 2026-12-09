namespace CtxDrop.Platform;

/// <summary>Windows implementation of <see cref="IPlatformServices"/>, delegating to <see cref="ShellOps"/>.</summary>
public sealed class WindowsPlatformServices : IPlatformServices
{
    /// <inheritdoc/>
    public void RevealInFileManager(string path) => ShellOps.Reveal(path);

    /// <inheritdoc/>
    public void CopyText(string text) => ShellOps.CopyText(text);

    /// <inheritdoc/>
    public void PrintFile(string path) => ShellOps.Print(path);

    /// <inheritdoc/>
    public string GetUserDataDirectory() => AppPaths.LocalDir;

    /// <inheritdoc/>
    public char PathSeparator => Path.DirectorySeparatorChar;
}
