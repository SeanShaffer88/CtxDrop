using System.Text.RegularExpressions;
using Xunit;

namespace CtxDrop.Tests;

/// <summary>
/// The text people see follows ASD-STE100 Simplified Technical English. These checks catch the
/// most common slips: contractions ("can't", "isn't", "it's") in the English UI text and in the
/// error messages that CtxDrop throws.
/// </summary>
public partial class PlainEnglishTests
{
    [GeneratedRegex(@"\b\w+n't\b|\b(?:it|that|there|what|you|we|let)'(?:s|re|ll|ve|d)\b|\bI'm\b", RegexOptions.IgnoreCase)]
    private static partial Regex Contraction();

    [GeneratedRegex("""new (?:ToolException|AutomationException)\([^;]*;""", RegexOptions.Singleline)]
    private static partial Regex ThrowSite();

    [Fact]
    public void English_ui_text_has_no_contractions()
    {
        var (simple, plural) = LocalizationTests.EnglishKeys();
        var bad = simple.Concat(plural)
            .Where(kv => Contraction().IsMatch(kv.Value))
            .Select(kv => $"{kv.Key}: {kv.Value}")
            .ToList();
        Assert.True(bad.Count == 0, "Contractions in UI text:\n" + string.Join("\n", bad));
    }

    [Fact]
    public void Error_messages_have_no_contractions()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CtxDrop.slnx"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var src = Path.Combine(dir.FullName, "src");
        var bad = new List<string>();
        int sites = 0;
        foreach (var file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")) continue;
            foreach (Match m in ThrowSite().Matches(File.ReadAllText(file)))
            {
                sites++;
                if (Contraction().IsMatch(m.Value))
                    bad.Add($"{Path.GetFileName(file)}: {m.Value.Split('\n')[0].Trim()}");
            }
        }
        Assert.True(sites > 50, $"found only {sites} throw sites; the scan no longer sees the error messages");
        Assert.True(bad.Count == 0, "Contractions in error messages:\n" + string.Join("\n", bad));
    }
}
