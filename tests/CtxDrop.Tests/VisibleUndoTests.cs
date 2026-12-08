using System.Text.Json.Nodes;
using CtxDrop.Core;

namespace CtxDrop.Tests;

/// <summary>
/// Batch A: undo the user can see. The backup operations behind the MCP tools and the
/// Backups window return the right shapes and do the right things, and the media check
/// stays safe when its tool is broken.
/// </summary>
public class VisibleUndoTests
{
    static Settings SettingsFor(TestDir d)
    {
        var settings = Make.Settings();
        settings.BackupDirectory = Path.Combine(d.Path, "backups"); // own root: test classes run in parallel
        return settings;
    }

    static async Task<(Settings Settings, string Output)> RunOnce(TestDir d)
    {
        var settings = SettingsFor(d);
        var item = Make.Item(d.Png("pic.png", 40, 30), d.Path);
        var r = await new JobRunner(2).RunAsync(
            ActionRegistry.Create(settings).Single(a => a.Id == "image.jpg"),
            [item], Make.NoParams, settings, new Tools(null), new Recorder(), CancellationToken.None);
        Assert.Equal(JobStatus.Done, r.Status);
        return (settings, r.Outputs.Single());
    }

    [Fact]
    public async Task Backups_list_restore_delete_flow()
    {
        using var d = new TestDir();
        var (settings, output) = await RunOnce(d);
        Assert.True(File.Exists(output));

        var list = Automation.BackupsList(settings);
        var batches = list["batches"]!.AsArray();
        var batch = batches.Single()!.AsObject();
        Assert.Equal("image.jpg", (string?)batch["action"]);
        Assert.Equal("completed", (string?)batch["status"]);
        var id = (string)batch["id"]!;

        var restored = Automation.BackupRestore(settings, id);
        Assert.True((bool)restored["ok"]!);
        Assert.False(File.Exists(output)); // undo removed what the run made

        var after = Automation.BackupsList(settings)["batches"]!.AsArray();
        Assert.Equal("undone", (string?)after.Single()!.AsObject()["status"]);

        Automation.BackupDelete(settings, id);
        Assert.Empty(Automation.BackupsList(settings)["batches"]!.AsArray());
    }

    [Fact]
    public void Backup_restore_and_delete_reject_an_unknown_id()
    {
        using var d = new TestDir();
        var settings = SettingsFor(d);
        Assert.Throws<AutomationException>(() => Automation.BackupRestore(settings, "no-such-batch"));
        Assert.Throws<AutomationException>(() => Automation.BackupDelete(settings, "no-such-batch"));
    }

    [Fact]
    public async Task Media_verify_survives_a_broken_ffmpeg_path()
    {
        using var d = new TestDir();
        var media = d.File("clip.mp4", [0, 0, 0, 24, 0x66, 0x74, 0x79, 0x70, 1, 2, 3]);
        var target = new OutputTarget { FinalPath = media, TempPath = media };

        // The tool path points at nothing: the check must quietly stand down, not fail the run.
        var problem = await OutputVerifier.VerifyAsync(target, new Tools(Path.Combine(d.Path, "no-ffmpeg.exe")), CancellationToken.None);

        Assert.Null(problem);
    }

    [Fact]
    public void Full_decode_cap_is_a_real_size()
    {
        Assert.Equal(256L * 1024 * 1024, OutputVerifier.FullDecodeCapBytes);
    }
}
