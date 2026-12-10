using CtxDrop.UI;

namespace CtxDrop.Tests;

public sealed class ActionIntentSearchTests
{
    [Theory]
    [InlineData("image.resize", "make smaller")]
    [InlineData("video.mute", "mute")]
    [InlineData("image.strip", "remove GPS")]
    public void Common_intent_phrases_find_the_action(string id, string query)
    {
        var action = ActionRegistry.Create(new Settings()).Single(a => a.Id == id);
        Assert.True(ActionIntentSearch.Matches(action, query.Split(" ", StringSplitOptions.RemoveEmptyEntries)));
    }
}