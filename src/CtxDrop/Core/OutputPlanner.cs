using System.Collections.Concurrent;

namespace CtxDrop.Core;

public sealed class OutputTarget
{
    public required string FinalPath { get; init; }
    /// <summary>Where the work is written; renamed to FinalPath only after it succeeds.</summary>
    public required string TempPath { get; init; }
    public bool IsFolder { get; init; }
    public bool Fallback { get; init; }
    public bool Committed { get; set; }
}

/// <summary>
/// Picks output names. Rules: never overwrite anything (sources included), add _2, _3… on
/// collision, write to a temp name first, and fall back to Documents\CtxDrop Output when
/// the source folder is read-only.
/// </summary>
public sealed class OutputPlanner(Settings settings)
{
    static readonly ConcurrentDictionary<string, byte> Reserved = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, bool> _writable = new(StringComparer.OrdinalIgnoreCase);

    public static string FallbackDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "CtxDrop Output");

    public const long MinFreeBytes = 64L * 1024 * 1024;

    public (string Dir, bool Fallback) ResolveDir(string sourceDir)
    {
        var dir = settings.OutputLocation switch
        {
            "subfolder" => Path.Combine(sourceDir, settings.SubfolderName),
            "folder" when !string.IsNullOrWhiteSpace(settings.OutputFolder) =>
                Environment.ExpandEnvironmentVariables(settings.OutputFolder),
            _ => sourceDir,
        };
        if (IsWritable(dir)) return (dir, false);
        if (IsWritable(FallbackDir)) return (FallbackDir, true);
        throw new ToolException($"No writable output folder (tried {dir} and {FallbackDir}).");
    }

    public OutputTarget Reserve(string sourceDir, string stem, string ext, bool folder = false)
    {
        var (dir, fallback) = ResolveDir(sourceDir);
        EnsureSpace(dir);
        stem = SafeStem(stem);
        for (int i = 1; i < 100_000; i++)
        {
            var final = Path.Combine(dir, (i == 1 ? stem : $"{stem}_{i}") + ext);
            if (File.Exists(final) || Directory.Exists(final)) continue;
            if (!Reserved.TryAdd(final, 0)) continue;

            var tag = Guid.NewGuid().ToString("N")[..6];
            var temp = Path.Combine(dir, $"{stem}.ctxdrop-{tag}.partial{ext}");
            if (folder) Directory.CreateDirectory(temp);
            return new OutputTarget { FinalPath = final, TempPath = temp, IsFolder = folder, Fallback = fallback };
        }
        throw new ToolException("Couldn't find a free output name.");
    }

    public static void Commit(OutputTarget t)
    {
        if (t.IsFolder)
        {
            if (!Directory.Exists(t.TempPath) || !Directory.EnumerateFileSystemEntries(t.TempPath).Any())
                throw new ToolException("Nothing was written to the output folder.");
            Directory.Move(t.TempPath, t.FinalPath);
        }
        else
        {
            var fi = new FileInfo(t.TempPath);
            if (!fi.Exists || fi.Length == 0) throw new ToolException("The output file is missing or empty.");
            File.Move(t.TempPath, t.FinalPath, overwrite: false);
        }
        t.Committed = true;
    }

    public static void Discard(OutputTarget t)
    {
        try
        {
            if (t.IsFolder) { if (Directory.Exists(t.TempPath)) Directory.Delete(t.TempPath, recursive: true); }
            else if (File.Exists(t.TempPath)) File.Delete(t.TempPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Couldn't remove partial output {t.TempPath}", ex);
        }
    }

    public static void Release(OutputTarget t) => Reserved.TryRemove(t.FinalPath, out _);

    public static string SafeStem(string stem)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(stem.Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c).ToArray()).Trim().TrimEnd('.');
        return clean.Length == 0 ? "output" : clean;
    }

    bool IsWritable(string dir)
    {
        if (_writable.TryGetValue(dir, out var ok)) return ok;
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, $".ctxdrop-probe-{Guid.NewGuid():N}");
            using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
            ok = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ok = false;
        }
        _writable[dir] = ok;
        return ok;
    }

    /// <summary>
    /// How many bytes extracting into <paramref name="dir"/> may write: the free space minus a reserve of 5% of the
    /// drive (at least 64 MB, at most 1 GB), so a bad or oversized archive can't fill the disk. Unlimited for
    /// network paths and drives that can't be measured.
    /// </summary>
    public static long ExtractBudget(string dir)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(dir));
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return long.MaxValue;
            var drive = new DriveInfo(root);
            if (!drive.IsReady) return long.MaxValue;
            long reserve = Math.Clamp(drive.TotalSize / 20, MinFreeBytes, 1L << 30);
            return Math.Max(0, drive.AvailableFreeSpace - reserve);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { return long.MaxValue; }
    }

    public static ToolException NoRoomToExtract(string dir) => new(string.Format(CultureInfo.InvariantCulture,
        "Not enough free space on {0} to extract this; stopped before the drive filled up.",
        (Path.GetPathRoot(Path.GetFullPath(dir)) ?? dir).TrimEnd('\\')));

    static void EnsureSpace(string dir)
    {
        try
        {
            var root = Path.GetPathRoot(dir);
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return;
            var drive = new DriveInfo(root);
            if (drive.IsReady && drive.AvailableFreeSpace < MinFreeBytes)
                throw new ToolException($"Not enough free space on {root.TrimEnd('\\')} (less than 64 MB left).");
        }
        catch (ArgumentException) { }
    }
}
