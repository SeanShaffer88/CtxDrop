using CtxDrop.Core;

namespace CtxDrop.UI;

/// <summary>English intent phrases that make actions searchable without their catalog names.</summary>
internal static class ActionIntentSearch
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
        var intent = Intents.TryGetValue(action.Id, out var terms) ? terms : "";
        var hay = $"{action.Title} {action.DetailText} {action.Section} {Loc.ActionTitle(action)} {Loc.ActionDetail(action)} {Loc.Section(action.Section)} {intent}";
        return words.All(w => hay.Contains(w, StringComparison.OrdinalIgnoreCase));
    }
}