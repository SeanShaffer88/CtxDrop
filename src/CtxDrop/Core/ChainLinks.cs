namespace CtxDrop.Core;

/// <summary>
/// The Explorer Send To links for saved chains: one link per chain, named
/// "CtxDrop - &lt;chain name&gt;.lnk", that runs the chain on the files Explorer
/// appends. This class only does the naming math — which links a set of chain
/// names wants, and which existing links no chain wants any more — so it is
/// tested without touching the disk. The disk work lives in ShellOps.
/// </summary>
public static class ChainLinks
{
    /// <summary>Every chain link's file name starts with this; the plain app link
    /// "CtxDrop.lnk" does not, so a sync never touches it.</summary>
    public const string Prefix = "CtxDrop - ";

    public const string Suffix = ".lnk";

    /// <summary>The link file name for one chain name: the name with every
    /// file-name-invalid character replaced by a dash.</summary>
    public static string LinkFileName(string chainName) => Prefix + Sanitize(chainName) + Suffix;

    /// <summary>The links a set of chain names wants, in name order. Two names that
    /// sanitize to the same file name share one link (the later name wins it).</summary>
    public static List<(string ChainName, string FileName)> DesiredLinks(IEnumerable<string> chainNames)
    {
        var byFile = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in chainNames)
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            byFile[LinkFileName(name)] = name.Trim();
        }
        return byFile.Select(kv => (ChainName: kv.Value, FileName: kv.Key))
            .OrderBy(l => l.FileName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Existing file names that look like chain links but no chain wants
    /// any more — the ones a sync deletes. Names without the chain prefix are
    /// never stale: they are not ours to remove.</summary>
    public static List<string> StaleLinks(IEnumerable<string> chainNames, IEnumerable<string> existingFileNames)
    {
        var desired = DesiredLinks(chainNames).Select(l => l.FileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return existingFileNames
            .Where(f => f.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
                && f.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase)
                && !desired.Contains(f))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The shortcut arguments for one chain: the run-chain verb with the
    /// name quoted, so Explorer's appended file paths land after it as the files.</summary>
    public static string ArgumentsFor(string chainName) =>
        "run-chain \"" + chainName.Trim().Replace("\"", "\\\"") + "\"";

    static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Trim().Select(c => invalid.Contains(c) ? '-' : c).ToArray();
        var clean = new string(chars).Trim().TrimEnd('.');
        return clean.Length == 0 ? "unnamed" : clean;
    }
}
