namespace CtxDrop.Core;

/// <summary>A user-owned folder favorite. Paths are literal absolute locations, never command templates.</summary>
public sealed class MoveLocation
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Path { get; set; } = "";
}
public sealed record MoveDestination(string Id, string Label, string Path, bool IsDefault, bool Available);

/// <summary>Bounded move-location metadata and merging; hosts supply platform folders and availability.</summary>
public static class MoveDestinations
{
    public static IReadOnlyList<string> DefaultIds { get; } = Array.AsReadOnly(new[] { "desktop", "documents", "downloads", "pictures", "music", "videos" });
    public static string DefaultLabel(string id) => id switch
    {
        "desktop" => Loc.T("move.default.desktop", "Desktop"), "documents" => Loc.T("move.default.documents", "Documents"),
        "downloads" => Loc.T("move.default.downloads", "Downloads"), "pictures" => Loc.T("move.default.pictures", "Pictures"),
        "music" => Loc.T("move.default.music", "Music"), "videos" => Loc.T("move.default.videos", "Videos"), _ => id,
    };
    public static void Normalize(Settings settings)
    {
        settings.HiddenMoveDefaults = (settings.HiddenMoveDefaults ?? []).Select(id => id?.Trim().ToLowerInvariant()).OfType<string>()
            .Where(DefaultIds.Contains).Distinct(StringComparer.Ordinal).ToList();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var paths = new HashSet<string>(PathIdentity.Comparer);
        var clean = new List<MoveLocation>();
        foreach (var location in (settings.MoveLocations ?? []).Take(128))
        {
            if (location is null || !Guid.TryParse(location.Id, out var guid) || string.IsNullOrWhiteSpace(location.Label)
                || location.Label.Length > 80 || location.Label.Any(char.IsControl) || location.Path is null || location.Path.Length > 32768
                || !System.IO.Path.IsPathFullyQualified(location.Path)) continue;
            try
            {
                string path = System.IO.Path.GetFullPath(location.Path);
                if (!ids.Add(guid.ToString("N")) || !paths.Add(path)) continue;
                clean.Add(new() { Id = guid.ToString("N"), Label = location.Label.Trim(), Path = path });
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { }
        }
        settings.MoveLocations = clean;
    }
    public static IReadOnlyList<MoveDestination> Build(Settings settings, IReadOnlyDictionary<string, string> defaultPaths, Func<string, bool> exists)
    {
        var result = new List<MoveDestination>();
        foreach (string id in DefaultIds)
            if (!settings.HiddenMoveDefaults.Contains(id) && defaultPaths.TryGetValue(id, out string? path) && path.Length > 0 && exists(path))
                result.Add(new(id, DefaultLabel(id), path, true, true));
        foreach (var location in settings.MoveLocations)
            result.Add(new(location.Id, location.Label, location.Path, false, exists(location.Path)));
        return Array.AsReadOnly(result.ToArray());
    }
}
