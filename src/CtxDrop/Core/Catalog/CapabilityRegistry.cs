namespace CtxDrop.Core;

/// <summary>
/// Finds the executable for a <see cref="Capability"/>: the dedicated locators for FFmpeg and
/// LibreOffice, then a user-configured path (<see cref="Settings.DependencyPaths"/>), then PATH.
/// </summary>
public static class ToolResolver
{
    /// <summary>Absolute path of the tool, or null when it isn't installed/configured.</summary>
    public static string? Resolve(Capability capability, Settings settings)
    {
        switch (capability)
        {
            case Capability.None: return "";
            case Capability.Ffmpeg: return FfmpegLocator.Find(settings);
            case Capability.LibreOffice: return OfficeLocator.Find(settings);
            case Capability.UmiOcr: return LocalUmiClient.Configured(settings);
        }
        var dep = ToolCatalog.For(capability);
        if (dep is null) return null;
        if (settings.DependencyPaths.TryGetValue(dep.Id, out var configured)
            && !string.IsNullOrWhiteSpace(configured) && File.Exists(Environment.ExpandEnvironmentVariables(configured)))
            return Environment.ExpandEnvironmentVariables(configured);
        return ExeResolver.FromPath(dep.ExeName);
    }

    /// <summary>
    /// A sibling executable of the capability's main tool (Poppler's pdftoppm beside its
    /// pdftotext, pdfunite beside both). Looked for beside the resolved main tool first —
    /// that is where a real install keeps them — then on PATH under its own name.
    /// </summary>
    public static string? ResolveSibling(Capability capability, Settings settings, string exeName)
    {
        if (!OperatingSystem.IsWindows() && exeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exeName = exeName[..^4];
        if (Resolve(capability, settings) is { } main && Path.GetDirectoryName(main) is { } dir)
        {
            var beside = Path.Combine(dir, exeName);
            if (File.Exists(beside)) return beside;
        }
        return ExeResolver.FromPath(exeName);
    }
}

/// <summary>
/// Which external tools are present right now. Drives which actions are badged as needing a
/// tool, what <c>CtxDrop.exe deps</c> reports, and which optional packs auto-enable.
/// Resolved once per snapshot; call again after an install.
/// </summary>
public sealed class CapabilityRegistry
{
    private readonly Dictionary<Capability, string?> _resolved;

    /// <summary>Resolves every capability against the current settings.</summary>
    public CapabilityRegistry(Settings settings)
    {
        _resolved = Enum.GetValues<Capability>().ToDictionary(c => c, c => ToolResolver.Resolve(c, settings));
    }

    /// <summary>True when the capability needs nothing or its tool was found.</summary>
    public bool IsAvailable(Capability c) => c == Capability.None || _resolved[c] is not null;

    /// <summary>The resolved executable path, or null.</summary>
    public string? PathFor(Capability c) => _resolved[c];

    /// <summary>Annotates descriptors with availability for menu/coverage display.</summary>
    public IReadOnlyList<(ActionDescriptor Descriptor, bool Available)> Evaluate(IEnumerable<ActionDescriptor> all) =>
        all.Select(d => (d, IsAvailable(d.Requires))).ToList();
}
