namespace CtxDrop.Core;

/// <summary>
/// Input-size guardrails for one job. Defaults mirror the limits the app already enforces
/// piecemeal (folder file cap from settings, 100 MP images in ImageOps, 64 MB text in
/// DocOps/Compare); low-memory mode halves the folder cap, forces one parallel job and
/// lowers the total-input ceiling.
/// </summary>
public sealed record PerformanceLimits(int MaxParallelJobs, long MaxInputFileBytes, int MaxFolderFiles)
{
    /// <summary>Limits derived from settings (low-memory applied when the setting or flag is on).</summary>
    public static PerformanceLimits FromSettings(Settings s, bool forceLowMemory = false)
    {
        bool low = forceLowMemory || s.LowMemoryMode;
        return low
            ? new PerformanceLimits(1, 1L * 1024 * 1024 * 1024, Math.Max(1, s.MaxFolderFiles / 2))
            : new PerformanceLimits(s.MaxParallelJobs, 4L * 1024 * 1024 * 1024, s.MaxFolderFiles);
    }
}

/// <summary>Checks a job's inputs against <see cref="PerformanceLimits"/> before work starts.</summary>
public sealed class PerformanceGuard(PerformanceLimits limits)
{
    /// <summary>The limits this guard enforces.</summary>
    public PerformanceLimits Limits => limits;

    /// <summary>A warning when the dropped items exceed a limit, else null.</summary>
    public string? CheckItems(IReadOnlyList<InputItem> items)
    {
        if (items.Count > limits.MaxFolderFiles)
            return $"This drop has {items.Count:N0} files, above the {limits.MaxFolderFiles:N0} limit. Split the drop, or raise MaxFolderFiles in settings.";
        long total = items.Sum(i => Math.Max(0, i.Size));
        if (total > limits.MaxInputFileBytes)
            return $"This drop totals {total / 1024.0 / 1024 / 1024:F1} GB, above the {limits.MaxInputFileBytes / 1024.0 / 1024 / 1024:F1} GB limit. Split the drop, or turn off low-memory mode.";
        return null;
    }

    /// <summary>A warning when the given paths (files or folders) exceed a limit, else null.</summary>
    public string? Check(IReadOnlyList<string> inputs)
    {
        long totalBytes = 0;
        int fileCount = 0;
        foreach (var path in inputs)
        {
            if (Directory.Exists(path))
            {
                foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    fileCount++;
                    try { totalBytes += new FileInfo(f).Length; } catch (IOException) { }
                }
            }
            else if (File.Exists(path))
            {
                totalBytes += new FileInfo(path).Length;
                fileCount++;
            }
        }
        if (fileCount > limits.MaxFolderFiles)
            return $"Input has {fileCount:N0} files, above the {limits.MaxFolderFiles:N0} limit.";
        if (totalBytes > limits.MaxInputFileBytes)
            return $"Input totals {totalBytes / 1024.0 / 1024 / 1024:F1} GB, above the {limits.MaxInputFileBytes / 1024.0 / 1024 / 1024:F1} GB limit.";
        return null;
    }
}
