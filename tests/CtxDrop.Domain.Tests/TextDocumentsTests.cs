namespace CtxDrop.Domain.Tests;

public class TextDocumentsTests
{
    [Fact]
    public void Redaction_has_independent_rules_and_never_changes_unselected_fields()
    {
        const string text = "a@example.com +1 (212) 555-1234 4111 1111 1111 1111";
        Assert.Equal("[email] [phone] [card]", TextDocuments.Redact(text, true, true, true));
        Assert.Equal("a@example.com +1 (212) 555-1234 [card]", TextDocuments.Redact(text, false, false, true));
        Assert.Equal("1234 5678 9012 3456", TextDocuments.Redact("1234 5678 9012 3456", false, false, true));
    }

    [Fact]
    public void Contents_skip_code_and_disambiguate_duplicate_headings()
    {
        const string md = "# Title\n## Same\n## Same\n```\n# hidden\n```\nOther\n---\n";
        Assert.Equal("- [Title](#title)\n  - [Same](#same)\n  - [Same](#same-1)\n  - [Other](#other)\n", TextDocuments.TableOfContents(md));
        Assert.Equal("- [C#](#c)\n- [Closing](#closing)\n- [Same](#same)\n- [Same](#same-1)\n- [Same-1](#same-1-1)\n",
            TextDocuments.TableOfContents("# C#\n# Closing ###\n# Same\n# Same\n# Same-1\n"));
    }

    [Fact]
    public void Links_keep_relative_destinations_and_remove_duplicates()
    {
        Assert.Equal("docs/readme.md\nhttps://example.com\n", TextDocuments.Links("[guide](docs/readme.md) <https://example.com> https://example.com"));
    }
}
