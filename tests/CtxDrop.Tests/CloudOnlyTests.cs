namespace CtxDrop.Tests;

/// <summary>Online-only cloud files are classified from their name, without being opened (which would download them).</summary>
public class CloudOnlyTests
{
    static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];

    static InputItem Item(string path) => new() { Path = path, BaseDir = Path.GetDirectoryName(path)!, Size = new FileInfo(path).Length };

    [Fact]
    public void Offline_file_is_judged_by_its_name_not_its_content()
    {
        using var d = new TestDir();
        var path = d.File("notes.txt", PngBytes); // content says PNG, name says text

        var local = Item(path);
        Detector.Classify(local);
        Assert.Equal(FileKind.Image, local.Kind); // a local file is read: content wins
        Assert.False(local.CloudOnly);

        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Offline);
        try
        {
            var cloud = Item(path);
            Detector.Classify(cloud);
            Assert.True(cloud.CloudOnly);
            Assert.Equal(FileKind.Text, cloud.Kind); // never opened, so only the name was used
            Assert.False(cloud.Readable);             // no action opens it: CtxDrop works offline only
            Assert.EndsWith(Detector.NotOnThisComputer, cloud.Note);
        }
        finally { File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.Offline); }
    }

    [Fact]
    public async Task A_run_refuses_a_file_that_is_not_on_this_computer()
    {
        using var d = new TestDir();
        var path = d.File("notes.txt", "text");
        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Offline);
        try
        {
            var item = Item(path);
            Detector.Classify(item);
            var hash = ActionRegistry.Create(Make.Settings()).Single(a => a.Id == "file.hash");

            var result = await new JobRunner(1).RunAsync(hash, [item], Make.NoParams, Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);

            Assert.Equal(JobStatus.Failed, result.Status);
            Assert.Contains(Detector.NotOnThisComputer, result.Message);
        }
        finally { File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.Offline); }
    }

    [Fact]
    public void Unknown_extension_becomes_other()
    {
        using var d = new TestDir();
        var path = d.File("blob.xyz", PngBytes);
        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Offline);
        try
        {
            var item = Item(path);
            Detector.Classify(item);
            Assert.Equal((FileKind.Other, "xyz"), (item.Kind, item.Format));
        }
        finally { File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.Offline); }
    }

    [Theory]
    [InlineData(0x1000, true)]      // offline
    [InlineData(0x40000, true)]     // recall on open
    [InlineData(0x400000, true)]    // recall on data access (OneDrive "online-only")
    [InlineData(0x400020, true)]    // ...with Archive
    [InlineData(0x20, false)]       // archive only
    [InlineData(0x80000, false)]    // pinned ("always keep on this device")
    public void Attribute_flags(int attrs, bool cloud) => Assert.Equal(cloud, Detector.IsCloudOnly((FileAttributes)attrs));
}
