namespace CtxDrop.Tests;

/// <summary>
/// The picker's start view: favorites first in pin order, then the per-kind leads,
/// then the file basics. Three at most. An action needs to accept the files and
/// be ready to run.
/// </summary>
public class SuggestedActionsTests
{
    [Fact]
    public void A_pinned_chain_needs_explicit_readiness_proof()
    {
        var action=new DropAction{Id="chain.test",Title="Chain",Section=Sections.File,Chain=new()};
        Assert.Empty(SuggestedActions.Pick([action],[Item("x.bin",FileKind.Other)],[action.Id]));
        Assert.Empty(SuggestedActions.Pick([action],[Item("x.bin",FileKind.Other)],[action.Id],(_,_)=>false));
        Assert.Same(action,Assert.Single(SuggestedActions.Pick([action],[Item("x.bin",FileKind.Other)],[action.Id],(_,_)=>true)));
    }
    static DropAction Act(string id, Func<InputItem, bool>? accepts = null) => new()
    {
        Id = id, Title = id, Section = Sections.File,
        Accepts = accepts ?? (_ => true),
        Run = (c, ct) => Task.CompletedTask,
    };

    static InputItem Item(string name, FileKind kind) => new()
    {
        Path = name, BaseDir = "", Size = 10, Kind = kind, Readable = true,
    };

    [Fact]
    public void Text_drop_leads_with_word_count_notepad_and_copy_path()
    {
        var actions = ActionRegistry.Create(Make.Settings());
        var picked = SuggestedActions.Pick(actions, [Item("notes.txt", FileKind.Text)], []);
        Assert.Equal(["text.stats", "text.notepad", "file.copypath"], picked.Take(3).Select(a => a.Id).ToArray());
    }

    [Fact]
    public void Favorites_come_first_in_pin_order()
    {
        var actions = new List<DropAction> { Act("a.one"), Act("b.two"), Act("c.three") };
        var picked = SuggestedActions.Pick(actions, [Item("x.bin", FileKind.Other)], ["c.three", "a.one"]);
        Assert.Equal(["c.three", "a.one"], picked.Take(2).Select(a => a.Id).ToArray());
    }

    [Fact]
    public void A_favorite_that_is_also_a_lead_appears_once()
    {
        var actions = new List<DropAction> { Act("text.stats"), Act("text.notepad"), Act("file.copypath"), Act("file.zip") };
        var picked = SuggestedActions.Pick(actions, [Item("n.txt", FileKind.Text)], ["text.stats"]);
        Assert.Equal("text.stats", picked[0].Id);
        Assert.Equal(picked.Count, picked.Select(a => a.Id).Distinct().Count());
    }

    [Fact]
    public void The_list_is_capped_at_three()
    {
        var actions = ActionRegistry.Create(Make.Settings());
        var picked = SuggestedActions.Pick(actions, [Item("photo.png", FileKind.Image)], []);
        Assert.True(picked.Count <= SuggestedActions.MaxShown);
        Assert.Equal(SuggestedActions.MaxShown, picked.Count);
    }

    [Fact]
    public void Arbitrary_actions_do_not_fill_empty_shortlist_slots()
    {
        var actions = new List<DropAction> { Act("custom.run"), Act("doc.print"), Act("file.rename"), Act("file.copypath") };
        var picked = SuggestedActions.Pick(actions, [Item("x.bin", FileKind.Other)], []);
        Assert.Equal(["file.copypath"], picked.Select(a => a.Id).ToArray());
    }

    [Fact]
    public void A_missing_tool_skips_both_a_pin_and_a_lead_without_removing_them_from_the_catalog()
    {
        var actions = ActionRegistry.Create(Make.Settings());
        var video = Item("clip.mp4", FileKind.Video);
        var picked = SuggestedActions.Pick(actions, [video], ["video.trim"],
            (action, targets) => !targets.Any(action.NeedsFfmpeg));
        Assert.Equal(["file.copypath", "file.copyname", "file.zip"], picked.Select(a => a.Id).ToArray());
        Assert.Contains(actions, a => a.Id == "video.trim" && a.Targets([video]).Count == 1);
    }

    [Fact]
    public void Only_applicable_pins_fill_the_three_slots_in_order()
    {
        var actions = new List<DropAction> { Act("a"), Act("b"), Act("c"), Act("d"), Act("e") };
        var picked = SuggestedActions.Pick(actions, [Item("x.bin", FileKind.Other)], ["missing", "d", "B", "b", "a", "c"]);
        Assert.Equal(["d", "b", "a"], picked.Select(a => a.Id).ToArray());
    }

    [Fact]
    public void Actions_that_do_not_take_the_files_are_left_out()
    {
        var actions = new List<DropAction>
        {
            Act("text.stats", i => i.Kind == FileKind.Text),
            Act("file.copypath", i => i.Kind == FileKind.Image),
        };
        var picked = SuggestedActions.Pick(actions, [Item("n.txt", FileKind.Text)], ["file.copypath"]);
        Assert.Equal(["text.stats"], picked.Select(a => a.Id).ToArray());
    }
}
