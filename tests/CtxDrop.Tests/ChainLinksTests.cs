using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

/// <summary>
/// The Send To chain links, tested as pure naming math: which links a set of
/// chain names wants, and which existing links a sync may delete.
/// </summary>
public class ChainLinksTests
{
    [Fact]
    public void Link_name_wraps_the_chain_name()
    {
        Assert.Equal("CtxDrop - Resize and send.lnk", ChainLinks.LinkFileName("Resize and send"));
    }

    [Fact]
    public void Link_name_replaces_characters_a_file_name_cannot_hold()
    {
        Assert.Equal("CtxDrop - a-b.lnk", ChainLinks.LinkFileName("a/b"));
        Assert.Equal("CtxDrop - unnamed.lnk", ChainLinks.LinkFileName("  "));
    }

    [Fact]
    public void Desired_links_skip_blank_names_and_share_a_sanitized_collision()
    {
        var links = ChainLinks.DesiredLinks(["Beta", "", "Alpha", "a/b", " a/b "]);
        Assert.Equal(3, links.Count);
        // "a/b" and " a/b " land on one file name; one link serves both.
        Assert.Equal("CtxDrop - a-b.lnk", links[0].FileName);
        Assert.Equal(("Alpha", "CtxDrop - Alpha.lnk"), links[1]);
        Assert.Equal("CtxDrop - Beta.lnk", links[2].FileName);
    }

    [Fact]
    public void Stale_links_are_only_undesired_chain_links()
    {
        var existing = new[]
        {
            "CtxDrop - Kept.lnk",   // still wanted
            "CtxDrop - Gone.lnk",   // the chain was renamed or deleted
            "CtxDrop.lnk",          // the plain app link: never stale
            "Notes.txt",            // not a link at all
            "Other - Gone.lnk",     // someone else's link
        };
        Assert.Equal(["CtxDrop - Gone.lnk"], ChainLinks.StaleLinks(["Kept"], existing));
    }

    [Fact]
    public void Arguments_run_the_chain_by_quoted_name()
    {
        Assert.Equal("run-chain \"Resize and send\"", ChainLinks.ArgumentsFor("Resize and send"));
    }
}
