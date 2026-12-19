using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using CtxDrop.UI;

namespace CtxDrop.Tests;

public sealed class AppearanceTransferTests
{
    static readonly AppearancePreferences Imported = new("amoled", "graphite", "#B22222", 74, "pt-BR");

    [Fact]
    public void Export_contains_exactly_the_five_allowlisted_fields_and_keeps_existing_files()
    {
        using var d = new TestDir();
        var config = d.File("profile.json", """
            { "theme":"amoled","tileTheme":"graphite","accent":"#B22222",
              "glassBackgroundOpacity":74,"language":"pt-BR",
              "outputFolder":"Q:\\fixture-private","dependencyPaths":{"test":"fixture-secret.exe"},
              "customActions":[{"name":"private fixture"}],"futureAuth":"mock-token" }
            """);
        var before = File.ReadAllBytes(config);
        string export = Path.Combine(d.Path, "share.json");
        AppearanceTransfer.ExportFile(export, SettingsStore.ReviewAppearance(config));
        byte[] file = File.ReadAllBytes(export);
        using var parsed = JsonDocument.Parse(file);
        Assert.Equal(AppearanceTransfer.Schema, parsed.RootElement.GetProperty("schema").GetString());
        Assert.Equal(2, parsed.RootElement.EnumerateObject().Count());
        Assert.Equal(AppearanceTransfer.FieldNames.Order(),
            parsed.RootElement.GetProperty("preferences").EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(Imported, AppearanceTransfer.ImportFile(export));
        Assert.DoesNotContain("fixture", Encoding.UTF8.GetString(file), StringComparison.Ordinal);
        Assert.DoesNotContain("token", Encoding.UTF8.GetString(file), StringComparison.Ordinal);
        Assert.Throws<IOException>(() => AppearanceTransfer.ExportFile(export, Imported));
        Assert.Equal(file, File.ReadAllBytes(export));
        Assert.Equal(before, File.ReadAllBytes(config));
        Assert.Equal(2, Directory.GetFiles(d.Path).Length);
    }

    [Fact]
    public void Review_defaults_to_cancel_and_neither_review_nor_opening_creates_a_profile()
    {
        using var d = new TestDir();
        string profile = Path.Combine(d.Path, "not-created", "config.json");
        var before = SettingsStore.ReviewAppearance(profile);
        var review = SettingsForm.MakeAppearanceImportReview(before, Imported);
        Assert.Same(review.Cancel, review.Page.DefaultButton);
        Assert.True(review.Page.AllowCancel);
        Assert.Contains("glass", review.Page.Text);
        Assert.Contains("amoled", review.Page.Text);
        Assert.Contains("#B22222", review.Page.Text);
        Assert.Contains("pt-BR", review.Page.Text);
        Assert.NotSame(review.Apply, review.Page.DefaultButton);
        Assert.Empty(Directory.GetFileSystemEntries(d.Path));
    }

    [Fact]
    public void Apply_merges_only_reviewed_preferences_and_preserves_other_json_values()
    {
        using var d = new TestDir();
        const string original = """
            {
              "theme": "glass", "tileTheme": "system", "accent": "", "glassBackgroundOpacity": 80, "language": "auto",
              "outputFolder": "Q:\\fixture", "maxParallelJobs": 99, "hotkey": "off",
              "watchRules": [{"folder":"fixture-folder","actionId":"fixture-action"}],
              "dependencyPaths": {"poppler": "Q:\\fixture\\bin"},
              "customActions": [{"name":"fixture action","exe":"fixture.exe"}],
              "dropTarget": {"x":104,"y":-12,"locked":true,"futureFlag":true},
              "lastParams": {"fixture":{"sample":"do not transfer"}},
              "authFuture": {"token":"synthetic-token","array":[null,{"amount":0.0100}]}
            }
            """;
        var path = d.File("config.json", original);
        var before = SettingsStore.ReviewAppearance(path);
        Assert.Equal(original, File.ReadAllText(path));
        var concurrent = original.Replace("Q:\\\\fixture\\\\bin", "Q:\\\\newer\\\\bin", StringComparison.Ordinal);
        Assert.NotEqual(original, concurrent);
        File.WriteAllText(path, concurrent);
        Assert.True(SettingsStore.ApplyReviewedAppearance(before, Imported, path));
        Assert.Equal(Imported, SettingsStore.ReviewAppearance(path));
        using var baseline = JsonDocument.Parse(concurrent);
        using var updated = JsonDocument.Parse(File.ReadAllBytes(path));
        foreach (var old in baseline.RootElement.EnumerateObject().Where(p => !AppearanceTransfer.FieldNames.Contains(p.Name)))
            Assert.True(JsonElement.DeepEquals(old.Value, updated.RootElement.GetProperty(old.Name)), old.Name);
        Assert.Equal(baseline.RootElement.EnumerateObject().Count(), updated.RootElement.EnumerateObject().Count());
        byte[] committed = File.ReadAllBytes(path);
        Assert.False(SettingsStore.ApplyReviewedAppearance(Imported, Imported, path));
        Assert.Equal(committed, File.ReadAllBytes(path));
        Assert.Single(Directory.GetFiles(d.Path));
    }

    [Fact]
    public void Changed_appearance_or_broken_profile_never_overwrites_current_settings()
    {
        using var d = new TestDir();
        var path = d.File("config.json", """{"theme":"glass"}""");
        var snapshot = SettingsStore.ReviewAppearance(path);
        File.WriteAllText(path, """{"theme":"contrast","known":"latest"}""");
        byte[] changed = File.ReadAllBytes(path);
        Assert.Throws<InvalidDataException>(() => SettingsStore.ApplyReviewedAppearance(snapshot, Imported, path));
        Assert.Equal(changed, File.ReadAllBytes(path));
        File.WriteAllText(path, """{"theme":"glass","theme":"flat"}""");
        changed = File.ReadAllBytes(path);
        Assert.Throws<InvalidDataException>(() => SettingsStore.ApplyReviewedAppearance(snapshot, Imported, path));
        Assert.Equal(changed, File.ReadAllBytes(path));
        Assert.Single(Directory.GetFiles(d.Path));
    }

    [Theory]
    [InlineData("\"schema\":", "\"unexpected\":")]
    [InlineData("ctxdrop.appearance/1", "ctxdrop.appearance/2")]
    [InlineData("\"theme\":", "\"theme\":\"system\",\"theme\":")]
    [InlineData("\"schema\":", "\"schema\":\"duplicate\",\"schema\":")]
    [InlineData("\"theme\":", "\"outputFolder\":")]
    [InlineData("\"tileTheme\":", "\"customActions\":")]
    [InlineData("\"accent\":", "\"dependencyPaths\":")]
    [InlineData("\"language\":", "\"apiToken\":")]
    [InlineData("amoled", "invented-theme")]
    [InlineData("graphite", "not-a-theme")]
    [InlineData("#B22222", "#00000000")]
    [InlineData("pt-BR", "pt-PT")]
    [InlineData("74", "74.0")]
    [InlineData("74", "120")]
    [InlineData("74", "\"74\"")]
    public void Rejects_unknown_duplicate_or_invalid_transfer_fields(string old, string replacement)
    {
        var text = Encoding.UTF8.GetString(AppearanceTransfer.Encode(Imported)).Replace(old, replacement, StringComparison.Ordinal);
        Assert.Throws<InvalidDataException>(() => AppearanceTransfer.Decode(Encoding.UTF8.GetBytes(text)));
    }

    [Fact]
    public void Import_reads_no_more_than_the_limit_and_accepts_utf8_bom()
    {
        using var d = new TestDir();
        string oversized = d.File("oversize.json", new byte[AppearanceTransfer.MaxTransferBytes + 1]);
        Assert.Throws<InvalidDataException>(() => AppearanceTransfer.ImportFile(oversized));
        byte[] withBom = [0xef, 0xbb, 0xbf, .. AppearanceTransfer.Encode(Imported)];
        Assert.Equal(Imported, AppearanceTransfer.Decode(withBom));
        Assert.Throws<InvalidDataException>(() => AppearanceTransfer.Decode(new byte[] { 123, 0xff, 125 }));
        Assert.Single(Directory.GetFiles(d.Path));
    }

    [Fact]
    public void Import_does_not_open_network_paths_or_non_json_files()
    {
        Assert.Throws<InvalidDataException>(() => AppearanceTransfer.ImportFile(@"\\example.invalid\mock\profile.json"));
        using var d = new TestDir();
        var path = d.File("config.txt", "synthetic");
        Assert.Throws<InvalidDataException>(() => AppearanceTransfer.ImportFile(path));
        Assert.Single(Directory.GetFiles(d.Path));
    }
}
