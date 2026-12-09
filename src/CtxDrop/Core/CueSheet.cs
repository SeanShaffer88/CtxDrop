namespace CtxDrop.Core;

/// <summary>One track of a cue sheet: its number, its title when the sheet names one,
/// and where it starts, in seconds.</summary>
public sealed record CueTrack(int Number, string? Title, double Start);

/// <summary>One part of the split plan: a track with its length. A null length means
/// the part runs to the end of the file (the last track, when the file length is
/// unknown).</summary>
public sealed record CuePart(int Number, string? Title, double Start, double? Length)
{
    /// <summary>"01 - Title" with the title made file-name safe; the number alone
    /// when the sheet names no title.</summary>
    public string FileName(string ext) => Title is { Length: > 0 } t
        ? $"{Number:00} - {OutputPlanner.SafeStem(t)}{ext}"
        : $"{Number:00}{ext}";
}

/// <summary>
/// A parsed cue sheet and the split plan built from it. Pure text work, in the
/// VideoJoin plan style: the handler probes the file length and runs FFmpeg;
/// everything about the sheet itself is decided here.
///
/// The shape covered is the common single-file album sheet: one FILE entry and
/// one TRACK per song, each with an INDEX 01 start. Times are mm:ss:ff at 75
/// frames per second. A track with no INDEX 01 has no start to cut at, so it
/// takes no part; a sheet with no INDEX 01 times at all is refused.
/// </summary>
public sealed record CueSheet(IReadOnlyList<CueTrack> Tracks)
{
    public static CueSheet Parse(string text)
    {
        var tracks = new List<CueTrack>();
        int? number = null;
        string? title = null;
        double? start = null;

        void Flush()
        {
            if (number is { } n && start is { } s) tracks.Add(new CueTrack(n, title, s));
            number = null; title = null; start = null;
        }

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var keyword = line.Split([' ', '\t'], 2)[0].ToUpperInvariant();
            var rest = line[keyword.Length..].Trim();
            switch (keyword)
            {
                case "TRACK":
                    Flush();
                    var parts = rest.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                    number = parts.Length > 0 && int.TryParse(parts[0], out var tn) ? tn : tracks.Count + 1;
                    break;
                case "TITLE":
                    // A TITLE before the first TRACK names the album, not a track.
                    if (number is not null) title = Unquote(rest);
                    break;
                case "INDEX":
                    var ip = rest.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                    if (ip.Length == 2 && ip[0] == "01" && TryParseTime(ip[1], out var t)) start = t;
                    break;
            }
        }
        Flush();

        if (tracks.Count == 0)
            throw new ToolException("The cue sheet lists no track start times (INDEX 01), so there is nothing to split by.");
        return new CueSheet(tracks);
    }

    /// <summary>mm:ss:ff at 75 frames per second → seconds.</summary>
    public static bool TryParseTime(string text, out double seconds)
    {
        seconds = 0;
        var p = text.Split(':');
        if (p.Length != 3) return false;
        if (!int.TryParse(p[0], out var m) || !int.TryParse(p[1], out var s) || !int.TryParse(p[2], out var f)) return false;
        if (m < 0 || s < 0 || s > 59 || f < 0 || f > 74) return false;
        seconds = m * 60.0 + s + f / 75.0;
        return true;
    }

    static string Unquote(string s)
    {
        s = s.Trim();
        if (s.Length >= 2 && s[0] == '"' && s[^1] == '"') s = s[1..^1].Replace("\"\"", "\"");
        return s;
    }

    /// <summary>
    /// The parts, in sheet order: each part runs to the next track's start; the
    /// last runs to the probed file length, or stays open when the length is
    /// unknown (0). A part with no room (its start is not before its end) drops
    /// out, so a sheet can never yield an empty file.
    /// </summary>
    public static List<CuePart> BuildParts(IReadOnlyList<CueTrack> tracks, double duration)
    {
        var parts = new List<CuePart>();
        for (var i = 0; i < tracks.Count; i++)
        {
            var t = tracks[i];
            double? length;
            if (i + 1 < tracks.Count) length = tracks[i + 1].Start - t.Start;
            else length = duration > t.Start ? duration - t.Start : null;
            if (length is { } l && l <= 0) continue;
            parts.Add(new CuePart(t.Number, t.Title, t.Start, length));
        }
        return parts;
    }
}
