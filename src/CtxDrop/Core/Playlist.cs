using System.Text;

namespace CtxDrop.Core;

/// <summary>
/// M3U playlists as plain data: build one from a set of media files, and read one back
/// into the files it names. A playlist is a text file; no tool is involved.
/// </summary>
public static class Playlist
{
    /// <summary>
    /// The playlist text for the files, in the given order, with the #EXTM3U header and
    /// one #EXTINF line per file. Path rule: when every file sits in one folder, entries
    /// are file names only (the playlist belongs beside them); when the files span
    /// folders, entries are full paths so the list works from anywhere.
    /// </summary>
    public static string Build(IReadOnlyList<string> paths)
    {
        bool oneFolder = paths.Count > 0 && paths.All(p =>
            string.Equals(Path.GetDirectoryName(p), Path.GetDirectoryName(paths[0]), StringComparison.OrdinalIgnoreCase));
        var sb = new StringBuilder();
        sb.Append("#EXTM3U\n");
        foreach (var p in paths)
        {
            sb.Append("#EXTINF:-1,").Append(Path.GetFileName(p)).Append('\n');
            sb.Append(oneFolder ? Path.GetFileName(p) : p).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>
    /// The file entries of a playlist, in order. Blank lines and every # line (the header,
    /// #EXTINF lines, other directives) are not entries.
    /// </summary>
    public static List<string> ParseEntries(string text)
    {
        var entries = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            entries.Add(line);
        }
        return entries;
    }

    /// <summary>A web entry (http, https, ftp, rtsp). Playlists name local files here; web entries are never fetched.</summary>
    public static bool IsUrl(string entry) =>
        Uri.TryCreate(entry, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "ftp" or "rtsp";

    /// <summary>
    /// Where an entry is looked for, in order: a relative entry resolves against the
    /// playlist's folder first, then as written; a rooted entry is taken as written.
    /// </summary>
    public static IReadOnlyList<string> Candidates(string playlistDir, string entry) =>
        Path.IsPathRooted(entry)
            ? [entry]
            : [Path.GetFullPath(Path.Combine(playlistDir, entry)), entry];

    /// <summary>The outcome of resolving a playlist's entries against the disk.</summary>
    public sealed record CopyPlan(IReadOnlyList<string> Found, IReadOnlyList<string> Missing, int UrlCount);

    /// <summary>
    /// Splits entries into the files that exist (full paths, each once, in playlist
    /// order), the entries that name nothing on disk (as written), and a count of web
    /// entries, which are skipped without any network access.
    /// </summary>
    public static CopyPlan Plan(string playlistDir, IReadOnlyList<string> entries)
    {
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var missing = new List<string>();
        int urls = 0;
        foreach (var e in entries)
        {
            if (IsUrl(e)) { urls++; continue; }
            var hit = Candidates(playlistDir, e).FirstOrDefault(File.Exists);
            if (hit is null) missing.Add(e);
            else if (seen.Add(Path.GetFullPath(hit))) found.Add(Path.GetFullPath(hit));
        }
        return new CopyPlan(found, missing, urls);
    }
}
