namespace CtxDrop.Tests;

public sealed class StillImageFidelityNoticeTests
{
    [Fact]
    public void Webp_quality_has_a_stable_default_and_validated_per_run_bounds()
    {
        var action = ActionRegistry.Create(Make.Settings()).Single(a => a.Id == "image.webp");
        var param = Assert.Single(action.Params);
        Assert.Equal("quality", param.Key);
        Assert.Equal(ParamKind.Int, param.Kind);
        Assert.Equal("85", param.Default);
        Assert.Equal("85", Automation.ResolveParams(action, Make.NoParams)["quality"]);
        foreach (string valid in new[] { "0", "25", "100" })
            Assert.Equal(valid, Automation.ResolveParams(action, new Dictionary<string, string> { ["quality"] = valid })["quality"]);
        foreach (string invalid in new[] { "-1", "101", "1.5", "invalid" })
            Assert.Equal("bad_param", Assert.Throws<AutomationException>(() =>
                Automation.ResolveParams(action, new Dictionary<string, string> { ["quality"] = invalid })).Code);
        Assert.Equal("85", Automation.ResolveParams(action, Make.NoParams)["quality"]);
        Assert.Contains("-quality", FfArgs.EncodeWebp("input.png", "output.webp", 25));
        Assert.Contains("25", FfArgs.EncodeWebp("input.png", "output.webp", 25));
    }

    [Theory]
    [InlineData("image.png", "One still image; 8 bits per channel", false)]
    [InlineData("image.webp", "One lossy still image", true)]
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
