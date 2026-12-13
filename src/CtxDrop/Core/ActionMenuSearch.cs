using System.Text.RegularExpressions;

namespace CtxDrop.Core;

/// <summary>Canonical intent matching; hosts prune the menu tree instead of flattening search results.</summary>
public static class ActionMenuSearch
{
    static readonly IReadOnlyDictionary<string, string> Intents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["image.resize"] = "make smaller shrink smaller reduce size resize dimensions downscale",
        ["image.half"] = "make smaller shrink smaller reduce size resize dimensions downscale",
        ["image.fit1280"] = "make smaller shrink smaller reduce size resize dimensions downscale",
        ["image.fit1920"] = "make smaller shrink smaller reduce size resize dimensions downscale",
        ["video.scale"] = "make smaller shrink smaller reduce size resize resolution scale",
        ["video.mute"] = "mute silence remove audio no sound",
        ["image.strip"] = "remove gps remove location remove metadata strip metadata geotag",
    };
    // A bare byte-limit expression is a discovery query, not a new argument or a Run command.
    // Anchor it so file names, pixel sizes and unrelated searches keep their normal behavior.
    static readonly Regex BytesQuery = new(
        @"\A(?:(?:under|below|less than|at most|up to|no more than|max(?:imum)?(?: file size)?|limit(?: to)?|fit(?: under| within)?|<=|<)\s*)?[0-9]+(?:[.,][0-9]+)?\s*(?:[kmg]i?b|bytes?)\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    const string UploadIntents = "upload limit maximum target file size byte cap budget smaller compress";

    public static bool Matches(DropAction action, IReadOnlyList<string> words)
    {
        if (words.Count == 0) return true;
        var intent = Intents.GetValueOrDefault(action.Id, "");
        if (action.Id is "image.fit" or "video.fit")
        {
            if (words.Count <= 9 && words.Sum(w => w.Length) <= 80 && BytesQuery.IsMatch(string.Join(' ', words)))
                return true;
            intent = UploadIntents + " " + Loc.T("search.uploadLimit", "upload limit maximum file size");
        }
        var aliases=string.Join(" ",ActionPresentation.CompatibilityIds(action.Id).Select(id=>id+" "+Loc.T("action."+id,id)));
        var hay = $"{aliases} {action.Id} {action.Title} {action.DetailText} {action.Section} {Loc.ActionTitle(action)} {Loc.ActionDetail(action)} {Loc.Section(action.Section)} {intent}";
        return words.All(w => hay.Contains(w, StringComparison.OrdinalIgnoreCase));
    }
}
