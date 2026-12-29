using System.IO.Compression;

namespace CtxDrop.Tests;

public sealed class ArchiveExtractionGateTests
{
    static string ZipFixture(TestDir dir)
    {
        var path = Path.Combine(dir.Path, "source.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using var entry = zip.CreateEntry("fixture.txt").Open();
        entry.Write([1, 2, 3]);
        return path;
    }

    static IEnumerable<ActionMenuLeaf> Leaves(IEnumerable<ActionMenuNode> nodes) =>
        nodes.SelectMany(node => node is ActionMenuLeaf leaf ? [leaf] :
            node is ActionMenuBranch branch ? Leaves(branch.Children) : []);

    [Fact]
    public async Task Stable_id_refuses_plan_run_direct_handler_and_queued_job_before_any_file_write()
    {
        using var dir = new TestDir();
        var path = ZipFixture(dir);
        var original = File.ReadAllBytes(path);
        var output = Path.Combine(dir.Path, "not-created");
        var settings = Make.Settings().WithOutputDirectory(output);
        var item = Make.Item(path, dir.Path);
        var action = ActionRegistry.Create(settings).Single(a => a.Id == ArchiveExtractionGate.ActionId);
        Assert.NotNull(action.Descriptor);
        Assert.True(action.Accepts(item)); // identify applicability, but never offer execution
        Assert.Equal(Capability.SevenZip, ActionCatalog.Describe(action).Requires);
        Assert.DoesNotContain(Automation.RunnableActions(settings), a => a.Id == action.Id);

        var catalog = Automation.ListActions([], settings)["actions"]!.AsArray();
        var row = Assert.Single(catalog, n => n!["id"]!.GetValue<string>() == action.Id)!;
        Assert.False(row["available"]!.GetValue<bool>());
        Assert.Equal(ArchiveExtractionGate.Reason, row["unavailable_reason"]!.GetValue<string>());
        var matching = Automation.ListActions([path], settings)["actions"]!.AsArray();
        Assert.DoesNotContain(matching, n => n!["id"]!.GetValue<string>() == action.Id);
        Assert.Contains(matching, n => n!["id"]!.GetValue<string>() == "archive.extract");

        var request = new Automation.RunRequest("ARCHIVE.EXTRACT7Z", [path], Make.NoParams, output);
        var plan = Assert.Throws<AutomationException>(() => Automation.Plan(request, settings, default));
        var run = await Assert.ThrowsAsync<AutomationException>(() => Automation.RunAsync(request, settings, null, default));
        Assert.Equal("not_applicable", plan.Code);
        Assert.Equal(ArchiveExtractionGate.Reason, plan.Message);
        Assert.Equal(plan.Message, run.Message);

        var tools = new Tools(null);
        var planner = new OutputPlanner(settings);
        Assert.Equal(plan.Message, Preflight.Check(action, [item], settings, tools, planner));
        var queued = await new JobRunner(1).RunAsync(action, [item], Make.NoParams, settings, tools, new Recorder(), default);
        Assert.Equal(JobStatus.Failed, queued.Status);
        Assert.Equal(plan.Message, queued.Message);

        var context = new JobContext
        {
            Items = [item], Params = Make.NoParams, Settings = settings, Tools = tools,
            Progress = new Recorder(), Planner = planner
        };
        var direct = await Assert.ThrowsAsync<ToolException>(() => action.Run!(context, default));
        Assert.Equal(plan.Message, direct.Message);
        Assert.Empty(context.Targets);
        Assert.False(Directory.Exists(output));
        var pending = Path.Combine(dir.Path, "pending.json");
        Assert.False(PendingRuns.Save(new() { ActionId = action.Id, Paths = [path] }, pending));
        Assert.False(File.Exists(pending));
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal([path], Directory.GetFileSystemEntries(dir.Path));
    }

    [Theory]
    [InlineData(".7z")]
    [InlineData(".zip")]
    public async Task Invalid_archive_fixture_does_not_reach_engine_or_reserve_destination(string extension)
    {
        using var dir = new TestDir();
        byte[] bytes = extension == ".7z"
            ? [0x37, 0x7a, 0xbc, 0xaf, 0x27, 0x1c, 0x00, 0x04] // truncated signature/header
            : [0x50, 0x4b, 0x03, 0x04, 0xff, 0xff]; // truncated ZIP local header
        var path = dir.File("damaged" + extension, bytes);
        var output = Path.Combine(dir.Path, "not-created");
        var item = new InputItem { Path = path, BaseDir = dir.Path, Size = bytes.Length,
            Kind = FileKind.Archive, Format = extension[1..], Readable = true };
        var settings = Make.Settings().WithOutputDirectory(output);
        var action = ActionRegistry.Create(settings).Single(a => a.Id == ArchiveExtractionGate.ActionId);
        var context = new JobContext
        {
            Items = [item], Params = Make.NoParams, Settings = settings, Tools = new Tools(null),
            Progress = new Recorder(), Planner = new OutputPlanner(settings)
        };
        // The availability gate rejects even before parsing. This does not claim
        // that the external engine recognized or reported the malformed archive.
        var error = await Assert.ThrowsAsync<ToolException>(() => action.Run!(context, default));
        Assert.Equal(ArchiveExtractionGate.Reason, error.Message);
        Assert.Empty(context.Targets);
        Assert.False(Directory.Exists(output));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal([path], Directory.GetFileSystemEntries(dir.Path));
    }
    [Fact]
    public void Menu_and_pinned_suggestions_cannot_bypass_the_gate_and_native_routes_still_exist()
    {
        using var dir = new TestDir();
        var path = ZipFixture(dir);
        var item = Make.Item(path, dir.Path);
        var actions = ActionRegistry.Create(Make.Settings());
        string[] favorites = [ArchiveExtractionGate.ActionId];
        var tree = ActionMenuTree.BuildWithFavorites(actions, [item], MenuContentEvidence.Inspect([item]), favorites);
        var leaves = Leaves(tree).ToList();
        var blocked = Assert.Single(leaves, l => l.Action.Id == ArchiveExtractionGate.ActionId);
        Assert.False(blocked.Enabled);
        Assert.Equal(ActionSafetyGate.UiRefusal(blocked.Action), blocked.UnavailableReason);
        Assert.True(Assert.Single(leaves, l => l.Action.Id == "archive.extract").Enabled);
        Assert.True(Assert.Single(leaves, l => l.Action.Id == "archive.zip.browse").Enabled);
        Assert.DoesNotContain(SuggestedActions.Pick(actions, [item], favorites, (_, _) => true),
            a => a.Id == ArchiveExtractionGate.ActionId);
        foreach (string id in new[] { "archive.extract", "archive.extracttar", "archive.zip.tar",
            "archive.tar.zip", "archive.7z", "archive.zip.browse", TarBrowse.ActionId })
            Assert.Null(ActionSafetyGate.Refusal(actions.Single(a => a.Id == id)));
        // The pre-existing subtitle refusal is untouched.
        Assert.Equal(SubtitleConversionGate.Reason, ActionSafetyGate.Refusal(SubtitleConversionGate.ActionId));
    }

    [Fact]
    public async Task Existing_chain_with_blocked_step_is_not_silently_shortened()
    {
        using var dir = new TestDir();
        var path = ZipFixture(dir);
        var output = Path.Combine(dir.Path, "new-output");
        var settings = Make.Settings().WithOutputDirectory(output);
        var chain = new ChainDef
        {
            Name = "Archive chain",
            Steps = [new() { ActionId = "file.zip" }, new() { ActionId = "ARCHIVE.EXTRACT7Z" },
                     new() { ActionId = "file.hash" }]
        };
        settings.Chains = [chain];
        var actions = ActionRegistry.Create(settings);
        Assert.Empty(ActionChains.Live(settings, actions));
        var blocked = Assert.Single(actions, a => a.Id == ActionChains.IdFor(chain.Name));
        Assert.Empty(blocked.Targets([Make.Item(path, dir.Path)]));
        var refusal = await Assert.ThrowsAsync<AutomationException>(() =>
            Automation.RunChainAsync(chain.Name, [path], output, settings, null, default));
        Assert.Equal(ArchiveExtractionGate.Reason, refusal.Message);
        Assert.False(Directory.Exists(output));
        Assert.Equal(3, Assert.Single(settings.Chains).Steps.Count);
        Assert.Equal([path], Directory.GetFileSystemEntries(dir.Path));
    }

    [Theory]
    [InlineData(1, false, "Warning: partial files")]
    [InlineData(2, false, "CRC error in private-member.txt")]
    [InlineData(2, false, "Malformed archive")]
    [InlineData(7, false, "Command line error")]
    [InlineData(8, false, "Out of memory")]
    [InlineData(255, false, "Interrupted")]
    [InlineData(0, true, "Stalled despite zero exit code")]
    public void Synthetic_failed_process_receipt_cannot_approve_partial_staging(int code, bool stalled, string stderr)
    {
        // Model the state that formerly passed the generic "nonempty folder" shortcut.
        // This is a synthetic receipt boundary test, not an actual 7-Zip execution.
        using var dir = new TestDir();
        var staged = dir.File("staged/partial.txt", "incomplete");
        var final = Path.Combine(dir.Path, "final");
        var error = Assert.Throws<ToolException>(() =>
            ArchiveExtractionGate.RequireCompleteProcess(new ProcessResult(code, [stderr], stalled), default));
        Assert.Contains("No result was published", error.Message);
        Assert.DoesNotContain(stderr, error.Message);
        Assert.False(Directory.Exists(final));
        Assert.Equal("incomplete", File.ReadAllText(staged));
    }

    [Fact]
    public void Canceled_receipt_cannot_approve_even_zero_exit_and_zero_exit_alone_does_not_enable_route()
    {
        Assert.ThrowsAny<OperationCanceledException>(() =>
            ArchiveExtractionGate.RequireCompleteProcess(new ProcessResult(0, [], false), new CancellationToken(true)));
        ArchiveExtractionGate.RequireCompleteProcess(new ProcessResult(0, [], false), default);
        // A clean exit is only a negative receipt check, not evidence of member/path
        // safety, payload integrity, bounds or output completeness.
        Assert.True(ArchiveExtractionGate.IsBlocked(ArchiveExtractionGate.ActionId));
        Assert.Equal(ArchiveExtractionGate.Reason, ActionSafetyGate.Refusal(ArchiveExtractionGate.ActionId));
    }
}
