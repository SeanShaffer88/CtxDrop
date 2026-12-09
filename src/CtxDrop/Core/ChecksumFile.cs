namespace CtxDrop.Core;

/// <summary>One parsed line of a checksum file: the expected hash and the file it names.
/// A null name is a bare hash — that line names the checksum file's own stem sibling.</summary>
public sealed record ChecksumEntry(string Hash, string? Name);

public enum ChecksumStatus { Ok, Mismatch, Missing }

/// <summary>One verified file: the name as written in the checksum file and the verdict.</summary>
public sealed record ChecksumLine(string Name, ChecksumStatus Status);

/// <summary>
/// Parses .sha256/.sha512/.md5 checksum files and judges the results. Pure: the handler
/// supplies file existence and real hashes, this type owns the text rules, so the parse
/// and the verdict build test without a disk.
/// </summary>
public static class ChecksumFile
{
    /// <summary>The hash algorithm a checksum file's extension names, or null for any other file.</summary>
    public static string? AlgorithmForExtension(string ext) => ext.ToLowerInvariant() switch
    {
        ".sha256" => "sha256",
        ".sha512" => "sha512",
        ".md5" => "md5",
        _ => null,
    };

    static int HashLength(string algorithm) => algorithm switch
    {
        "sha256" => 64,
        "sha512" => 128,
        "md5" => 32,
        _ => 0,
    };

    static bool IsHex(string s)
    {
        if (s.Length == 0) return false;
        foreach (var ch in s) if (!Uri.IsHexDigit(ch)) return false;
        return true;
    }

    /// <summary>
    /// Reads the entries of a checksum file. Both common line shapes count:
    /// "hash  name" and "hash *name" (the star marks binary mode). A line that holds
    /// only a hash is a bare entry. Blank lines, "#" comments, and lines whose first
    /// token is not a hash of the algorithm's length are not entries and are skipped.
    /// </summary>
    public static IReadOnlyList<ChecksumEntry> Parse(string text, string algorithm)
    {
        int len = HashLength(algorithm);
        var entries = new List<ChecksumEntry>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            int cut = line.IndexOfAny([' ', '\t']);
            var hash = cut < 0 ? line : line[..cut];
            if (hash.Length != len || !IsHex(hash)) continue;
            string? name = null;
            if (cut >= 0)
            {
                var rest = line[cut..].Trim();
                if (rest.StartsWith('*')) rest = rest[1..].Trim();
                if (rest.Length > 0) name = rest;
            }
            entries.Add(new ChecksumEntry(hash.ToLowerInvariant(), name));
        }
        return entries;
    }

    /// <summary>The file an entry names: beside the checksum file, or — for a bare hash —
    /// the sibling that shares the checksum file's name minus its last extension
    /// ("movie.iso.sha256" names "movie.iso").</summary>
    public static string TargetPath(ChecksumEntry entry, string checksumPath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(checksumPath))!;
        return entry.Name is { } name
            ? Path.GetFullPath(Path.Combine(dir, name))
            : Path.Combine(dir, Path.GetFileNameWithoutExtension(checksumPath));
    }

    /// <summary>The name a verdict line shows: the written name, or the bare target's file name.</summary>
    public static string DisplayName(ChecksumEntry entry, string checksumPath) =>
        entry.Name ?? Path.GetFileName(TargetPath(entry, checksumPath));

    /// <summary>Judges one file. A null actual hash means the file is not there.</summary>
    public static ChecksumLine Judge(string name, string expected, string? actual) =>
        new(name, actual is null ? ChecksumStatus.Missing
            : string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase) ? ChecksumStatus.Ok
            : ChecksumStatus.Mismatch);

    public static bool AllOk(IReadOnlyList<ChecksumLine> lines) =>
        lines.All(l => l.Status == ChecksumStatus.Ok);

    /// <summary>The result text: one line per file, in checksum-file order.</summary>
    public static string Report(IReadOnlyList<ChecksumLine> lines) =>
        string.Join(Environment.NewLine, lines.Select(l => $"{l.Name}: {l.Status switch
        {
            ChecksumStatus.Ok => "OK",
            ChecksumStatus.Missing => "MISSING",
            _ => "FAILED",
        }}"));
}
