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
    public static bool Matches(DropAction action, IReadOnlyList<string> words)
    {
        if (words.Count == 0) return true;
        var intent = Intents.GetValueOrDefault(action.Id, "");
        var aliases=string.Join(" ",ActionPresentation.CompatibilityIds(action.Id).Select(id=>id+" "+Loc.T("action."+id,id)));
        var hay = $"{aliases} {action.Id} {action.Title} {action.DetailText} {action.Section} {Loc.ActionTitle(action)} {Loc.ActionDetail(action)} {Loc.Section(action.Section)} {intent}";
        return words.All(w => hay.Contains(w, StringComparison.OrdinalIgnoreCase));
    }
}
