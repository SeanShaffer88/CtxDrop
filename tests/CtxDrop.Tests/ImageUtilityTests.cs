namespace CtxDrop.Tests;

public class ImageUtilityTests
{
    [Fact]
    public async Task Native_photo_details_exclude_unapproved_tags_without_ffmpeg()
    {
        using var directory = new TestDir();
        var path = directory.Png("photo.png", 16, 16);
        System.Drawing.Imaging.PropertyItem Property(int id, string value)
        {
            var item = (System.Drawing.Imaging.PropertyItem)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(System.Drawing.Imaging.PropertyItem));
            item.Id = id; item.Type = 2; item.Value = System.Text.Encoding.UTF8.GetBytes(value + "\0"); item.Len = item.Value.Length;
            return item;
        }
        var tiff = PhotoInfo.BuildTiff([Property(0x010F, "Fixture camera"), Property(0xA434, "Fixture lens"), Property(0x9003, "2026:01:02 03:04:05"), Property(0xA431, "Private serial")]);
        File.WriteAllBytes(path, PhotoInfo.PngWithExif(File.ReadAllBytes(path), tiff));
        var action = ActionRegistry.Create(Make.Settings()).Single(a => a.Id == "image.photo");
        var result = await new JobRunner(1).RunAsync(action, [Make.Item(path, directory.Path)], Make.NoParams, Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);
        Assert.Equal(JobStatus.Done, result.Status);
        var text = File.ReadAllText(Assert.Single(result.Outputs));
        Assert.Contains("Fixture camera", text); Assert.Contains("Fixture lens", text);
        Assert.DoesNotContain("Private serial", text);
    }

    [Fact]
    public void Filters_have_no_unchecked_user_syntax()
    {
        Assert.Equal("hflip,vflip", ImageUtilityOperations.Filter("rotate180", Make.NoParams));
        Assert.Contains("min(iw,ih*9/16)", ImageUtilityOperations.Filter("crop", new Dictionary<string, string> { ["aspect"] = "9:16" }));
        Assert.Throws<ToolException>(() => ImageUtilityOperations.Filter("blur", new Dictionary<string, string> { ["blur_strength"] = "1,scale=2:2" }));
        Assert.Throws<ToolException>(() => ImageUtilityOperations.Filter("adjust", new Dictionary<string, string> { ["brightness"] = "NaN" }));
    }
}
