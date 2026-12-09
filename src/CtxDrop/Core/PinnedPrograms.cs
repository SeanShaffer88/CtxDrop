using System.Diagnostics;

namespace CtxDrop.Core;

/// <summary>One program pinned to the done notice's Open menu: a display name and the exe to start.</summary>
public sealed class PinnedProgram
{
    public string Name { get; set; } = "";
    public string Exe { get; set; } = "";
}

/// <summary>
/// The rules for the programs pinned to the done notice's Open menu. The list is
/// user state in Settings; this type owns its hygiene (dead paths drop, duplicates
/// drop, the list is capped) and the argv a pin click builds, so both are tested
/// without a window.
/// </summary>
public static class ProgramPins
{
    public const int MaxPins = 8;

    public enum AddResult { Added, NotExe, Duplicate, Full }

    /// <summary>
    /// The list as it may be shown or saved: no blank entries, no exe that is gone,
    /// no path twice (paths compare without case), at most <see cref="MaxPins"/>.
    /// </summary>
    public static List<PinnedProgram> Clean(IEnumerable<PinnedProgram> pins)
    {
        var clean = new List<PinnedProgram>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pin in pins)
        {
            if (pin is null) continue;
            var name = pin.Name?.Trim() ?? "";
            var exe = pin.Exe?.Trim() ?? "";
            if (name.Length == 0 || exe.Length == 0) continue;
            if (!File.Exists(exe)) continue;
            if (!seen.Add(exe)) continue;
            clean.Add(new PinnedProgram { Name = name, Exe = exe });
            if (clean.Count == MaxPins) break;
        }
        return clean;
    }

    /// <summary>
    /// Adds one picked file to the list. The checks run in the order the user can
    /// act on them: a file that is not an .exe is not a program, a path already
    /// pinned adds nothing, and a full list must lose a pin first.
    /// </summary>
    public static AddResult TryAdd(List<PinnedProgram> pins, string exePath)
    {
        if (!string.Equals(Path.GetExtension(exePath), ".exe", StringComparison.OrdinalIgnoreCase))
            return AddResult.NotExe;
        if (pins.Any(p => string.Equals(p.Exe, exePath, StringComparison.OrdinalIgnoreCase)))
            return AddResult.Duplicate;
        if (pins.Count >= MaxPins) return AddResult.Full;
        pins.Add(new PinnedProgram { Name = NameFor(exePath), Exe = exePath });
        return AddResult.Added;
    }

    /// <summary>The display name for a picked exe: its product name when the file
    /// carries one, else the file name without its extension.</summary>
    public static string NameFor(string exePath)
    {
        try
        {
            var product = FileVersionInfo.GetVersionInfo(exePath).ProductName?.Trim();
            if (!string.IsNullOrEmpty(product)) return product;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException) { }
        return Path.GetFileNameWithoutExtension(exePath);
    }

    /// <summary>
    /// The argv a pin click starts the program with: the outputs themselves, in run
    /// order, each one a separate entry — one file, one folder, or every output of a
    /// many-output run. An output gone since the run drops out; an empty result
    /// means the click does nothing.
    /// </summary>
    public static List<string> ArgsFor(IEnumerable<string> outputs) =>
        outputs.Where(o => File.Exists(o) || Directory.Exists(o)).ToList();
}
