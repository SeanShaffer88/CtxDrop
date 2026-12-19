namespace CtxDrop.Tests;

public sealed class StillImageFidelityNoticeTests
{
    [Theory]
    [InlineData("image.png", "One still image; 8 bits per channel", false)]
    [InlineData("image.webp", "One lossy still image; quality 85", true)]
    public void Native_menu_and_automation_describe_the_same_still_output(string id, string detail, bool needsFfmpeg)
    {
        using var dir = new TestDir();
        var settings = Make.Settings();
        var file = dir.Png("sample.png", 12, 7);
        var action = ActionRegistry.Create(settings).Single(a => a.Id == id);
        Assert.Equal(detail, action.DetailText);
        Assert.Equal(needsFfmpeg, action.NeedsFfmpeg(Make.Item(file, dir.Path)));

        var listed = Automation.ListActions([], settings)["actions"]!.AsArray()
            .Single(a => (string?)a?["id"] == id);
        Assert.Equal(detail, (string?)listed?["detail"]);
    }
}
