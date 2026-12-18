using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using CtxDrop.UI;

namespace CtxDrop.Tests;

/// <summary>Undo and Restore never replace a file that holds newer work, on every surface:
/// the Backups window, the CLI and the MCP tool. Every file is a disposable fixture.</summary>
public sealed class UndoNewerFileTests
{
    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var surface in new[] { "window", "cli-undo", "cli-restore", "mcp" })
        foreach (var state in new[] { "ordinary", "newer", "older-record" })
            data.Add(surface, state);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Undo_restores_an_unchanged_result_and_keeps_anything_else(string surface, string state)
    {
        using var d = new TestDir();
        var settings = surface switch
        {
            "cli-undo" or "cli-restore" => SettingsStore.Load().Item1,
            _ => Make.Settings(),
        };
        if (surface is not ("cli-undo" or "cli-restore"))
            settings.BackupDirectory = Path.Combine(d.Path, "backups");
        var original = d.File("note.txt", "original");
        var output = d.File("made.txt", "from the run");
        var batch = BackupStore.Begin(settings, Action("test.rewrite"));
        BackupStore.RecordInput(batch, original, copy: true);
        File.WriteAllText(original, "left by the run");
        BackupStore.RecordOutputs(batch, [new OutputTarget { FinalPath = output, TempPath = output }]);
        // A journal written by an older version has no record of what the run left.
        if (state == "older-record") batch.Inputs[0].ResultSha256 = null;
        BackupStore.Save(batch);
        // The newer edit keeps the size and time of the run's file, so only content tells.
        if (state == "newer")
        {
            var time = File.GetLastWriteTimeUtc(original);
            File.WriteAllText(original, "my newer edits!");
            File.SetLastWriteTimeUtc(original, time);
        }
        var current = File.ReadAllText(original);

        try
        {
            var report = await Undo(surface, settings, batch);

            var status = BackupStore.Load(batch.Dir)!.Status;
            Assert.Equal("original", File.ReadAllText(batch.Inputs[0].BackupFile!));
            if (state == "ordinary")
            {
                Assert.Equal("original", File.ReadAllText(original));
                Assert.False(File.Exists(output));
                Assert.Equal("undone", status);
            }
            else
            {
                Assert.Equal(current, File.ReadAllText(original));
                Assert.Equal("from the run", File.ReadAllText(output));
                Assert.Equal("completed", status);
                Assert.Contains(Path.GetFileName(batch.Inputs[0].BackupFile!), report);

                // Moving the file out of the way lets the same batch restore.
                File.Move(original, d.Path + "/mine.txt");
                BackupStore.Restore(BackupStore.Load(batch.Dir)!);
                Assert.Equal("original", File.ReadAllText(original));
                Assert.Equal(current, File.ReadAllText(d.Path + "/mine.txt"));
            }
        }
        finally { BackupStore.Delete(batch); }
    }

    [Fact]
    public async Task Undo_of_a_real_rename_keeps_a_new_file_at_the_old_name()
    {
        using var d = new TestDir();
        var settings = Make.Settings();
        settings.BackupDirectory = Path.Combine(d.Path, "backups");
        var original = d.File("draft.txt", "original");
        var rename = ActionRegistry.Create(settings).Single(a => a.Id == "file.rename");
        var result = await new JobRunner(2).RunAsync(rename, [Make.Item(original, d.Path)],
            new Dictionary<string, string> { ["find"] = "draft", ["replace"] = "final" },
            settings, new Tools(null), new Recorder(), CancellationToken.None);
        var renamed = Assert.Single(result.Outputs);
        File.WriteAllText(original, "a new file at the old name");

        Assert.ThrowsAny<IOException>(() => BackupStore.Restore(Assert.Single(BackupStore.List(settings))));

        Assert.Equal("a new file at the old name", File.ReadAllText(original));
        Assert.Equal("original", File.ReadAllText(renamed));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Restore_publishes_to_a_missing_name_only_if_it_stays_free(bool nameTaken)
    {
        using var d = new TestDir();
        var settings = Make.Settings();
        settings.BackupDirectory = Path.Combine(d.Path, "backups");
        var original = d.File("draft.txt", "original");
        var renamed = Path.Combine(d.Path, "final.txt");
        var batch = BackupStore.Begin(settings, Action("test.rename"));
        BackupStore.RecordInput(batch, original, copy: true);
        File.Move(original, renamed);
        BackupStore.RecordOutputs(batch, [new OutputTarget { FinalPath = renamed, TempPath = renamed }]);
        BackupStore.Save(batch);
        var savedCopy = batch.Inputs.Single().BackupFile!;

        void BeforePublication(string path)
        {
            Assert.Equal(original, path);
            Assert.False(Path.Exists(path));
            if (nameTaken) File.WriteAllText(path, "new file at the old name");
        }

        if (nameTaken)
        {
            var error = Assert.Throws<BackupStore.RestoreBlockedException>(
                () => BackupStore.Restore(batch, BeforePublication));
            Assert.Contains(savedCopy, error.Message);
            Assert.Equal("new file at the old name", File.ReadAllText(original));
            Assert.Equal("original", File.ReadAllText(renamed));
            var held = BackupStore.Load(batch.Dir)!;
            Assert.True(held.Held);
            Assert.Equal("completed", held.Status);
        }
        else
        {
            BackupStore.Restore(batch, BeforePublication);
            Assert.Equal("original", File.ReadAllText(original));
            Assert.False(File.Exists(renamed));
            Assert.Equal("undone", BackupStore.Load(batch.Dir)!.Status);
        }

        Assert.Equal("original", File.ReadAllText(savedCopy));
        Assert.Empty(Directory.EnumerateFiles(d.Path, "*.partial"));
    }

    [Fact]
    public void Undo_keeps_outputs_that_an_older_record_cannot_prove_unchanged()
    {
        using var d = new TestDir();
        var settings = Make.Settings();
        settings.BackupDirectory = Path.Combine(d.Path, "backups");
        var batch = BackupStore.Begin(settings, Action("test.outputs"));
        var file = d.File("made.txt", "maybe edited");
        var folder = Path.Combine(d.Path, "pages");
        var inFolder = d.File("pages/a.txt", "maybe edited");
        batch.Outputs.Add(new BackupOutput { Path = file });
        batch.Outputs.Add(new BackupOutput
        {
            Path = folder, IsFolder = true, Files = [new BackupFileEntry { RelativePath = "a.txt" }],
        });

        BackupStore.Restore(batch);

        Assert.True(File.Exists(file));
        Assert.True(File.Exists(inFolder));
    }

    static DropAction Action(string id) => new()
    {
        Id = id, Title = "Fixture", Section = Sections.File, Run = (_, _) => Task.CompletedTask,
    };

    static async Task<string> Undo(string surface, Settings settings, BackupBatch batch)
    {
        if (surface == "window") return await UndoInWindow(settings, batch);
        if (surface == "mcp")
        {
            var request = new JsonObject
            {
                ["jsonrpc"] = "2.0", ["id"] = "undo", ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "ctxdrop_undo_backup", ["arguments"] = new JsonObject { ["id"] = batch.Id },
                    ["_meta"] = new JsonObject
                    {
                        ["io.modelcontextprotocol/protocolVersion"] = "2026-07-28",
                        ["io.modelcontextprotocol/clientCapabilities"] = new JsonObject(),
                    },
                },
            };
            using var input = new MemoryStream(Encoding.UTF8.GetBytes(request.ToJsonString() + "\n"));
            using var output = new MemoryStream();
            await McpServer.RunAsync(input, output, settings, CancellationToken.None);
            var text = Encoding.UTF8.GetString(output.ToArray());
            var result = JsonNode.Parse(text)!["result"]!;
            var failed = result["isError"]?.GetValue<bool>() == true;
            Assert.Equal(failed, text.Contains("restore_blocked"));
            return text;
        }
        string[] args = surface == "cli-undo" ? ["undo", batch.Id, "--json"] : ["backups", "restore", batch.Id, "--json"];
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var code = await Cli.RunAsync(args, stdout, stderr);
        var report = stdout.ToString() + stderr;
        Assert.Equal(code != Automation.ExitOk, report.Contains("restore_blocked"));
        return report;
    }

    static async Task<string> UndoInWindow(Settings settings, BackupBatch batch)
    {
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                using var form = new BackupsForm(settings, (_, page) => page.Buttons[0]) { Embedded = true };
                var list = form.Controls.OfType<ListBox>().Single();
                // This form has its own store so concurrent tests cannot shift the selected row.
                Assert.Equal(batch.Id, Assert.Single(BackupStore.List(settings)).Id);
                Assert.Single(list.Items.Cast<object>());
                Assert.Equal(0, list.SelectedIndex);
                var restore = form.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>()
                    .Single(button => button.Text == Loc.T("backups.restore", "&Restore"));
                restore.GetType().GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(restore, [EventArgs.Empty]);
                completion.SetResult(form.Controls.OfType<TextBox>().Single().Text);
            }
            catch (Exception error) { completion.SetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        var report = await completion.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(thread.Join(1000));
        return report;
    }
}
