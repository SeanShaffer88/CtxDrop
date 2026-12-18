using System.Text;
using System.Windows.Forms;

namespace CtxDrop.Tests;

public sealed class PlainTextRtfTests
{
    [Theory]
    [InlineData("")]
    [InlineData("Café 猫 🐈\r\n\r\n\\u1234{literal}\tEnd\r")]
    public async Task RichEdit_recovers_exact_unicode_text_and_line_breaks(string source)
    {
        using var dir = new TestDir();
        var path = dir.File("notes.txt", Encoding.UTF8.GetBytes(source));
        var earlier = dir.File("notes.rtf", "keep"u8.ToArray());
        var result = await Automation.RunAsync(new("text.txt.rtf", [path], new Dictionary<string, string>(), null),
            new Settings(), null, CancellationToken.None);
        Assert.True(result["ok"]!.GetValue<bool>());
        var output = Assert.Single(result["outputs"]!.AsArray())!.GetValue<string>();
        Assert.EndsWith("notes_2.rtf", output);
        Assert.StartsWith(@"{\rtf1", await File.ReadAllTextAsync(output));
        Assert.Equal("keep", await File.ReadAllTextAsync(earlier));
        Assert.Equal(source, await File.ReadAllTextAsync(path));
        var reader = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                using var control = new RichTextBox();
                control.LoadFile(output, RichTextBoxStreamType.RichText);
                reader.SetResult(control.Text);
            }
            catch (Exception e) { reader.SetException(e); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        var text = await reader.Task.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.Equal(source.ReplaceLineEndings("\n"), text.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task Binary_txt_is_rejected_for_rtf_without_committed_output()
    {
        using var dir = new TestDir();
        var path = dir.File("odd.txt", [0x7b, 0x4a, 0, 0x4c]);
        var result = await Automation.RunAsync(new("text.txt.rtf", [path], new Dictionary<string, string>(), null),
            new Settings(), null, CancellationToken.None);
        Assert.False(result["ok"]!.GetValue<bool>());
        Assert.Empty(result["outputs"]!.AsArray());
        Assert.False(File.Exists(Path.Combine(dir.Path, "odd.rtf")));
    }
}
