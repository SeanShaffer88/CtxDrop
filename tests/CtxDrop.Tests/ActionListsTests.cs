using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

/// <summary>
/// Favorites and recent actions: the pure list math (pin order, recent dedupe,
/// move-to-front, the cap of five, dead-id cleanup) plus the settings round-trip.
/// </summary>
public class ActionListsTests
{
    [Fact]
    public void PushRecent_puts_the_new_run_first_and_keeps_order()
    {
        Assert.Equal(["c", "b", "a"], ActionLists.PushRecent(["b", "a"], "c"));
        Assert.Equal(["a"], ActionLists.PushRecent([], "a"));
    }

    [Fact]
    public void PushRecent_moves_a_repeat_run_to_the_front_without_a_duplicate()
    {
        Assert.Equal(["b", "a", "c"], ActionLists.PushRecent(["a", "b", "c"], "b"));
        Assert.Equal(["a", "b"], ActionLists.PushRecent(["a", "b"], "a")); // already first: unchanged
    }

    [Fact]
    public void PushRecent_caps_the_list_at_five()
    {
        var next = ActionLists.PushRecent(["a", "b", "c", "d", "e"], "z");
        Assert.Equal(["z", "a", "b", "c", "d"], next);
        Assert.Equal(ActionLists.MaxRecent, next.Count);
    }

    [Fact]
    public void Prune_drops_dead_and_blank_ids_and_duplicates()
    {
        var valid = new HashSet<string> { "a", "b", "c" };
        Assert.Equal(["b", "a"], ActionLists.Prune(["b", "gone", "a", "b", " ", "c"], valid, max: 2));
        Assert.Equal(["b", "a", "c"], ActionLists.Prune(["b", "gone", "a", "b", "c"], valid));
        Assert.Empty(ActionLists.Prune(["gone"], valid));
    }

    [Fact]
    public void RecordRun_updates_the_lists_in_memory()
    {
        var s = Make.Settings(); // LoadFailed: recording must not write any file here
        ActionLists.RecordRun(s, "video.gif");
        ActionLists.RecordRun(s, "image.resize");
        ActionLists.RecordRun(s, "video.gif");
        Assert.Equal(["video.gif", "image.resize"], s.RecentActions);
        Assert.Equal("video.gif", s.LastAction);
    }

    [Fact]
    public void RecordRun_saves_for_a_loadable_config()
    {
        using var d = new TestDir();
        var file = Path.Combine(d.Path, "config.json");
        var (s, warning) = SettingsStore.Load(file); // creates defaults; LoadFailed is false
        Assert.Null(warning);

        ActionLists.RecordRun(s, "file.hash", file);
        ActionLists.RecordRun(s, "text.sort", file);

        var again = SettingsStore.Load(file).Settings;
        Assert.Equal(["text.sort", "file.hash"], again.RecentActions);
        Assert.Equal("text.sort", again.LastAction);
    }

    [Fact]
    public void Favorites_and_recents_round_trip()
    {
        using var d = new TestDir();
        var file = Path.Combine(d.Path, "config.json");
        SettingsStore.Update(x =>
        {
            x.PinnedActions = ["video.gif", "image.resize"];
            x.RecentActions = ["text.sort", "file.hash"];
        }, file);

        var again = SettingsStore.Load(file).Settings;
        Assert.Equal(["video.gif", "image.resize"], again.PinnedActions); // pin order kept
        Assert.Equal(["text.sort", "file.hash"], again.RecentActions);
        Assert.Contains("\"recentActions\"", File.ReadAllText(file));
    }

    [Fact]
    public void Stored_recents_are_cleaned_on_load()
    {
        using var d = new TestDir();
        // Duplicates, a blank, and more than the cap: load trims to five clean ids.
        var file = d.File("config.json",
            "{ \"recentActions\": [\"a\", \"a\", \" \", \"b\", \"c\", \"d\", \"e\", \"f\"] }");
        var (s, warning) = SettingsStore.Load(file);
        Assert.Null(warning);
        Assert.Equal(["a", "b", "c", "d", "e"], s.RecentActions);
    }

    [Fact]
    public void Corrupt_list_values_fall_back_to_empty_lists()
    {
        using var d = new TestDir();
        var file = d.File("config.json", "{ \"recentActions\": 42, \"pinnedActions\": \"x\" }");
        var (s, warning) = SettingsStore.Load(file);
        Assert.NotNull(warning); // a type error means the whole file counts as broken…
        Assert.True(s.LoadFailed); // …so it is never written over, and the lists stay empty
        Assert.Empty(s.RecentActions);
        Assert.Empty(s.PinnedActions);
    }
}
