using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

public partial class LocalizationTests
{
    static string SourceDir
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CtxDrop.slnx"))) dir = dir.Parent;
            return Path.Combine(dir!.FullName, "src", "CtxDrop");
        }
    }

    [GeneratedRegex("""Loc\.[TF]\(\s*"([^"]+)",\s*"((?:[^"\\]|\\.)*)"(?:\)\.TrimEnd\('…'\))?""")]
    private static partial Regex LookupCall();

    [GeneratedRegex("""Loc\.N\(\s*"([^"]+)",[^,]+,\s*"((?:[^"\\]|\\.)*)",\s*"((?:[^"\\]|\\.)*)"\)""")]
    private static partial Regex PluralCall();

    [GeneratedRegex(@"\{(\d+)[^}]*\}")]
    private static partial Regex Placeholder();

    /// <summary>Every simple key with its English text, and every plural key (needs .one/.other etc.).</summary>
    public static (Dictionary<string, string> Simple, Dictionary<string, string> Plural) EnglishKeys()
    {
        var simple = new Dictionary<string, string>(StringComparer.Ordinal);
        var plural = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(SourceDir, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")) continue;
            var text = string.Join('\n', File.ReadAllLines(file).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
            foreach (Match m in LookupCall().Matches(text)) simple[m.Groups[1].Value] = Unescape(m.Groups[2].Value);
            foreach (Match m in PluralCall().Matches(text)) plural[m.Groups[1].Value] = Unescape(m.Groups[3].Value);
        }

        foreach (var label in ActionMenuTree.Labels) simple[label.Key] = label.Value;
        foreach (var a in ActionRegistry.Create(new Settings()))
        {
            simple[$"action.{a.Id}"] = a.Title;
            if (a.Detail != null) simple[$"action.{a.Id}.detail"] = a.Detail;
            if (a.TitleForCount != null)
            {
                var en = a.TitleFor(7);
                int at = en.LastIndexOf('7');
                simple[$"action.{a.Id}.many"] = en[..at] + "{0}" + en[(at + 1)..];
            }
            foreach (var p in a.Params)
            {
                simple[$"param.{p.Key}"] = p.Label;
                if (p.Hint != null) simple[$"param.{p.Key}.hint"] = p.Hint;
                if (p.ChoiceLabels != null)
                    foreach (var v in p.Choices!) simple[$"choice.{p.Key}.{v}"] = p.ChoiceLabel(v);
            }
        }
        foreach (var s in new[] { Sections.Video, Sections.Image, Sections.Audio, Sections.Archive, Sections.Text, Sections.Document, Sections.Custom, Sections.File })
            simple[$"section.{s.ToLowerInvariant()}"] = s;
        foreach (var (id, english) in CtxDrop.UI.Theme.Names) simple[$"theme.{id}"] = english; // looked up as "theme." + id
        foreach (var (id, english) in DropBoxStyle.Names) simple[$"style.{id}"] = english; // looked up as "style." + id
        return (simple, plural);
    }

    static string Unescape(string s) => Regex.Unescape(s);

    static Dictionary<string, string> LoadFile(string code)
    {
        var path = Path.Combine(SourceDir, "Localization", code + ".json");
        Assert.True(File.Exists(path), $"missing {path}");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
    }

    public static IEnumerable<object[]> Translated() =>
        Loc.Languages.Where(l => l.Code != "en").Select(l => new object[] { l.Code });

    static string[] FormsFor(string code) => code switch
    {
        "ja" or "ko" or "zh-Hans" => ["other"],
        "ru" => ["one", "few", "many"],
        _ => ["one", "other"],
    };

    [Theory, MemberData(nameof(Translated))]
    public void Language_file_covers_every_key_with_matching_placeholders(string code)
    {
        var (simple, plural) = EnglishKeys();
        var table = LoadFile(code);
        var expected = new HashSet<string>(simple.Keys, StringComparer.Ordinal);
        foreach (var k in plural.Keys) foreach (var f in FormsFor(code)) expected.Add($"{k}.{f}");

        var missing = expected.Where(k => !table.ContainsKey(k) || string.IsNullOrWhiteSpace(table[k])).OrderBy(k => k).ToList();
        var extra = table.Keys.Where(k => !expected.Contains(k)).OrderBy(k => k).ToList();
        Assert.True(missing.Count == 0, $"{code}: missing {string.Join(", ", missing)}");
        Assert.True(extra.Count == 0, $"{code}: unknown keys {string.Join(", ", extra)}");

        foreach (var (key, en) in simple)
            Assert.True(Holes(en).SetEquals(Holes(table[key])), $"{code}:{key} placeholders differ: \"{table[key]}\"");
        foreach (var key in plural.Keys)
            foreach (var f in FormsFor(code))
                Assert.True(Holes(table[$"{key}.{f}"]).SetEquals(["0"]) || f == "one" && Holes(table[$"{key}.{f}"]).Count == 0,
                    $"{code}:{key}.{f} must contain {{0}}");
    }

    HashSet<string> Holes(string s) => [.. Placeholder().Matches(s).Select(m => m.Groups[1].Value)];

    [Fact]
    public void Every_language_resource_is_embedded_and_loads()
    {
        foreach (var l in Loc.Languages.Where(l => l.Code != "en"))
            Assert.NotNull(Loc.LoadTable(l.Code));
    }

    [Theory]
    [InlineData("auto", "de-DE", "de")]
    [InlineData(null, "pt-PT", "pt-BR")]
    [InlineData("auto", "zh-TW", "zh-Hans")]
    [InlineData("auto", "nl-NL", "en")]
    [InlineData("ES", "en-US", "es")]
    [InlineData("ja-JP", "en-US", "ja")]
    [InlineData("klingon", "fr-FR", "en")]
    public void Resolves_settings_and_windows_language(string? setting, string ui, string expected) =>
        Assert.Equal(expected, Loc.Resolve(setting, new CultureInfo(ui)));

    [Theory]
    [InlineData("ru", 1, "one")]
    [InlineData("ru", 3, "few")]
    [InlineData("ru", 12, "many")]
    [InlineData("ru", 21, "one")]
    [InlineData("ru", 25, "many")]
    [InlineData("fr", 0, "one")]
    [InlineData("en", 0, "other")]
    [InlineData("ja", 1, "other")]
    public void Plural_rules(string code, int n, string form) => Assert.Equal(form, Loc.PluralForm(code, n));

    [Fact]
    public void Lookup_falls_back_to_english_and_formats()
    {
        try
        {
            Loc.Apply("de");
            Assert.Equal("Fallback {x}", Loc.T("no.such.key", "Fallback {x}"));
            Assert.NotEqual("Exit", Loc.T("target.exit", "Exit"));
            Assert.Contains("3", Loc.N("count.files", 3, "{0} file", "{0} files"));
        }
        finally { Loc.Apply("en"); }
    }

    /// <summary>Set CTXDROP_DUMP_KEYS=path to write the English table (for translators).</summary>
    [Fact]
    public void Dump_english_keys_when_asked()
    {
        var target = Environment.GetEnvironmentVariable("CTXDROP_DUMP_KEYS");
        if (string.IsNullOrEmpty(target)) return;
        var (simple, plural) = EnglishKeys();
        var all = simple.OrderBy(k => k.Key).ToDictionary(k => k.Key, k => k.Value);
        foreach (var (k, v) in plural) all[$"{k}.other"] = v;
        File.WriteAllText(target, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }
}
