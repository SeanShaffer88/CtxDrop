using System.Diagnostics;
using System.Text.Json;

namespace CtxDrop.Core;

/// <summary>Metadata only. Never follows a named link or reads file contents.</summary>
internal static class FolderInventory
{
    public const string ReportName = "FolderInventory.json";
    public const int EntryLimit = 2_000, DepthLimit = 8;
    public static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(5);

    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
    };

    internal sealed record Row(string Path, string Kind, bool? Empty = null,
        bool LikelyTemporary = false, string? SkipReason = null);
    internal sealed record Report(int Schema, bool Truncated, bool Skipped, string[] Limits,
        bool? RootEmpty, Row[] Entries);

    internal static Report Scan(string path, CancellationToken ct, int maxEntries = EntryLimit,
        int maxDepth = DepthLimit, TimeSpan? timeLimit = null, string? reportFolder = null)
    {
        ct.ThrowIfCancellationRequested();
        var root = Normalize(path, "Select one existing local fixed NTFS folder, not a drive root.");
        var stopwatch = Stopwatch.StartNew();
        var budget = timeLimit ?? TimeLimit;
        var entries = new List<Row>();
        var limits = new HashSet<string>(StringComparer.Ordinal);
        bool skipped = false;
        Report report;
        try
        {
            using var pin = WindowsRestoreHandle.Open(root, directory: true, forRemoval: false,
                requireLocalContent: true);
            var rootEmpty = Visit(root, 0, null);
            report = new(1, limits.Count > 0, skipped, [.. limits.Order(StringComparer.Ordinal)],
                rootEmpty, [.. entries.OrderBy(e => e.Path, StringComparer.Ordinal)]);
            if (reportFolder is not null)
                PublishReport(pin.Identity(), reportFolder, JsonSerializer.Serialize(report, Json), ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ToolException("Cannot read the selected ordinary folder on a local fixed NTFS drive. Links, offline folders and unsafe ancestors are refused.");
        }

        return report;

        bool Stop()
        {
            ct.ThrowIfCancellationRequested();
            if (stopwatch.Elapsed >= budget) limits.Add("time");
            if (entries.Count >= maxEntries) limits.Add("entries");
            return limits.Contains("time") || limits.Contains("entries");
        }

        bool? Visit(string directory, int depth, int? row)
        {
            if (Stop()) return null;
            bool any = false;
            try
            {
                using var children = new DirectoryInfo(directory).EnumerateFileSystemInfos("*",
                    new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false })
                    .GetEnumerator();
                while (!Stop())
                {
                    if (!children.MoveNext()) return !any;
                    any = true;
                    if (Stop()) return null;
                    var child = children.Current;
                    var relative = Path.GetRelativePath(root, child.FullName).Replace('\\', '/');
                    FileAttributes attributes;
                    try { attributes = child.Attributes; }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        skipped = true;
                        entries.Add(new(relative, "unknown", SkipReason: "metadata-unavailable"));
                        continue;
                    }

                    bool dir = (attributes & FileAttributes.Directory) != 0;
                    if (WindowsRestoreHandle.IsOfflinePlaceholder(attributes))
                    {
                        skipped = true;
                        entries.Add(new(relative, "offline", SkipReason: "offline-or-recall"));
                    }
                    else if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        skipped = true;
                        entries.Add(new(relative, "reparse", SkipReason: "target-not-checked"));
                    }
                    else if ((attributes & FileAttributes.System) != 0)
                    {
                        skipped = true;
                        entries.Add(new(relative, dir ? "directory" : "file", SkipReason: "system"));
                    }
                    else if (dir)
                    {
                        var index = entries.Count;
                        entries.Add(new(relative, "directory"));
                        if (depth + 1 >= maxDepth)
                        {
                            limits.Add("depth");
                            entries[index] = entries[index] with { SkipReason = "depth-limit" };
                            continue;
                        }
                        if (Stop()) return null;
                        try
                        {
                            using var pin = WindowsRestoreHandle.Open(child.FullName, directory: true,
                                forRemoval: false, requireLocalContent: true);
                            entries[index] = entries[index] with { Empty = Visit(child.FullName, depth + 1, index) };
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            skipped = true;
                            entries[index] = entries[index] with { SkipReason = "cannot-safely-read" };
                        }
                    }
                    else
                    {
                        bool temporary = Path.GetExtension(child.Name).ToLowerInvariant() is ".tmp" or ".temp" or ".swp";
                        entries.Add(new(relative, "file", LikelyTemporary: temporary));
                    }
                }
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                skipped = true;
                if (row is int index) entries[index] = entries[index] with { SkipReason = "cannot-enumerate" };
                return null;
            }
        }
    }

    static void PublishReport(FileIdentity source, string output, string json, CancellationToken ct)
    {
        var dir = Normalize(output, "Select an existing local NTFS output folder, not a drive root.");
        try
        {
            using var outputPin = WindowsRestoreHandle.Open(dir, directory: true, forRemoval: false,
                requireLocalContent: true);
            // Compare pinned identity, not spelling (which may differ due to a short name).
            if (outputPin.ContainsDirectory(source))
                throw new ToolException("Choose a report folder outside the selected folder.");
            var bytes = System.Text.Encoding.UTF8.GetBytes(json + Environment.NewLine);
            ct.ThrowIfCancellationRequested();
            WindowsRestoreHandle.PublishNewFile(Path.Combine(dir, ReportName), bytes, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ToolException("Could not save the inventory to the selected output folder. Use a writable local NTFS folder with no existing FolderInventory.json.");
        }
    }

    static string Normalize(string path, string error)
    {
        try
        {
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (Path.GetPathRoot(full) is not { Length: 3 } root ||
                full.Length <= root.Length || full.AsSpan(root.Length).Contains(':') ||
                full.AsSpan(root.Length).Count(Path.DirectorySeparatorChar) > 64)
                throw new ToolException(error);
            return full;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            throw new ToolException(error);
        }
    }
}
