namespace CtxDrop.Core;

/// <summary>
/// Removes old CtxDrop scratch and unfinished downloads. Portable defaults stay within portable state.
/// Nonportable cleanup also recognizes legacy host temporary folders. The age floor reduces interference
/// with active work; cleanup does not traverse a root or entry marked as a reparse point.
/// </summary>
public static class TempSweeper
{
    public static readonly TimeSpan MinAge = TimeSpan.FromDays(1);

    /// <summary>Returns how many files and folders were removed.</summary>
    public static int Sweep(DateTime nowUtc, string? tempRoot = null, string? toolsDir = null)
        => SweepForBoundary(nowUtc, AppPaths.Portable, AppPaths.TempDir, toolsDir ?? AppPaths.ToolsDir, tempRoot, Path.GetTempPath);

    internal static int SweepForBoundary(DateTime nowUtc, bool portable, string appTemp, string toolsDir,
        string? explicitTempRoot, Func<string> hostTemp)
    {
        var cutoff = nowUtc - MinAge;
        int removed = 0;
        if (explicitTempRoot is null && portable)
            removed += SweepIn(appTemp, "*", cutoff);
        else
        {
            string root = explicitTempRoot ?? hostTemp();
            removed += SweepIn(Path.Combine(root, "CtxDrop"), "*", cutoff);
            removed += SweepIn(root, "ctxdrop-office-*", cutoff);
        }
        removed += SweepIn(toolsDir, "ffmpeg-*.download", cutoff);
        removed += SweepIn(toolsDir, "ffmpeg.exe.partial", cutoff);
        if (removed > 0) Log.Info($"Removed {removed} leftover temporary item(s)");
        return removed;
    }

    static int SweepIn(string dir, string pattern, DateTime cutoff)
    {
        if (!Directory.Exists(dir)) return 0;
        int removed = 0;
        IEnumerable<FileSystemInfo> entries;
        try
        {
            var root = new DirectoryInfo(dir);
            if ((root.Attributes & FileAttributes.ReparsePoint) != 0) return 0;
            entries = root.EnumerateFileSystemInfos(pattern).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }

        foreach (var e in entries)
        {
            try
            {
                if ((e.Attributes & FileAttributes.ReparsePoint) != 0 || e.LastWriteTimeUtc > cutoff) continue;
                if (e is DirectoryInfo d) d.Delete(recursive: true); else e.Delete();
                removed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Info($"Couldn't remove leftover {e.FullName}: {ex.Message}");
            }
        }
        return removed;
    }
}
