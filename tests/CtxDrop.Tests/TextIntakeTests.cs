using System.Text;
using System.Windows.Forms;
using CtxDrop.UI;

namespace CtxDrop.Tests;

public class TextIntakeTests
{
    [Theory]
    [InlineData("https://EXAMPLE.test/a%2Fb?utm_source=news&utm_medium=email", "https://EXAMPLE.test/a%2Fb")]
    [InlineData("https://example.test/a?UTM_SOURCE=x", "https://example.test/a")]
    [InlineData("https://example.test/a?utm_source=x&sig=abc", null)]
    [InlineData("https://example.test/a?utm_source=x&q=wiki", null)]
    [InlineData("https://example.test/a?utm_source=x;sig=abc", null)]
    [InlineData("https://example.test/a?utm_source=x#access_token=private", null)]
    [InlineData("https://example.test/a?utm_source=x&", null)]
    [InlineData("https://example.test/a?utm_custom=x", null)]
    public void Cleans_only_an_unambiguous_campaign_query(string url, string? clean)
    {
        var link = Assert.IsType<TextIntake.Link>(TextIntake.DescribeLink(url));
        Assert.Equal(clean, link.Clean);
    }

    [Theory]
    [InlineData("file:///C:/Windows/example")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://user:secret@example.test/a")]
    [InlineData("https://example.test/a>)(unsafe")]
    [InlineData("https://example.test/a\nhttps://example.test/b")]
    [InlineData("https://example.test/a\\b")]
    public void Applies_link_actions_only_to_an_ordinary_web_address(string candidate) =>
        Assert.Null(TextIntake.DescribeLink(candidate));

    [Fact]
    public void Markdown_keeps_the_original_address_not_the_clean_version()
    {
        var link = Assert.IsType<TextIntake.Link>(TextIntake.DescribeLink("https://EXAMPLE.test/a(b)?utm_source=x&x=&amp;"));
        Assert.Equal("[example.test](<https://EXAMPLE.test/a(b)?utm_source=x&amp;x=&amp;amp;>)", link.Markdown);
    }

    [Fact]
    public void OLE_browser_link_precedes_the_display_label()
    {
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, false, "Linked article");
        data.SetData(TextTransfer.BrowserLink, false,
            new MemoryStream(Encoding.Unicode.GetBytes("https://example.test/a\0")));
        Assert.True(TextTransfer.HasText(data));
        Assert.Equal(TextTransfer.State.Ready, TextTransfer.Read(data, out var text));
        Assert.Equal("https://example.test/a", text);
    }

    [Fact]
    public void Invalid_browser_link_falls_back_to_plain_text_exactly()
    {
        var data = new DataObject();
        const string original = "  élève\r\n科目  ";
        data.SetData(DataFormats.UnicodeText, false, original);
        data.SetData(TextTransfer.BrowserLink, false, new MemoryStream([0xff]));
        Assert.Equal(TextTransfer.State.Ready, TextTransfer.Read(data, out var text));
        Assert.Equal(original, text);
    }

    [Theory]
    [InlineData(TextTransfer.ExcludeFromMonitoring, 1)]
    [InlineData(TextTransfer.IncludeInHistory, 0)]
    [InlineData(TextTransfer.UploadToCloud, 0)]
    [InlineData(TextTransfer.UploadToCloud, -1)]
    public void Private_and_unknown_markers_block_text(string format, int marker)
    {
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, false, "private");
        data.SetData(format, false, new MemoryStream(BitConverter.GetBytes(marker)));
        Assert.Equal(TextTransfer.State.Protected, TextTransfer.Read(data, out var text));
        Assert.Null(text);
    }

    [Fact]
    public void Positive_history_marker_does_not_block_ordinary_text()
    {
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, false, "ordinary");
        data.SetData(TextTransfer.IncludeInHistory, false, new byte[] { 1, 0, 0, 0 });
        Assert.Equal(TextTransfer.State.Ready, TextTransfer.Read(data, out var text));
        Assert.Equal("ordinary", text);
    }

    [Fact]
    public void Text_limit_and_file_only_route_are_distinct()
    {
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, false, new string('x', TextIntake.MaxCharacters + 1));
        Assert.Equal(TextTransfer.State.TooLarge, TextTransfer.Read(data, out var text));
        Assert.Null(text);
        var files = new DataObject(DataFormats.FileDrop, new[] { @"C:\fixture\sample.txt" });
        Assert.False(TextTransfer.HasText(files));
    }

    [Fact]
    public void Untyped_sources_are_not_asked_to_deserialize_text()
    {
        var data = new UntypedTextSource();
        Assert.False(TextTransfer.HasText(data));
        Assert.Equal(TextTransfer.State.Unsupported, TextTransfer.Read(data, out var text));
        Assert.Null(text);
    }

#pragma warning disable WFO1001 // This fixture must reject a source that lacks typed reads.
    sealed class UntypedTextSource : IDataObject
    {
        public object? GetData(string format, bool autoConvert) => throw new InvalidOperationException("Read untyped data");
        public object? GetData(string format) => GetData(format, false);
        public object? GetData(Type format) => throw new InvalidOperationException("Read untyped data");
        public bool GetDataPresent(string format, bool autoConvert) => format == DataFormats.UnicodeText;
        public bool GetDataPresent(string format) => GetDataPresent(format, false);
        public bool GetDataPresent(Type format) => false;
        public string[] GetFormats(bool autoConvert) => [DataFormats.UnicodeText];
        public string[] GetFormats() => GetFormats(false);
        public void SetData(string format, bool autoConvert, object? data) => throw new NotSupportedException();
        public void SetData(string format, object? data) => throw new NotSupportedException();
        public void SetData(Type format, object? data) => throw new NotSupportedException();
        public void SetData(object? data) => throw new NotSupportedException();
    }

    [Fact]
    public void Explicit_save_only_creates_a_new_complete_text_file()
    {
        using var temp = new TestDir();
        var path = Path.Combine(temp.Path, "saved.txt");
        var original = "  α\nβ\r\n";
        TextIntake.SaveNew(path, original);
        Assert.Equal(Encoding.UTF8.GetBytes(original), File.ReadAllBytes(path));
        Assert.ThrowsAny<IOException>(() => TextIntake.SaveNew(path, "other"));
        Assert.Equal(original, File.ReadAllText(path));
        var invalid = Path.Combine(temp.Path, "invalid.txt");
        Assert.Throws<EncoderFallbackException>(() => TextIntake.SaveNew(invalid, "\ud800"));
        Assert.Equal(new[] { path }, Directory.GetFiles(temp.Path));
    }
#pragma warning restore WFO1001
}
