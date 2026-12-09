using System.Text.Json;

namespace CtxDrop.Tests;

/// <summary>
/// Action chains: the settings shape, the live-step pruning, and the run semantics —
/// steps feed forward in order as one job, a failing or skipping step stops the
/// chain and leaves nothing behind, and one backup batch undoes the whole chain.
/// The CLI/MCP surfaces are checked against the same definitions.
/// </summary>
public class ChainsTests
{
    static Settings SettingsFor(TestDir d)
    {
        var s = Make.Settings();
        s.BackupDirectory = Path.Combine(d.Path, "backups");
        return s;
    }

    static DropAction Stub(string id, Func<JobContext, CancellationToken, Task> run) => new()
    {
        Id = id, Title = id, Section = Sections.File, Run = run,
    };

    /// <summary>A step that appends a letter to the file's text and writes it onward.</summary>
    static DropAction Appender(string id, string letter) => Stub(id, (c, ct) =>
    {
        var o = c.NewOutput(".txt", "_" + letter.ToLowerInvariant());
        File.WriteAllText(o.TempPath, File.ReadAllText(c.Item.Path) + letter);
        return Task.CompletedTask;
    });

    static ChainDef Def(string name, params (string Id, string? Preset)[] steps) => new()
    {
        Name = name,
        Steps = steps.Select(s => new ChainStep { ActionId = s.Id, Preset = s.Preset }).ToList(),
    };

    static Task<JobResult> Run(DropAction chain, Settings settings, Recorder progress, params InputItem[] items) =>
        new JobRunner(2).RunAsync(chain, items, Make.NoParams, settings, new Tools(null), progress, CancellationToken.None);

    [Fact]
    public void Chain_settings_round_trip()
    {
        var s = new Settings
        {
            Chains =
            [
                Def("Web Ready", ("image.jpg", "Small"), ("image.half", null)),
                Def("Docs", ("doc.pdf", null), ("file.rename", "Lower")),
            ],
        };
        var json = JsonSerializer.Serialize(s, SettingsStore.Options);
        var back = JsonSerializer.Deserialize<Settings>(json, SettingsStore.Options)!;
        back.Normalize();

        Assert.Equal(2, back.Chains.Count);
        Assert.Equal("Web Ready", back.Chains[0].Name);
        Assert.Equal(["image.jpg", "image.half"], back.Chains[0].Steps.Select(x => x.ActionId));
        Assert.Equal("Small", back.Chains[0].Steps[0].Preset);
        Assert.Null(back.Chains[0].Steps[1].Preset);
        Assert.Equal("Lower", back.Chains[1].Steps[1].Preset);
    }

    [Fact]
    public void Normalize_drops_blank_and_duplicate_chains_and_dead_step_shapes()
    {
        var s = new Settings
        {
            Chains =
            [
                Def("  ", ("a.one", null), ("a.two", null)),
                Def("My Chain", ("a.one", "  "), (" ", null), ("a.two", null)),
                Def("my chain", ("a.one", null), ("a.two", null)),
            ],
        };
        s.Normalize();

        var def = Assert.Single(s.Chains);
        Assert.Equal("My Chain", def.Name);
        Assert.Equal(["a.one", "a.two"], def.Steps.Select(x => x.ActionId));
        Assert.Null(def.Steps[0].Preset); // a whitespace preset means "no preset"
    }

    [Fact]
    public void Dead_steps_drop_out_and_a_chain_under_two_live_steps_builds_nothing()
    {
        var bases = new List<DropAction> { Appender("test.a", "A"), Appender("test.b", "B") };
        var settings = Make.Settings();
        settings.Chains =
        [
            Def("Alive", ("test.a", null), ("gone.action", null), ("test.b", null)),
            Def("Too Short", ("test.a", null), ("gone.action", null)),
        ];

        var live = ActionChains.Live(settings, bases);
        var alive = Assert.Single(live);
        Assert.Equal("Alive", alive.Name);
        Assert.Equal(["test.a", "test.b"], alive.Steps.Select(x => x.ActionId));
        Assert.Equal(2, settings.Chains.Count); // the saved definitions are not changed

        Assert.NotNull(ActionChains.BuildAction(live[0], bases));
        Assert.Null(ActionChains.BuildAction(settings.Chains[1], bases));
        var built = ActionChains.Build(settings, bases);
        Assert.Equal("chain.alive", Assert.Single(built).Id);
    }

    [Fact]
    public async Task Steps_feed_forward_in_order_and_progress_spans_the_chain()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        var bases = new List<DropAction> { Appender("test.a", "A"), Appender("test.b", "B") };
        var chain = ActionChains.BuildAction(Def("Letters", ("test.a", null), ("test.b", null)), bases)!;
        var item = Make.Item(d.File("in.txt", "x"), d.Path);
        var progress = new Recorder();

        var r = await Run(chain, settings, progress, item);

        Assert.Equal(JobStatus.Done, r.Status);
        Assert.Equal(2, r.Outputs.Count);
        var first = Path.Combine(d.Path, "in_a.txt");
        var second = Path.Combine(d.Path, "in_a_b.txt");
        Assert.True(File.Exists(first));
        Assert.True(File.Exists(second));
        Assert.Equal("xA", File.ReadAllText(first));
        Assert.Equal("xAB", File.ReadAllText(second)); // step 2 ate step 1's output
        Assert.Contains(0.5, progress.Values);
        Assert.Equal(1.0, progress.Values[^1]);
    }

    [Fact]
    public async Task A_failing_step_stops_the_chain_and_removes_the_earlier_outputs()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        var thirdRan = false;
        var bases = new List<DropAction>
        {
            Appender("test.a", "A"),
            Stub("test.boom", (c, ct) => throw new InvalidOperationException("the motor died")),
            Stub("test.c", (c, ct) => { thirdRan = true; return Task.CompletedTask; }),
        };
        var chain = ActionChains.BuildAction(
            Def("Doomed", ("test.a", null), ("test.boom", null), ("test.c", null)), bases)!;
        var item = Make.Item(d.File("in.txt", "x"), d.Path);

        var r = await Run(chain, settings, new Recorder(), item);

        Assert.Equal(JobStatus.Failed, r.Status);
        Assert.Contains("Step 2 of 3", r.Message);
        Assert.Contains("the motor died", r.Message);
        Assert.False(thirdRan);
        Assert.Empty(r.Outputs);
        Assert.False(File.Exists(Path.Combine(d.Path, "in_a.txt"))); // nothing left behind
        Assert.Equal("x", File.ReadAllText(item.Path)); // the input is untouched
    }

    [Fact]
    public async Task A_step_that_turns_everything_away_stops_the_chain_as_a_skip()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        var bases = new List<DropAction>
        {
            Appender("test.a", "A"),
            Stub("test.picky", (c, ct) => { c.Skip("not the right kind."); return Task.CompletedTask; }),
        };
        var chain = ActionChains.BuildAction(Def("Picky", ("test.a", null), ("test.picky", null)), bases)!;
        var item = Make.Item(d.File("in.txt", "x"), d.Path);

        var r = await Run(chain, settings, new Recorder(), item);

        Assert.Equal(JobStatus.Skipped, r.Status);
        Assert.Contains("Step 2 of 2", r.Message);
        Assert.Contains("not the right kind", r.Message);
        Assert.False(File.Exists(Path.Combine(d.Path, "in_a.txt")));
    }

    [Fact]
    public async Task A_chain_run_makes_one_backup_batch_and_undo_removes_every_step_output()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        var bases = new List<DropAction> { Appender("test.a", "A"), Appender("test.b", "B") };
        var chain = ActionChains.BuildAction(Def("Letters", ("test.a", null), ("test.b", null)), bases)!;
        var item = Make.Item(d.File("in.txt", "x"), d.Path);

        var r = await Run(chain, settings, new Recorder(), item);

        Assert.Equal(JobStatus.Done, r.Status);
        var batch = Assert.Single(BackupStore.List(settings));
        Assert.Equal("completed", batch.Status);
        Assert.Equal(2, batch.Outputs.Count); // both steps' files in the one batch

        BackupStore.Restore(batch);
        Assert.All(r.Outputs, o => Assert.False(File.Exists(o)));
        Assert.True(File.Exists(item.Path));
    }

    [Fact]
    public async Task Chains_show_on_the_automation_and_mcp_surfaces()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        settings.Chains = [Def("Web Ready", ("image.jpg", null), ("image.half", null))];
        var png = d.Png("pic.png", 40, 30);

        var listed = Automation.ListChains(settings);
        var chain = Assert.Single(listed["chains"]!.AsArray());
        Assert.Equal("Web Ready", (string)chain!["name"]!);
        Assert.Equal("chain.web-ready", (string)chain["id"]!);
        Assert.Equal(["image.jpg", "image.half"], chain["steps"]!.AsArray().Select(s => (string)s!["action"]!));

        var actions = Automation.ListActions([], settings);
        Assert.Contains(actions["chains"]!.AsArray(), c => (string)c!["name"]! == "Web Ready");
        var asAction = actions["actions"]!.AsArray().Single(a => (string)a!["id"]! == "chain.web-ready");
        Assert.True(asAction!["chain"]!.GetValue<bool>());

        var ran = await Automation.RunChainAsync("web ready", [png], null, settings, null, CancellationToken.None);
        Assert.True(ran["ok"]!.GetValue<bool>());
        Assert.Equal(2, ran["outputs"]!.AsArray().Count);
        Assert.All(ran["outputs"]!.AsArray(), o => Assert.True(File.Exists((string)o!)));

        var mcp = await McpServer.HandleAsync("tools/call", new System.Text.Json.Nodes.JsonObject
        {
            ["name"] = "ctxdrop_list_chains",
            ["arguments"] = new System.Text.Json.Nodes.JsonObject(),
        }, settings, CancellationToken.None);
        Assert.False(mcp["isError"]!.GetValue<bool>());
        Assert.Contains(mcp["structuredContent"]!["chains"]!.AsArray(), c => (string)c!["name"]! == "Web Ready");

        var unknown = await Assert.ThrowsAsync<AutomationException>(
            () => Automation.RunChainAsync("Nope", [png], null, settings, null, CancellationToken.None));
        Assert.Equal("unknown_chain", unknown.Code);
        Assert.Contains("Web Ready", unknown.Message);
    }
}
