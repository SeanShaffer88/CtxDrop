using CtxDrop.Core;

namespace CtxDrop.Tests;

public class SkipExistingOutputTests
{
    static Automation.RunRequest Request(string action, params string[] paths) =>
        new(action, paths, new Dictionary<string, string>(), null) { SkipExisting = true };

    [Theory]
    [InlineData("md", false)]
    [InlineData("rtf", true)]
    [InlineData("docx", false)]
    [InlineData("html", true)]
    [InlineData("pdf", false)]
    public async Task Occupied_path_skips_without_work_and_agrees_with_plan(string extension, bool directory)
    {
        using var dir = new TestDir();
        // Invalid bytes prove an existing output bypasses actual text conversion.
        string source = dir.File("sample.txt", [0xFF, 0xFE, 0x41]);
        string occupied = Path.Combine(dir.Path, $"sample.{extension}");
        if (directory) Directory.CreateDirectory(occupied);
        else File.WriteAllText(occupied, "existing");
        var request = Request("text.txt." + extension, source);
        var plan = Automation.Plan(request, Make.Settings(), default);
        Assert.Equal("skip_existing", (string?)plan["collision_policy"]);
        var candidate = Assert.Single(plan["groups"]!.AsArray())!;
        Assert.Equal("would_skip_existing", (string?)candidate["estimate"]);
        Assert.Null(candidate["example_output"]);
        Assert.Equal(occupied, (string?)candidate["likely_collision"]);
        var result = await Automation.RunAsync(request, Make.Settings(), null, default);
        Assert.True((bool?)result["ok"]);
        Assert.Equal("skipped", (string?)Assert.Single(result["results"]!.AsArray())!["status"]);
        Assert.Empty(result["outputs"]!.AsArray());
        Assert.Equal(2, Directory.GetFileSystemEntries(dir.Path).Length);
        if (directory) Assert.Empty(Directory.GetFileSystemEntries(occupied));
        else Assert.Equal("existing", File.ReadAllText(occupied));
        Assert.Equal(new byte[] { 0xFF, 0xFE, 0x41 }, File.ReadAllBytes(source));
    }

    [Fact]
    public async Task Shared_destination_works_in_order_and_plan_does_not_create_directory()
    {
        using var dir = new TestDir();
        var firstDir = Directory.CreateDirectory(Path.Combine(dir.Path, "a"));
        var secondDir = Directory.CreateDirectory(Path.Combine(dir.Path, "b"));
        string first = Path.Combine(firstDir.FullName, "same.txt"), second = Path.Combine(secondDir.FullName, "same.txt");
        File.WriteAllText(first, "first marker");
        File.WriteAllText(second, "second marker");
        string output = Path.Combine(dir.Path, "out");
        var request = Request("text.txt.html", first, second) with { OutputDir = output };
        var plan = Automation.Plan(request, Make.Settings(), default);
        Assert.False(Directory.Exists(output));
        Assert.Equal(Path.Combine(output, "same.html"), (string?)plan["groups"]![0]!["example_output"]);
        Assert.Equal("would_skip_existing", (string?)plan["groups"]![1]!["estimate"]);
        var result = await Automation.RunAsync(request, Make.Settings(), null, default);
        Assert.True((bool?)result["ok"]);
        Assert.Equal("done", (string?)result["results"]![0]!["status"]);
        Assert.Equal("skipped", (string?)result["results"]![1]!["status"]);
        Assert.Contains("first marker", File.ReadAllText(Assert.Single(Directory.GetFiles(output))));
        Assert.Equal("second marker", File.ReadAllText(second));
    }

    [Fact]
    public async Task Combined_manifest_reports_only_the_committed_output_not_the_skipped_row()
    {
        using var dir = new TestDir();
        string occupied = dir.File("existing.html", "keep existing");
        string first = dir.File("existing.txt", "not executed");
        string second = dir.File("new.txt", "converted memento");
        var request = Request("text.txt.html", first, second) with { IncludeOutputManifest = true };
        var result = await Automation.RunAsync(request, Make.Settings(), null, default);
        Assert.True((bool?)result["ok"]);
        Assert.Equal("skipped", (string?)result["results"]![0]!["status"]);
        Assert.Equal("done", (string?)result["results"]![1]!["status"]);
        var entry = Assert.Single(result["output_manifest"]!["entries"]!.AsArray())!;
        Assert.Equal(1, (int?)entry["result_index"]);
        Assert.Equal("measured", (string?)entry["status"]);
        byte[] final = File.ReadAllBytes(Path.Combine(dir.Path, "new.html"));
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(final)).ToLowerInvariant(),
            (string?)entry["sha256"]);
        Assert.Equal("keep existing", File.ReadAllText(occupied));
        Assert.Equal("not executed", File.ReadAllText(first));
        Assert.Equal("converted memento", File.ReadAllText(second));
    }

    [Fact]
    public void Late_collision_preserves_winner_and_discards_partial()
    {
        using var dir = new TestDir();
        var planner = new OutputPlanner(Make.Settings(), allowFallback: false) { SkipExisting = true };
        var target = planner.Reserve(dir.Path, "one", ".html");
        try
        {
            Assert.Throws<ExistingOutputException>(() => planner.Reserve(dir.Path, "one", ".html"));
            File.WriteAllText(target.TempPath, "our staged output");
            File.WriteAllText(target.FinalPath, "winner");
            Assert.Throws<ExistingOutputException>(() => OutputPlanner.Commit(target));
            Assert.False(target.Committed);
            Assert.Equal("winner", File.ReadAllText(target.FinalPath));
        }
        finally { OutputPlanner.Discard(target); OutputPlanner.Release(target); }
        Assert.False(File.Exists(target.TempPath));
        Assert.False(OutputPlanner.IsReserved(target.FinalPath));
        Assert.Single(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public async Task Unqualified_action_rejects_option_before_creating_output_dir()
    {
        using var dir = new TestDir();
        string source = dir.File("source.csv", "a,b"u8.ToArray());
        var request = Request("text.csv.xlsx", source) with { OutputDir = Path.Combine(dir.Path, "never-create") };
        Assert.Equal("skip_existing_unsupported", Assert.Throws<AutomationException>(() => Automation.Plan(request, Make.Settings(), default)).Code);
        var e = await Assert.ThrowsAsync<AutomationException>(() => Automation.RunAsync(request, Make.Settings(), null, default));
        Assert.Equal("skip_existing_unsupported", e.Code);
        Assert.False(Directory.Exists(request.OutputDir));
    }
}
