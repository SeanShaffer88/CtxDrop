namespace CtxDrop.Tests;

public class TextUtilityActionTests
{
    [Theory]
    [InlineData("text.lines.length", "x.txt", "long\nx\nbb\n", "x\nbb\nlong\n", "")]
    [InlineData("text.lines.filter", "x.txt", "good\nerror\n", "error\n", "find=error;result=keep")]
    [InlineData("text.format", "x.txt", " a   b \n", "a b\n", "")]
    [InlineData("text.regex.replace", "x.txt", "a1 b2", "aX bX", "find=\\d;replace=X")]
    [InlineData("text.stripmarkdown", "x.md", "# Heading\n", "Heading\n", "")]
    [InlineData("text.xml.min", "x.xml", "<a>\n  <b>x</b>\n</a>", "<a><b>x</b></a>", "")]
    [InlineData("text.table.markdown", "x.csv", "name,value\nA,1\n", "| name | value |\n| --- | --- |\n| A | 1 |\n", "")]
    public async Task Catalog_actions_commit_new_files_and_preserve_inputs(string id, string name, string text, string expected, string values)
    {
        using var dir = new TestDir();
        var path = dir.File(name, text);
        var action = ActionRegistry.Create(Make.Settings()).Single(a => a.Id == id);
        var parameters = action.Params.ToDictionary(p => p.Key, p => p.Default);
        foreach (var pair in values.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2); parameters[parts[0]] = parts[1];
        }
        var result = await new JobRunner(1).RunAsync(action, [Make.Item(path, dir.Path)], parameters,
            Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);
        Assert.Equal(JobStatus.Done, result.Status);
        Assert.Equal(expected, File.ReadAllText(Assert.Single(result.Outputs)));
        Assert.Equal(text, File.ReadAllText(path));
    }

    [Fact]
    public async Task Invalid_regex_fails_without_output_or_input_changes()
    {
        using var dir = new TestDir();
        var path = dir.File("x.txt", "original");
        var action = ActionRegistry.Create(Make.Settings()).Single(a => a.Id == "text.regex.replace");
        var result = await new JobRunner(1).RunAsync(action, [Make.Item(path, dir.Path)],
            new Dictionary<string, string> { ["find"] = "[", ["replace"] = "x" },
            Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);
        Assert.Equal(JobStatus.Failed, result.Status);
        Assert.Empty(result.Outputs);
        Assert.Equal("original", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(dir.Path));
    }
}
