namespace CtxDrop.Core;

/// <summary>
/// Removes CtxDrop's own leftovers from a crash, a forced exit or a power cut: decoded images in %TEMP%\CtxDrop,
/// LibreOffice work folders (they hold a copy of the converted document) and unfinished FFmpeg downloads.
/// Only names CtxDrop creates, only once they're a day old (so a job running in another CtxDrop process is
/// never touched), and never through links.
/// </summary>
public static class TempSweeper
{
    public static readonly TimeSpan MinAge = TimeSpan.FromDays(1);

    /// <summary>Returns how many files and folders were removed.</summary>
    public static int Sweep(DateTime nowUtc, string? tempRoot = null, string? toolsDir = null)
    {
        tempRoot ??= Path.GetTempPath();
        toolsDir ??= AppPaths.ToolsDir;
        var cutoff = nowUtc - MinAge;
        int removed = 0;

        removed += SweepIn(Path.Combine(tempRoot, "CtxDrop"), "*", cutoff);
        removed += SweepIn(tempRoot, "ctxdrop-office-*", cutoff);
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
        try { entries = new DirectoryInfo(dir).EnumerateFileSystemInfos(pattern).ToList(); }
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
