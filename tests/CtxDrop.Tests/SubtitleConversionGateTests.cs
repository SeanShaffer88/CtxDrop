namespace CtxDrop.Tests;

public sealed class SubtitleConversionGateTests
{
    [Theory]
    [InlineData(".srt", "1\n00:00:01,000 --> 00:00:02,000\nHello\n", "vtt")]
    [InlineData(".vtt", "WEBVTT\n\n00:01.000 --> 00:02.000\nHello\n", "srt")]
    public async Task Disabled_conversion_refuses_before_output_and_keeps_timing_available(string extension, string text, string format)
    {
        using var dir = new TestDir();
        var path = dir.File("clip" + extension, text);
        byte[] before = File.ReadAllBytes(path);
        var output = Path.Combine(dir.Path, "new-output");
        var settings = Make.Settings().WithOutputDirectory(output);
        var item = Make.Item(path, dir.Path);
        var action = ActionRegistry.Create(settings).Single(a => a.Id == SubtitleConversionGate.ActionId);
        var args = new Dictionary<string, string> { ["subformat"] = format };
        Assert.Equal(new[] { "srt", "vtt", "ass" }, Assert.Single(action.Params).Choices);
        Assert.Empty(action.Targets([item]));
        Assert.Null(action.PlannedOutput);
        var catalog = Automation.ListActions([], settings)["actions"]!.AsArray();
        var row = Assert.Single(catalog, n => n!["id"]!.GetValue<string>() == action.Id)!;
        Assert.False(row["available"]!.GetValue<bool>());
        Assert.Equal(SubtitleConversionGate.Reason, row["unavailable_reason"]!.GetValue<string>());
        var matching = Automation.ListActions([path], settings)["actions"]!.AsArray();
        Assert.DoesNotContain(matching, n => n!["id"]!.GetValue<string>() == action.Id);
        Assert.Contains(matching, n => n!["id"]!.GetValue<string>() == "sub.retime");

        var request = new Automation.RunRequest("SUB.CONVERT", [path], args, output);
        var plan = Assert.Throws<AutomationException>(() => Automation.Plan(request, settings, default));
        var run = await Assert.ThrowsAsync<AutomationException>(() => Automation.RunAsync(request, settings, null, default));
        Assert.Equal("not_applicable", plan.Code);
        Assert.Equal(SubtitleConversionGate.Reason, plan.Message);
        Assert.Equal(plan.Message, run.Message);
        var tools = new Tools(null);
        var planner = new OutputPlanner(settings);
        Assert.Equal(plan.Message, Preflight.Check(action, [item], settings, tools, planner));
        var queued = await new JobRunner(1).RunAsync(action, [item], args, settings, tools, new Recorder(), default);
        Assert.Equal(JobStatus.Failed, queued.Status);
        Assert.Equal(plan.Message, queued.Message);
        var ctx = new JobContext { Items = [item], Params = args, Settings = settings, Tools = tools, Progress = new Recorder(), Planner = planner };
        var direct = Assert.Throws<ToolException>(() => { _ = Handlers.ConvertSubtitles(ctx, default); });
        Assert.Equal(plan.Message, direct.Message);
        Assert.Empty(ctx.Targets);
        Assert.False(Directory.Exists(output));
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(path, Assert.Single(Directory.GetFiles(dir.Path)));
    }

    [Fact]
    public async Task A_saved_chain_refuses_before_running_its_first_step()
    {
        using var dir = new TestDir();
        var path = dir.File("clip.srt", "1\n00:00:01,000 --> 00:00:02,000\nHello\n");
        var output = Path.Combine(dir.Path, "new-output");
        var settings = Make.Settings().WithOutputDirectory(output);
        var def = new ChainDef { Name = "Existing subtitle chain", Steps = [new() { ActionId = "sub.shift" }, new() { ActionId = "SUB.CONVERT" }] };
        settings.Chains = [def];
        var actions = ActionRegistry.Create(settings);
        Assert.Empty(ActionChains.Live(settings, actions));
        var chain = Assert.Single(actions, a => a.Id == ActionChains.IdFor(def.Name));
        Assert.Empty(chain.Targets([Make.Item(path, dir.Path)]));
        var refusal = await Assert.ThrowsAsync<AutomationException>(() => Automation.RunChainAsync(def.Name, [path], output, settings, null, default));
        Assert.Equal(SubtitleConversionGate.Reason, refusal.Message);
        Assert.False(Directory.Exists(output));
        Assert.Equal(path, Assert.Single(Directory.GetFiles(dir.Path)));
        Assert.Equal(2, Assert.Single(settings.Chains).Steps.Count);
    }
}
