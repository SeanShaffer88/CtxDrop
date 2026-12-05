using System.Diagnostics;

namespace CtxDrop.Tests;

/// <summary>Startup cleanup of CtxDrop's own temp leftovers.</summary>
public class TempSweeperTests
{
    static readonly DateTime Now = new(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);

    static void Age(string path, TimeSpan age)
    {
        if (Directory.Exists(path)) Directory.SetLastWriteTimeUtc(path, Now - age);
        else File.SetLastWriteTimeUtc(path, Now - age);
    }

    [Fact]
    public void Removes_only_old_ctxdrop_leftovers()
    {
        using var d = new TestDir();
        var temp = Path.Combine(d.Path, "temp");
        var tools = Path.Combine(d.Path, "tools");
        var old = TimeSpan.FromDays(2);

        var decoded = d.File(@"temp\CtxDrop\abc.png", "x");
        var fresh = d.File(@"temp\CtxDrop\new.png", "x");
        d.File(@"temp\ctxdrop-office-0123456789\input.docx", "doc");
        var office = Path.Combine(temp, "ctxdrop-office-0123456789");
        var otherApp = d.File(@"temp\someone-else\file.tmp", "x");
        var download = d.File(@"tools\ffmpeg-1234.download", "zip");
        var partialExe = d.File(@"tools\ffmpeg.exe.partial", "exe");
        var ffmpeg = d.File(@"tools\ffmpeg.exe", "exe");

        foreach (var p in new[] { decoded, office, otherApp, download, partialExe, ffmpeg, Path.GetDirectoryName(otherApp)! }) Age(p, old);
        Age(fresh, TimeSpan.FromHours(1));

        Assert.Equal(4, TempSweeper.Sweep(Now, temp, tools));
        Assert.False(File.Exists(decoded));
        Assert.False(Directory.Exists(office));
        Assert.False(File.Exists(download));
        Assert.False(File.Exists(partialExe));
        Assert.True(File.Exists(fresh));      // may belong to a job running now
        Assert.True(File.Exists(otherApp));   // not ours
        Assert.True(File.Exists(ffmpeg));     // the installed tool
    }

    [Fact]
    public void Missing_folders_are_fine()
    {
        using var d = new TestDir();
        Assert.Equal(0, TempSweeper.Sweep(Now, Path.Combine(d.Path, "nope"), Path.Combine(d.Path, "nope2")));
    }

    [Fact]
    public void Links_are_never_followed()
    {
        using var d = new TestDir();
        var temp = Path.Combine(d.Path, "temp");
        var target = d.File(@"precious\keep.txt", "keep");
        Directory.CreateDirectory(temp);
        var link = Path.Combine(temp, "ctxdrop-office-link");
        // A junction: unlike a symbolic link, it needs no special rights to create.
        using (var p = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, Path.GetDirectoryName(target)!])
               { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!)
            p.WaitForExit();
        Assert.True(Directory.Exists(link));
        Assert.Equal(0, TempSweeper.Sweep(Now.AddYears(10), temp, d.Path));
        Assert.True(File.Exists(target));
    }
}
