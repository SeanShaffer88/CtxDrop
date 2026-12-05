using System.Text.Json;

namespace CtxDrop.Core;

/// <summary>
/// UI translations. English lives in the code as the fallback text of every lookup
/// (<c>Loc.T("key", "English")</c>); other languages are embedded JSON files
/// (Localization/&lt;code&gt;.json) mapping the same keys to translated text.
/// Machine-facing output (CLI --json, MCP) is always English.
/// </summary>
public static class Loc
{
    public sealed record Language(string Code, string NativeName, string EnglishName);

    public static readonly IReadOnlyList<Language> Languages =
    [
        new("en", "English", "English"),
        new("es", "Español", "Spanish"),
        new("fr", "Français", "French"),
        new("de", "Deutsch", "German"),
        new("it", "Italiano", "Italian"),
        new("pt-BR", "Português (Brasil)", "Portuguese (Brazil)"),
        new("ru", "Русский", "Russian"),
        new("ja", "日本語", "Japanese"),
        new("ko", "한국어", "Korean"),
        new("zh-Hans", "简体中文", "Chinese (Simplified)"),
    ];

    static Dictionary<string, string> _table = new(StringComparer.Ordinal);

    /// <summary>The active language code, e.g. "en" or "pt-BR".</summary>
    public static string Current { get; private set; } = "en";

    /// <summary>Applies a setting value: a language code, or "auto"/null for the Windows display language.</summary>
    public static void Apply(string? setting)
    {
        var code = Resolve(setting, CultureInfo.CurrentUICulture);
        Current = code;
        _table = code == "en" ? new(StringComparer.Ordinal) : LoadTable(code) ?? new(StringComparer.Ordinal);
    }

    /// <summary>Maps a setting ("auto", "es", "pt", "zh-CN", "pt-br"…) to a supported code, falling back to English.</summary>
    public static string Resolve(string? setting, CultureInfo uiCulture)
    {
        var s = setting?.Trim();
        if (string.IsNullOrEmpty(s) || s.Equals("auto", StringComparison.OrdinalIgnoreCase)) s = uiCulture.Name;
        return Normalize(s) ?? "en";
    }

    /// <summary>Returns the supported code for a culture-ish name, or null when it isn't one of ours.</summary>
    public static string? Normalize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var n = name.Trim().Replace('_', '-');
        foreach (var l in Languages)
            if (l.Code.Equals(n, StringComparison.OrdinalIgnoreCase)) return l.Code;

        var lower = n.ToLowerInvariant();
        if (lower.StartsWith("zh", StringComparison.Ordinal)) return "zh-Hans"; // zh, zh-CN, zh-SG, zh-Hans-*
        if (lower.StartsWith("pt", StringComparison.Ordinal)) return "pt-BR";   // pt, pt-PT fall back to Brazilian
        var primary = lower.Split('-')[0];
        foreach (var l in Languages)
            if (l.Code.Equals(primary, StringComparison.OrdinalIgnoreCase)) return l.Code;
        return null;
    }

    public static string T(string key, string english) =>
        _table.TryGetValue(key, out var v) && v.Length > 0 ? v : english;

    public static string F(string key, string english, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, T(key, english), args);

    /// <summary>Count phrase with plural forms: keys "key.one", "key.few", "key.many", "key.other"; {0} is the number.</summary>
    public static string N(string key, int n, string englishOne, string englishOther)
    {
        var form = PluralForm(Current, n);
        string? text = null;
        if (_table.Count > 0)
        {
            if (_table.TryGetValue($"{key}.{form}", out var t) && t.Length > 0) text = t;
            else if (_table.TryGetValue($"{key}.other", out var o) && o.Length > 0) text = o;
        }
        text ??= n == 1 ? englishOne : englishOther;
        return string.Format(CultureInfo.CurrentCulture, text, n);
    }

    /// <summary>CLDR cardinal categories for the languages we ship (integers only).</summary>
    public static string PluralForm(string code, int n)
    {
        n = Math.Abs(n);
        switch (code)
        {
            case "ja" or "ko" or "zh-Hans": return "other";
            case "fr" or "pt-BR": return n is 0 or 1 ? "one" : "other";
            case "ru":
                int m10 = n % 10, m100 = n % 100;
                if (m10 == 1 && m100 != 11) return "one";
                if (m10 is >= 2 and <= 4 && m100 is < 12 or > 14) return "few";
                return "many";
            default: return n == 1 ? "one" : "other";
        }
    }

    // ── Shared helpers for computed keys ─────────────────────────────────────────

    public static string ActionTitle(DropAction a, int count = 1)
    {
        if (a.Section == Sections.Custom) return a.TitleFor(count);
        if (a.TitleForCount != null && count != 1)
        {
            // English comes from the action itself; turn its (last) number back into the {0} slot.
            var en = a.TitleFor(count);
            var digits = count.ToString(CultureInfo.InvariantCulture);
            var at = en.LastIndexOf(digits, StringComparison.Ordinal);
            if (at >= 0) en = string.Concat(en.AsSpan(0, at), "{0}", en.AsSpan(at + digits.Length));
            return F($"action.{a.Id}.many", en, count);
        }
        return T($"action.{a.Id}", a.Title);
    }

    public static string? ActionDetail(DropAction a) =>
        a.Detail is null || a.Section == Sections.Custom ? a.Detail
        : a.DetailArgs is { } args ? F($"action.{a.Id}.detail", a.Detail, args)
        : T($"action.{a.Id}.detail", a.Detail);

    public static string Section(string section) => T($"section.{section.ToLowerInvariant()}", section);

    public static string ParamLabel(ParamDef p) => T($"param.{p.Key}", p.Label);
    public static string ChoiceLabel(ParamDef p, string value) => T($"choice.{p.Key}.{value}", p.ChoiceLabel(value));
    public static string? ParamHint(ParamDef p) => p.Hint is null ? null : T($"param.{p.Key}.hint", p.Hint);

    internal static Dictionary<string, string>? LoadTable(string code)
    {
        var asm = typeof(Loc).Assembly;
        using var stream = asm.GetManifestResourceStream($"CtxDrop.Localization.{code}.json");
        if (stream is null) return null;
        try
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(stream, new JsonSerializerOptions
            {
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
            return dict is null ? null : new Dictionary<string, string>(dict, StringComparer.Ordinal);
        }
        catch (JsonException ex)
        {
            Log.Error($"Translation file {code}.json is invalid", ex);
            return null;
        }
    }
}
