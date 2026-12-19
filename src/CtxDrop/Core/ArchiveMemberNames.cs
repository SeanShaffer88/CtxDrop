using System.Globalization;
using System.Text;

namespace CtxDrop.Core;

/// <summary>Tracks portable archive paths, including their implicit parent directories.</summary>
internal sealed class ArchiveMemberNames
{
    sealed record Seen(string Name, bool Directory, bool Explicit);
    readonly Dictionary<string, Seen> seen = new(StringComparer.OrdinalIgnoreCase);

    internal string Check(string raw, bool directory)
    {
        string name = directory && raw.EndsWith('/') ? raw[..^1] : raw;
        var segments = name.Split('/');
        if (segments.Length > 32 || !name.IsNormalized(NormalizationForm.FormKC) ||
            name.IndexOfAny(['\\', ':', '<', '>', '"', '|', '?', '*']) >= 0 ||
            name.EnumerateRunes().Any(c => Rune.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format))
            throw UnsafeName();
        string path = "";
        for (int i = 0; i < segments.Length; i++)
        {
            string segment = segments[i];
            if (segment.Length == 0 || segment != segment.Trim() || segment.EndsWith('.') ||
                segment.Contains('~') || DeviceName(segment))
                throw UnsafeName();
            path = i == 0 ? segment : path + "/" + segment;
            bool leaf = i == segments.Length - 1;
            bool dir = !leaf || directory;
            if (seen.TryGetValue(path, out var prior) &&
                (prior.Name != path || prior.Directory != dir || (leaf && prior.Explicit)))
                throw UnsafeName();
            if (leaf || prior is null) seen[path] = new(path, dir, leaf);
        }
        return name;
    }

    static bool DeviceName(string segment)
    {
        string stem = segment.Split('.', 2)[0].TrimEnd().ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
             stem.StartsWith("LPT", StringComparison.Ordinal)) && stem[3] is >= '0' and <= '9');
    }

    static ToolException UnsafeName() =>
        new("The archive contains an unsafe or ambiguous entry name.");
}
