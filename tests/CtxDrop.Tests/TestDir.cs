namespace CtxDrop.Tests;

/// <summary>A throwaway folder per test.</summary>
public sealed class TestDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ctxdrop-tests", Guid.NewGuid().ToString("N"));

    public TestDir() => Directory.CreateDirectory(Path);

    public string File(string relative, byte[] content)
    {
        var p = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllBytes(p, content);
        return p;
    }

    public string File(string relative, string text) => File(relative, System.Text.Encoding.UTF8.GetBytes(text));

    public string Png(string relative, int w, int h, Color? color = null)
    {
        using var bmp = new Bitmap(w, h);
        using (var g = Graphics.FromImage(bmp)) g.Clear(color ?? Color.CornflowerBlue);
        var p = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!);
        bmp.Save(p, System.Drawing.Imaging.ImageFormat.Png);
        return p;
    }

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public static class Make
{
    public static InputItem Item(string path, string baseDir)
    {
        var item = new InputItem { Path = path, BaseDir = baseDir, Size = new FileInfo(path).Length };
        Detector.Classify(item);
        return item;
    }

    // LoadFailed: never touch the real config. BackupDirectory: runs record undo batches —
    // keep them in the test temp area, never the developer's real backup store.
    public static Settings Settings() => new()
    {
        LoadFailed = true,
        BackupDirectory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ctxdrop-tests", "backups"),
    };

    public static IReadOnlyDictionary<string, string> NoParams { get; } = new Dictionary<string, string>();
}

/// <summary>Progress that records synchronously (Progress&lt;T&gt; posts to a sync context).</summary>
public sealed class Recorder : IProgress<double>
{
    public List<double> Values { get; } = [];
    public void Report(double value) { lock (Values) Values.Add(value); }
}
