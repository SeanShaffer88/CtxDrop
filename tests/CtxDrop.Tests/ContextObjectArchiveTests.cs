using System.Formats.Tar;
using System.IO.Compression;
using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

/// <summary>Archive listings through SharpCompress. The 7z and compressed TAR fixtures were made with 7-Zip 24 and Windows tar.</summary>
public class ContextObjectArchiveTests
{
    const string Small7z = "N3q8ryccAATQFeylfwAAAAAAAAAhAAAAAAAAAOY16kMBAAcjIEFoZWxsbwAAAIEzB64PzpwGxQkqrtOqhSYoExi7AyVmscb1btFXTPctHjP1koj6dFixHcjGgWBelSfDxESxVbwFahMFy/r1X1Uaw/eRUxoJZjwMSDdTP4F70ZAx39t75NEGfxYTWFGfGOmlFbOpTQd2OqXc4YDk8rG5FwYMAQlzAAcLAQABIwMBAQVdABAAAAyAkgoBYM0mDgAA";
    const string Locked7z = "N3q8ryccAAQvaQHXkAAAAAAAAAAvAAAAAAAAACZTRxW+FHOzosWgKq7CYChxBvZWmGuUDyIdIQgXOliwKkGEEwbbx1LGbK1ZcXS92/YvY1pTGLqAaBdMlmAHKhNgFc1+wiS3p09hI9IUQNIuqJSnte5rnh6pyI2HK7CTRwJhsvP+WKoGMSGE1buVLgZG8fM6q1Zm5xOOr6GCvh5Poz/AtdqdsApsrgF9FEPyHjkLj0oXBhABCYCAAAcLAQABJAbxBwESUw/5MrpFkMtgWp8yL1QFqMc/DHIKAfGcuTQAAA==";   // password "secret", file names encrypted too
    const string SmallTarBz2 = "QlpoOTFBWSZTWYZ8ygAAAKDfkNGASAH/hCAAAYhuRp5ABAAASCAAkg2pT9UTyg0NNAaaDE9QRSkybKGQYgYjQEnTts1b4m/vOFCTQiAAvru0ZA1Ik1bBwJUDSXvHDbTd9y8eyxtIVrYFYe7CGWWdTrc7RqqEoZeOB343F7lOzUSFYQpiZKtusb3E4RhxxPKz506vDNz0yyqhay3RfinsnQukC/i7kinChIQz5lAA";
    const string SmallTarXz = "/Td6WFoAAATm1rRGAgAhARYAAAB0L+Wj4A3/AIddADkZSEhq/qOiHcp9YHj6DG5S0I5jxi01vjNH0mN7GxCHscKwDTFVpRP6oaT6yEj1bgQhDEKOpZ2qbrADKWQ3pwFB+f7TTWhH/SqJ11+wtymXNIy5AM+YL9dBXyry23g5PLvOcy8wQy8+jn7L5+JAbDpHTgRAa7a0uDDIoyErsHBbflIkzS75wAAAiMnEdXhrEBIAAaMBgBwAAAJy2JmxxGf7AgAAAAAEWVo=";

    static async Task<ContextObject> Run(string path)
    {
        var i = new InputItem { Path = path, BaseDir = Path.GetDirectoryName(path)!, Size = new FileInfo(path).Length };
        Detector.Classify(i);
        Assert.True(ContextObjects.Supports(i), path);
        return await ContextObjects.ExtractAsync(i, new Settings(), CancellationToken.None);
    }

    static string Write(string dir, string name, string base64)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, Convert.FromBase64String(base64));
        return path;
    }

    [Theory]
    [InlineData("small.7z", Small7z, true)]
    [InlineData("small.tar.bz2", SmallTarBz2, false)]
    [InlineData("small.tar.xz", SmallTarXz, false)]
    public async Task Archives_list_their_files_sorted_with_sizes(string name, string base64, bool hasCrc)
    {
        using var dir = new TestDir();
        var o = await Run(Write(dir.Path, name, base64));
        Assert.Equal("archive", o.Extractor);
        Assert.Equal(["docs/a.md", "readme.txt"], o.Chunks.Select(c => c.Loc.EntryPath!.Replace('\\', '/')));
        Assert.All(o.Chunks, c => Assert.Equal("entry", c.Type));
        Assert.Contains("(5 bytes", o.Chunks[1].Text);
        Assert.Equal(hasCrc, o.Chunks[1].Text.Contains("CRC-32"));
        Assert.Contains("The files inside the archive are listed, not opened.", o.Notes);
    }

    [Fact]
    public async Task A_tar_gz_made_here_is_listed()
    {
        using var dir = new TestDir();
        var src = Directory.CreateDirectory(Path.Combine(dir.Path, "src")).FullName;
        File.WriteAllText(Path.Combine(src, "b.txt"), "bb");
        File.WriteAllText(Path.Combine(src, "a.txt"), "a");
        var tgz = Path.Combine(dir.Path, "pack.tar.gz");
        using (var fs = File.Create(tgz))
        using (var gz = new GZipStream(fs, CompressionLevel.Fastest))
            TarFile.CreateFromDirectory(src, gz, includeBaseDirectory: false);

        var o = await Run(tgz);
        Assert.Equal(["a.txt (1 bytes)", "b.txt (2 bytes)"], o.Chunks.Select(c => c.Text));
    }

    [Fact]
    public async Task A_password_protected_7z_says_so()
    {
        using var dir = new TestDir();
        var path = Write(dir.Path, "locked.7z", Locked7z);
        var i = new InputItem { Path = path, BaseDir = dir.Path, Size = new FileInfo(path).Length };
        Detector.Classify(i);
        var ex = await Assert.ThrowsAsync<ToolException>(() => ContextObjects.ExtractAsync(i, new Settings(), CancellationToken.None));
        Assert.Contains("password", ex.Message);
    }

    [Fact]
    public async Task A_damaged_archive_gives_a_tool_error()
    {
        using var dir = new TestDir();
        var bytes = Convert.FromBase64String(Small7z);
        var path = Path.Combine(dir.Path, "cut.7z");
        File.WriteAllBytes(path, bytes[..40]);
        var i = new InputItem { Path = path, BaseDir = dir.Path, Size = 40 };
        Detector.Classify(i);
        await Assert.ThrowsAsync<ToolException>(() => ContextObjects.ExtractAsync(i, new Settings(), CancellationToken.None));
    }
}