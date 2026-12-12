using System.Text;

namespace CtxDrop.Tests;

public class LineFilterTests
{
    [Fact]
    public async Task Oversized_unterminated_line_is_refused_and_staged_output_is_cleaned()
    {
        using var d=new TestDir();var path=d.File("one.txt",new string('x',1024*1024+1));
        var result=await Run(path,d.Path,"x");Assert.Equal(JobStatus.Failed,result.Status);
        Assert.Contains("per line",result.Message);Assert.Empty(result.Outputs);Assert.Equal([path],Directory.GetFiles(d.Path));
        await Assert.ThrowsAsync<OperationCanceledException>(()=>TextStream.FilterLinesAsync(path,Path.Combine(d.Path,"unused"),"x",true,true,new CancellationToken(true)));
    }
    static Task<JobResult> Run(string input, string root, string find, string mode = "keep", bool matchCase = false) =>
        new JobRunner(1).RunAsync(ActionRegistry.Create(Make.Settings()).Single(a => a.Id == "text.filterlines"),
            [Make.Item(input, root)],
            new Dictionary<string, string> { ["find"] = find, ["filtermode"] = mode, ["matchcase"] = matchCase ? "true" : "false" },
            Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);

    [Theory]
    [InlineData("keep", false, "warn second\r\nWARN third\r\n")]
    [InlineData("keep", true, "warn second\r\n")]
    [InlineData("remove", false, "info first\r\ninfo fourth\r\n")]
    public async Task Filters_without_changing_input(string mode, bool matchCase, string expected)
    {
        using var d = new TestDir();
        const string original = "info first\r\nwarn second\r\nWARN third\r\ninfo fourth\r\n";
        var input = d.File("events.log", original);
        var result = await Run(input, d.Path, "warn", mode, matchCase);
        Assert.Equal(JobStatus.Done, result.Status);
        Assert.Equal("events_filtered.log", Path.GetFileName(result.Outputs.Single()));
        Assert.Equal(expected, File.ReadAllText(result.Outputs.Single()));
        Assert.Equal(original, File.ReadAllText(input));
    }

    [Fact]
    public async Task Does_not_treat_wildcards_or_other_punctuation_as_a_pattern()
    {
        using var d = new TestDir();
        var input = d.File("text.txt", "a+b\nab\naxb");
        var result = await Run(input, d.Path, "a+b");
        Assert.Equal(JobStatus.Done, result.Status);
        Assert.Equal("a+b", File.ReadAllText(result.Outputs.Single()));
    }

    [Fact]
    public async Task Skips_when_every_line_stays()
    {
        using var d = new TestDir();
        var input = d.File("text.txt", "red one\nred two\r\n");
        var before = File.ReadAllBytes(input);
        var result = await Run(input, d.Path, "red");
        Assert.Equal(JobStatus.Skipped, result.Status);
        Assert.Empty(result.Outputs);
        Assert.Equal(before, File.ReadAllBytes(input));
    }

    [Fact]
    public async Task Writes_utf16_with_the_original_byte_order_mark()
    {
        using var d = new TestDir();
        var input = Path.Combine(d.Path, "accent.txt");
        var encoding = new UnicodeEncoding(false, true);
        File.WriteAllText(input, "skip\nr\u00e9sum\u00e9\nkeep neither\n", encoding);
        var result = await Run(input, d.Path, "R\u00c9SUM\u00c9");
        Assert.Equal(JobStatus.Done, result.Status);
        var file = result.Outputs.Single();
        Assert.StartsWith("FFFE", Convert.ToHexString(File.ReadAllBytes(file)));
        Assert.Equal("r\u00e9sum\u00e9\n", File.ReadAllText(file));
    }

    [Fact]
    public async Task Streams_a_text_file_above_the_ordinary_text_cap()
    {
        using var d = new TestDir();
        var path = Path.Combine(d.Path, "big.txt");
        using (var writer = new StreamWriter(path, false, new UTF8Encoding(false)))
        {
            var line = new string('x', 8192) + "\n";
            for (int i = 0; i < 8300; i++) writer.Write(line);
            writer.Write("keep this last line\n");
        }
        Assert.True(new FileInfo(path).Length > TextOps.MaxFileBytes);
        var before = new FileInfo(path).Length;
        var result = await Run(path, d.Path, "keep this");
        Assert.Equal(JobStatus.Done, result.Status);
        Assert.Equal("keep this last line\n", File.ReadAllText(result.Outputs.Single()));
        Assert.Equal(before, new FileInfo(path).Length);
    }

    [Fact]
    public async Task Empty_search_is_a_safe_no_op()
    {
        using var d = new TestDir();
        var path = d.File("text.txt", "one line\n");
        var result = await Run(path, d.Path, "");
        Assert.Equal(JobStatus.Skipped, result.Status);
        Assert.Contains("Enter the text to find.", result.Message);
        Assert.Empty(result.Outputs);
        Assert.Equal(path, Directory.EnumerateFiles(d.Path).Single());
    }

    [Fact]
    public async Task Refuses_a_multiline_query_and_leaves_no_output()
    {
        using var d = new TestDir();
        var path = d.File("text.txt", "one line\n");
        var result = await Run(path, d.Path, "two\nlines");
        Assert.Equal(JobStatus.Failed, result.Status);
        Assert.Empty(result.Outputs);
        Assert.Equal(path, Directory.EnumerateFiles(d.Path).Single());
    }

    [Theory]
    [InlineData("keep", "absent", "No lines match.")]
    [InlineData("remove", "line", "This would remove every line.")]
    public async Task Refuses_to_save_an_empty_result(string mode, string needle, string message)
    {
        using var d = new TestDir();
        var path = d.File("text.txt", "one line\n");
        var result = await Run(path, d.Path, needle, mode);
        Assert.Equal(JobStatus.Skipped, result.Status);
        Assert.StartsWith(message, result.Message);
        Assert.Empty(result.Outputs);
        Assert.Equal("one line\n", File.ReadAllText(path));
    }

}
