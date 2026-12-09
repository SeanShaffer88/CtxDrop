namespace CtxDrop.Tests;

/// <summary>
/// The picker's start view: favorites first in pin order, then the per-kind leads,
/// then the file basics — capped at six, floored at four, never an action that does
/// not take the dropped files.
/// </summary>
public class SuggestedActionsTests
{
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
    public void The_list_is_capped_at_six()
    {
        var actions = ActionRegistry.Create(Make.Settings());
        var picked = SuggestedActions.Pick(actions, [Item("photo.png", FileKind.Image)], []);
        Assert.True(picked.Count <= SuggestedActions.MaxShown);
        Assert.Equal(SuggestedActions.MaxShown, picked.Count);
    }

    [Fact]
    public void The_floor_fills_from_the_registry_in_order()
    {
        var actions = new List<DropAction> { Act("x.1"), Act("x.2"), Act("x.3"), Act("x.4"), Act("x.5") };
        var picked = SuggestedActions.Pick(actions, [Item("x.bin", FileKind.Other)], []);
        Assert.Equal(["x.1", "x.2", "x.3", "x.4"], picked.Select(a => a.Id).ToArray());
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
