using System.Text.Json.Nodes;

namespace CtxDrop.Tests;

public sealed class SensitiveSelectionNoticeTests
{
    [Theory]
    [InlineData("sample-private.PEM", true)]
    [InlineData("certificate.pfx", true)]
    [InlineData("transfer.kdbx", true)]
    [InlineData("id_ed25519", true)]
    [InlineData("id_ed25519.pub", false)]
    [InlineData("passwords.txt", true)]
    [InlineData("password-reset-instructions.txt", false)]
    [InlineData("credentials.json", true)]
    [InlineData("appsettings.json", true)]
    [InlineData(".env", true)]
    [InlineData(".env.local", true)]
    [InlineData(".env.local.Example", false)]
    [InlineData(".npmrc", true)]
    [InlineData("annual-notes.txt", false)]
    public void Metadata_only_hint_classifies_names_without_requiring_the_file(string name, bool expected)
    {
        using var dir = new TestDir();
        var missing = Path.Combine(dir.Path, name);
        Assert.False(File.Exists(missing));
        Assert.Equal(expected, SensitiveSelectionNotice.Applies([new InputItem { Path = missing, BaseDir = dir.Path, CloudOnly = true }]));
        Assert.False(SensitiveSelectionNotice.Applies([new InputItem { Path = missing, BaseDir = dir.Path, Root = dir.Path }]));
    }

    [Fact]
    public async Task Plan_and_plain_CLI_warn_privately_without_running_or_creating_outputs()
    {
        using var dir = new TestDir();
        string candidate = dir.File("passwords.txt", "synthetic-value-do-not-emit");
        string output = Path.Combine(dir.Path, "not-created");
        var s = Make.Settings();
        var plan = Automation.Plan(new("text.txt.html", [candidate], new Dictionary<string, string>(), output), s, CancellationToken.None);
        Assert.True((bool?)plan["ok"]);
        Assert.True((bool?)plan["dry_run"]);
        Assert.Equal(1, (int?)plan["accepted_count"]);
        string notice = Assert.IsAssignableFrom<JsonValue>(plan["privacy_notice"]).GetValue<string>();
        Assert.Equal(SensitiveSelectionNotice.Message, notice);
        Assert.DoesNotContain(candidate, notice);
        Assert.DoesNotContain("passwords.txt", notice);
        Assert.DoesNotContain("synthetic-value-do-not-emit", plan.ToJsonString());

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        Assert.Equal(0, await Cli.RunAsync(["plan", "text.txt.html", "--out-dir", output, candidate], stdout, stderr, () => (s, null)));
        Assert.Contains(notice, stdout.ToString().Split(Environment.NewLine));
        Assert.DoesNotContain("synthetic-value-do-not-emit", stdout.ToString() + stderr);
        Assert.False(Directory.Exists(output));

        // The same file is not explicitly selected when discovered inside a dropped folder.
        var folder = Automation.Plan(new("file.hash", [dir.Path], new Dictionary<string, string>(), null), s, CancellationToken.None);
        Assert.Null(folder["privacy_notice"]);
        var mixed = Automation.Plan(new("file.hash", [dir.Path, candidate], new Dictionary<string, string>(), null), s, CancellationToken.None);
        Assert.Equal(notice, (string?)mixed["privacy_notice"]);
        Assert.Equal(candidate, Assert.Single(Directory.EnumerateFileSystemEntries(dir.Path)));
    }
}
