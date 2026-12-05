using System.Text.Json.Nodes;

namespace CtxDrop.Tests;

/// <summary>Text actions read the whole file into memory, so they refuse oversized files up front with a clear message.</summary>
public class TextLimitTests
{
    static string Big(TestDir d, string name)
    {
        var path = Path.Combine(d.Path, name);
        using (var fs = new FileStream(path, FileMode.CreateNew)) fs.SetLength(TextOps.MaxFileBytes + 1);
        return path;
    }

    [Theory]
    [InlineData("text.lf", "big.txt")]
    [InlineData("text.utf8", "big.txt")]
    [InlineData("text.stats", "big.txt")]
    [InlineData("text.lines", "big.txt")]
    [InlineData("text.json.pretty", "big.json")]
    [InlineData("file.encode", "big.txt")]
    public async Task Oversized_files_are_refused(string action, string name)
    {
        using var d = new TestDir();
        var path = Big(d, name);
        JsonObject json = await Automation.RunAsync(new Automation.RunRequest(action, [path], new Dictionary<string, string>(), null),
            new Settings(), null, CancellationToken.None);
        var res = json["results"]![0]!;
        Assert.Equal("failed", (string?)res["status"]);
        Assert.Equal($"{name} is too large for this action (64 MB; the limit is 64 MB).", (string?)res["message"]);
        Assert.Single(Directory.GetFiles(d.Path)); // nothing written
    }

    [Fact]
    public async Task Small_files_are_read()
    {
        using var d = new TestDir();
        var path = d.File("ok.txt", "a\nb\n");
        Assert.Equal(4, (await TextOps.ReadFileAsync(path, CancellationToken.None)).Length);
    }
}
