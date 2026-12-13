using CtxDrop.UI;

namespace CtxDrop.Tests;

public sealed class ActionIntentSearchTests
{
    [Theory]
    [InlineData("image.resize", "make smaller")]
    [InlineData("image.fit", "upload limit")]
    [InlineData("image.fit", "under 500 KB")]
    [InlineData("image.fit", "500KB")]
    [InlineData("image.fit", "max file size 488 KiB")]
    [InlineData("video.fit", "upload limit")]
    [InlineData("video.fit", "at most 30 MB")]
    [InlineData("video.fit", "28,61 MiB")]
    [InlineData("video.mute", "mute")]
    [InlineData("image.strip", "remove GPS")]
    public void Common_intent_phrases_find_the_action(string id, string query)
    {
        var action = ActionRegistry.Create(new Settings()).Single(a => a.Id == id);
        Assert.True(ActionIntentSearch.Matches(action, query.Split(" ", StringSplitOptions.RemoveEmptyEntries)));
    }

    [Theory]
    [InlineData("image.fit", "1920 px")]
    [InlineData("image.fit", "other 500 KB")]
    [InlineData("image.resize", "under 500 KB")]
    [InlineData("video.scale", "upload limit")]
    public void File_size_search_does_not_mix_in_unrelated_actions(string id, string query)
    {
        var action = ActionRegistry.Create(new Settings()).Single(a => a.Id == id);
        Assert.False(ActionIntentSearch.Matches(action, query.Split(" ", StringSplitOptions.RemoveEmptyEntries)));
    }
}