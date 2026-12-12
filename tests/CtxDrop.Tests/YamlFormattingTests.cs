using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace CtxDrop.Tests;

public class YamlFormattingTests
{
    static string[] Values(string text)
    {
        var parser = new Parser(new StringReader(text));
        var values = new List<string>();
        while (parser.MoveNext()) if (parser.Current is Scalar scalar) values.Add(scalar.Value);
        return [.. values];
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Formatting_keeps_values_and_quoted_scalar_types(bool compact)
    {
        const string yaml = "name: '001'\nitems: [true, 2, 'a: b']\ntext: |\n  first\n  second\n";
        string formatted = YamlFormatting.Format(yaml, compact);
        Assert.Equal(Values(yaml), Values(formatted));
        Assert.Contains("001", formatted);
        if (compact) Assert.StartsWith("{", formatted);
        else Assert.StartsWith("name:", formatted);
    }

    [Theory]
    [InlineData("a: &a [x]\nb: *a")]
    [InlineData("a: !private foo")]
    public void Unsupported_graphs_and_custom_tags_fail_explicitly(string yaml) =>
        Assert.Throws<ToolException>(() => YamlFormatting.Format(yaml, true));

    [Fact]
    public void Cancellation_is_observed() =>
        Assert.Throws<OperationCanceledException>(() => YamlFormatting.Format("a: 1", true, new CancellationToken(true)));
}
