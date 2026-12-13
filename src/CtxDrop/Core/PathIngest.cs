namespace CtxDrop.Core;

public sealed record IngestResult(List<InputItem> Items, List<string> Problems, bool Truncated);

/// <summary>
/// Turns raw paths (from argv or a window drop) into a deduplicated file list.
/// Both entry points go through here so they behave identically.
/// </summary>
public static class PathIngest
{
    public static IngestResult Ingest(IEnumerable<string> rawPaths, int maxFiles) =>
        Ingest(rawPaths, maxFiles, expandFolders: true);

    internal static IngestResult Ingest(IEnumerable<string> rawPaths, int maxFiles, bool expandFolders)
    {
        var items = new List<InputItem>();
        var problems = new List<string>();
        var seen = new HashSet<string>(PathIdentity.Comparer);
        bool truncated = false;

        foreach (var raw in rawPaths)
        {
            if (truncated) break;
            var p = raw.Trim().Trim('"');
            if (p.Length == 0) continue;

            string full;
            try { full = Native.LongPath(Path.GetFullPath(p)); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                problems.Add($"Invalid path: {raw}");
                continue;
            }

            if (File.Exists(full))
            {
                truncated = !Add(full, Path.GetDirectoryName(full) ?? full, null);
            }
            else if (expandFolders && Directory.Exists(full))
            {
                var trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var baseDir = Path.GetDirectoryName(trimmed) ?? full;
                truncated = !ExpandDirectory(full, baseDir);
            }
            else
            {
                problems.Add($"Not found: {p}");
            }
        }

        return new IngestResult(items, problems, truncated);

        bool Add(string path, string baseDir, string? root)
        {
            if (!seen.Add(path)) return true;
            if (items.Count >= maxFiles) return false;
            long size = 0;
            try { size = new FileInfo(path).Length; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            items.Add(new InputItem { Path = path, BaseDir = baseDir, Size = size, Root = root });
            return true;
        }

        // Depth-first, sorted, skipping hidden/system entries and never following
        // symlinks or junctions (they can loop). Cloud placeholder folders are still walked.
        bool ExpandDirectory(string root, string baseDir)
        {
            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var dir = stack.Pop();
                List<FileSystemInfo> entries;
                try
                {
                    entries = new DirectoryInfo(dir).EnumerateFileSystemInfos()
                        .Where(e => (e.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
                        .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    problems.Add($"CtxDrop cannot read folder: {dir}");
                    continue;
                }

                foreach (var e in entries.OfType<FileInfo>())
                    if (!Add(e.FullName, baseDir, root)) return false;

                foreach (var d in entries.OfType<DirectoryInfo>().Reverse())
                {
                    if (d.LinkTarget != null) continue;
                    stack.Push(d.FullName);
                }
            }
            return true;
        }
    }
}
