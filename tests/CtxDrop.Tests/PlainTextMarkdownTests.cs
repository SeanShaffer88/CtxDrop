using System.Text;

namespace CtxDrop.Tests;

public sealed class PlainTextMarkdownTests
{
    const string ActionId = "text.txt.md";

    static Task<System.Text.Json.Nodes.JsonObject> Run(string path) =>
        Automation.RunAsync(new(ActionId, [path], new Dictionary<string, string>(), null),
            new Settings(), null, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Bom_marked_utf16_preserves_unicode(bool bigEndian)
    {
        using var dir = new TestDir();
        var encoding = new UnicodeEncoding(bigEndian, true, true);
        byte[] source = [.. encoding.GetPreamble(), .. encoding.GetBytes("Café 猫\r\n🧪\rtext\u2028continues")];
        var path = dir.File("unicode.txt", source);
        var result = await Run(path);
        Assert.True(result["ok"]!.GetValue<bool>());
        string output = Assert.Single(result["outputs"]!.AsArray())!.GetValue<string>();
        var fence = new string((char)96, 3);
        Assert.Equal($"{fence}\nCafé 猫\n🧪\ntext\u2028continues\n{fence}\n", await File.ReadAllTextAsync(output));
        Assert.Equal(source, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task Empty_text_makes_a_valid_empty_fenced_block()
    {
        using var dir = new TestDir();
        var result = await Run(dir.File("empty.txt", []));
        Assert.True(result["ok"]!.GetValue<bool>());
        var output = Assert.Single(result["outputs"]!.AsArray())!.GetValue<string>();
        var fence = new string((char)96, 3);
        Assert.Equal($"{fence}\n{fence}\n", await File.ReadAllTextAsync(output));
    }

    [Theory]
    [InlineData(new byte[] { 0x41, 0, 0x02, 0x42 })]
    [InlineData(new byte[] { 0x41, 0xc3, 0x28 })]
    [InlineData(new byte[] { 0xff, 0xfe, 0x3d, 0xd8 })]
    public async Task Invalid_text_with_no_known_signature_saves_nothing(byte[] bytes)
    {
        using var dir = new TestDir();
        var path = dir.File("odd.txt", bytes);
        var result = await Run(path);
        Assert.False(result["ok"]!.GetValue<bool>());
        Assert.Empty(result["outputs"]!.AsArray());
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        Assert.False(File.Exists(Path.Combine(dir.Path, "odd.md")));
    }

    [Fact]
    public void Size_limit_and_extension_gate_apply_before_conversion()
    {
        var action = ActionRegistry.Create(new Settings()).Single(a => a.Id == ActionId);
        InputItem Item(string name, long size) => new()
            {Path = Path.Combine(Path.GetTempPath(), name), BaseDir = Path.GetTempPath(), Kind = FileKind.Text, Size = size};
        Assert.True(action.Accepts(Item("at.TXT", 4 * 1024 * 1024)));
        Assert.False(action.Accepts(Item("above.txt", 4L * 1024 * 1024 + 1)));
        Assert.False(action.Accepts(Item("note.md", 3)));
    }

    [Fact]
    public void Closing_fences_and_markup_stay_literal()
    {
        var ticks = new string((char)96, 3);
        string source = $"# heading\n  {ticks}  \n~~~\n<script>x</script>\n![image](file:///example.png)";
        var expected = new string((char)96, 4);
        Assert.Equal(expected + "\n" + source + "\n" + expected + "\n", Handlers.LiteralMarkdown(source, CancellationToken.None));
    }
}
