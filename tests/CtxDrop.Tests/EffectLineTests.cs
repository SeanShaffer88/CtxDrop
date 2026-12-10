namespace CtxDrop.Tests;

/// <summary>
/// The picker's bottom line — what the marked action will do, said before it runs —
/// and the changes-originals decision behind the review step.
/// </summary>
public class EffectLineTests
{
    static DropAction Act(string id, bool mayTouch = false) => new()
    {
        Id = id, Title = id, Section = Sections.File,
        Run = (c, ct) => Task.CompletedTask, MayTouchInputs = mayTouch,
    };

    [Fact]
    public void Clipboard_actions_say_so()
    {
        var copy = new DropAction
        {
            Id = "file.copypath", Title = "file.copypath", Section = Sections.File,
            Instant = _ => { },
        };
        Assert.Equal("Copies the result to the clipboard.", EffectLine.For(copy, 1, "beside"));
        Assert.Equal("Copies the result to the clipboard.", EffectLine.For(Act("file.hash"), 2, "beside"));
        Assert.Equal("Copies the result to the clipboard.", EffectLine.For(Act("text.stats"), 1, "folder"));
    }

    [Fact]
    public void Rename_names_the_real_count()
    {
        Assert.Equal("Renames 1 file.", EffectLine.For(Act("file.rename"), 1, "beside"));
        Assert.Equal("Renames 3 files.", EffectLine.For(Act("file.rename"), 3, "beside"));
    }

    [Fact]
    public void The_default_line_follows_the_output_setting()
    {
        var convert = Act("image.png");
        Assert.Equal("Creates a copy beside the original.", EffectLine.For(convert, 1, "beside"));
        Assert.Equal("Creates a copy in the CtxDrop output subfolder.", EffectLine.For(convert, 1, "subfolder"));
        Assert.Equal("Creates a copy in the chosen folder.", EffectLine.For(convert, 1, "folder"));
    }

    [Fact]
    public void No_marked_action_gives_the_neutral_count_line()
    {
        Assert.Equal("3 items", EffectLine.For(null, 3, "beside"));
    }

    [Fact]
    public void Changes_originals_covers_touch_inputs_and_rename_only()
    {
        Assert.True(EffectLine.ChangesOriginals(Act("custom.0", mayTouch: true)));
        Assert.True(EffectLine.ChangesOriginals(Act("file.rename")));
        Assert.False(EffectLine.ChangesOriginals(Act("image.png")));
        Assert.False(EffectLine.DestroysOriginals(Act("image.png")));
        Assert.Equal("Changes the original files. CtxDrop keeps a backup.",
            EffectLine.For(Act("custom.0", mayTouch: true), 2, "beside"));
    }

    [Fact]
    public void A_chain_changes_originals_when_a_step_does()
    {
        var rename = Act("file.rename");
        var plain = Act("image.png");
        var byId = new Dictionary<string, DropAction> { [rename.Id] = rename, [plain.Id] = plain };
        DropAction Chain(params string[] steps) => new()
        {
            Id = "chain.test", Title = "chain.test", Section = Sections.File,
            Chain = new ChainDef { Name = "test", Steps = [.. steps.Select(s => new ChainStep { ActionId = s })] },
            Run = (c, ct) => Task.CompletedTask,
        };
        Assert.True(EffectLine.ChangesOriginals(Chain("image.png", "file.rename"), byId));
        Assert.False(EffectLine.ChangesOriginals(Chain("image.png"), byId));
        Assert.False(EffectLine.ChangesOriginals(Chain("file.rename"))); // no map: steps stay unresolved
    }
}
