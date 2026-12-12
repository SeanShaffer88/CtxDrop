using CtxDrop.Domain;
using System.Xml;
using Xunit;

namespace CtxDrop.Domain.Tests;

public class TextUtilitiesTests
{
    [Fact]
    public void Sort_length_is_stable_and_keeps_the_terminator()
    {
        Assert.Equal("c\r\nbb\r\naa\r\nlong\r\n", TextUtilities.SortByLength("bb\r\nlong\r\naa\r\nc\r\n", false));
        Assert.Equal("\n", TextUtilities.SortByLength("\n", false));
    }

    [Fact]
    public void Filter_literal_and_regex_are_explicit()
    {
        const string text = "Error 1\r\nokay\r\nerror 22\r\n";
        Assert.Equal("Error 1\r\nerror 22\r\n", TextUtilities.FilterLines(text, "error", false, true, true));
        Assert.Equal("Error 1\r\nokay\r\n", TextUtilities.FilterLines(text, "error \\d+", true, false, false));
        Assert.Equal("", TextUtilities.FilterLines(text, "missing", false, true, false));
        Assert.Throws<ArgumentException>(() => TextUtilities.FilterLines(text, "", false, true, false));
        Assert.Throws<NotSupportedException>(() => TextUtilities.FilterLines(text, "(x)\\1", true, true, false));
    }

    [Fact]
    public void Replacement_supports_captures_and_never_changes_unmatched_text()
    {
        Assert.Equal("id=12 id=34", TextUtilities.Replace("<12> <34>", "<(\\d+)>", "id=$1", false));
        Assert.Throws<ArgumentException>(() => TextUtilities.Replace("abc", "", "x", false));
        Assert.Equal("xabcx", TextUtilities.Replace("abc", "^|$", "x", false));
        const string input = "left<12>right";
        const string pattern = "<(?<number>\\d+)>";
        foreach (var replacement in new[] { "$$:$&:$0:$1:${number}", "$`:$':$_:$+", "$99:${missing}:$", "$01:${01}" })
            Assert.Equal(System.Text.RegularExpressions.Regex.Replace(input, pattern, replacement), TextUtilities.Replace(input, pattern, replacement, false));
    }

    [Fact]
    public void Formatting_preserves_paragraphs_and_avoids_splitting_words()
    {
        Assert.Equal("a b\n\nc d\n", TextUtilities.NormalizeSpace("  a\t b \n\n c  d\n"));
        Assert.Equal("> a !\n> b !\n", TextUtilities.Affix("a\nb\n", "> ", " !"));
        Assert.Equal("one two\nthree four\n\nfive six\n", TextUtilities.Wrap("one two three four\n\nfive six\n", 10, false));
        Assert.Equal("one two three four\n\nfive six\n", TextUtilities.Wrap("one two\nthree four\n\nfive six\n", 10, true));
        Assert.Equal("", TextUtilities.Wrap("", 10, false));
        Assert.Equal("one\n\n", TextUtilities.Wrap("one\n\n", 10, false));
        Assert.Equal("\n", TextUtilities.Wrap("\n", 10, false));
    }

    [Fact]
    public void Markdown_keeps_link_labels_and_code_content()
    {
        var text = "# Heading\n- **Bold** [link](https://example.com)\n```cs\nvar x = \"**literal**\";\n```\n";
        Assert.Equal("Heading\nBold link\n\nvar x = \"**literal**\";\n\n", TextUtilities.StripMarkdown(text));
    }

    [Fact]
    public void Word_report_is_deterministic()
    {
        var report = TextUtilities.ReadingReport("zebra cat Zebra dog cat");
        Assert.Contains("Reading time: 1 min", report);
        Assert.Contains("cat (2), zebra (2), dog (1)", report);
    }

    [Fact]
    public void Xml_rejects_entities_and_preserves_mixed_content()
    {
        Assert.Throws<XmlException>(() => TextUtilities.FormatXml("<!DOCTYPE a [<!ENTITY x SYSTEM 'file:///private'>]><a>&x;</a>", true));
        const string mixed = "<p>before <b>bold</b> after</p>";
        Assert.Equal(mixed, TextUtilities.FormatXml(mixed, true));
        Assert.Equal("<a><b>value</b></a>", TextUtilities.FormatXml("<a>\n  <b>value</b>\n</a>", true));
        Assert.Equal("<a xml:space=\"preserve\"> <b /> </a>", TextUtilities.FormatXml("<a xml:space=\"preserve\"> <b /> </a>", true));
    }

    [Fact]
    public void Tables_escape_active_markup_and_pad_ragged_rows()
    {
        IReadOnlyList<string>[] rows = [["name", "value"], ["<script>", "a|b\nx"], ["only"]];
        Assert.Equal("| name | value |\n| --- | --- |\n| &lt;script&gt; | a\\|b<br>x |\n| only |  |\n", TextUtilities.MarkdownTable(rows));
    }

    [Fact]
    public void Budgets_and_cancellation_fail_without_truncation()
    {
        Assert.Throws<ArgumentException>(() => TextUtilities.NormalizeSpace(new string('a', TextUtilities.MaxInputChars + 1)));
        Assert.Throws<ArgumentException>(() => TextUtilities.Affix(string.Join('\n', Enumerable.Repeat("x", 3000)), new string('a', 4000), ""));
        Assert.Throws<ArgumentException>(() => TextUtilities.Replace(new string('a', 4000000), "a", "$_$_$_", false));
        var xml = string.Concat(Enumerable.Repeat("<a>", 100)) + string.Concat(Enumerable.Repeat("<b/>", 50000)) + string.Concat(Enumerable.Repeat("</a>", 100));
        Assert.Throws<ArgumentException>(() => TextUtilities.FormatXml(xml, false));
        Assert.Throws<OperationCanceledException>(() => TextUtilities.FilterLines("x", "x", false, true, false, new CancellationToken(true)));
    }
}
