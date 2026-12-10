using System.Formats.Tar;
using System.IO.Compression;

namespace CtxDrop.Tests;

/// <summary>
/// A file another program locks after the menu opened is left out of a .zip or .tar.gz instead of failing the
/// whole archive. (Files already locked when dropped are marked unreadable and never reach the action.)
/// </summary>
public class ArchiveLockTests
{
    static readonly List<DropAction> Actions = ActionRegistry.Create(Make.Settings());

    /// <summary>Detects the files first (as the menu does), then runs the action.</summary>
    static InputItem[] Detect(TestDir d, params string[] paths) => paths.Select(p => Make.Item(p, d.Path)).ToArray();

    static Task<JobResult> Run(string action, InputItem[] items) =>
        new JobRunner(2).RunAsync(Actions.Single(a => a.Id == action), items, Make.NoParams, Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);

    static List<(string Name, string Text)> Contents(string archive)
    {
        var list = new List<(string, string)>();
        if (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(archive);
            foreach (var e in zip.Entries)
            {
                using var r = new StreamReader(e.Open());
                list.Add((e.FullName, r.ReadToEnd()));
            }
        }
        else
        {
            using var fs = File.OpenRead(archive);
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            using var tar = new TarReader(gz);
            while (tar.GetNextEntry() is { } e)
            {
                using var r = new StreamReader(e.DataStream!);
                list.Add((e.Name, r.ReadToEnd()));
            }
        }
        return list;
    }

    [Theory]
    [InlineData("file.zip")]
    [InlineData("file.targz")]
    public async Task Locked_file_is_left_out_and_named(string action)
    {
        using var d = new TestDir();
        var locked = d.File("locked.txt", "secret");
        var ok = d.File("ok.txt", "hello");
        var items = Detect(d, locked, ok);
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var res = await Run(action, items);
            Assert.Equal(JobStatus.Done, res.Status);
            Assert.Contains("1 file → ", res.Message);
            Assert.EndsWith(" · 1 left out (in use or access denied): locked.txt", res.Message);
            Assert.Equal([("ok.txt", "hello")], Contents(res.Outputs[0]));
        }
    }

    [Theory]
    [InlineData("file.zip")]
    [InlineData("file.targz")]
    public async Task All_locked_fails_and_leaves_nothing(string action)
    {
        using var d = new TestDir();
        var a = d.File("a.txt", "1");
        var b = d.File("b.txt", "2");
        var items = Detect(d, a, b);
        using var la = new FileStream(a, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var lb = new FileStream(b, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var res = await Run(action, items);
        Assert.Equal(JobStatus.Failed, res.Status);
        Assert.Equal("CtxDrop cannot read any of the files (another program uses them, or access is denied): a.txt, b.txt", res.Message);
        Assert.Equal(["a.txt", "b.txt"], Directory.GetFiles(d.Path).Select(Path.GetFileName).Order());
    }

    [Theory]
    [InlineData("file.zip")]
    [InlineData("file.targz")]
    public async Task File_open_for_writing_elsewhere_is_still_archived(string action)
    {
        using var d = new TestDir();
        var log = d.File("app.log", "line 1\n");
        var other = d.File("other.txt", "x");
        using var writer = new FileStream(log, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        var res = await Run(action, Detect(d, log, other));
        Assert.Equal(JobStatus.Done, res.Status);
        Assert.DoesNotContain("left out", res.Message);
        Assert.Contains(("app.log", "line 1\n"), Contents(res.Outputs[0]));
    }

    [Theory]
    [InlineData("file.zip")]
    [InlineData("file.targz")]
    public async Task Modified_time_is_kept(string action)
    {
        using var d = new TestDir();
        var f = d.File("a.txt", "1");
        var g = d.File("b.txt", "2");
        var when = new DateTime(2020, 6, 15, 10, 30, 0, DateTimeKind.Local);
        File.SetLastWriteTime(f, when);
        var res = await Run(action, Detect(d, f, g));
        var archive = res.Outputs[0];
        DateTime got;
        if (action == "file.zip")
        {
            using var zip = ZipFile.OpenRead(archive);
            got = zip.GetEntry("a.txt")!.LastWriteTime.DateTime;
        }
        else
        {
            using var fs = File.OpenRead(archive);
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            using var tar = new TarReader(gz);
            got = tar.GetNextEntry()!.ModificationTime.LocalDateTime;
        }
        Assert.Equal(when, got);
    }
}
