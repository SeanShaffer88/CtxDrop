using System.Drawing.Imaging;

namespace CtxDrop.Tests;

public class ImageOrientationActionsTests
{
    [Theory]
    [InlineData("image.rot180", "sample_rotated180.png", 2, 1)]
    [InlineData("image.flipv", "sample_flipped_vertical.png", 0, 1)]
    public async Task Maps_pixels_correctly_and_writes_a_numbered_copy(
        string id, string plannedName, int markedX, int markedY)
    {
        using var d = new TestDir();
        var input = Path.Combine(d.Path, "sample.png");
        var mark = Color.FromArgb(127, 32, 64, 96);
        using (var bmp = new Bitmap(3, 2, PixelFormat.Format32bppArgb))
        {
            bmp.SetPixel(0, 0, mark);
            bmp.Save(input, ImageFormat.Png);
        }
        var original = File.ReadAllBytes(input);
        var existing = d.File(plannedName, "Keep this existing file.");
        var settings = Make.Settings();
        var item = Make.Item(input, d.Path);
        var action = ActionRegistry.Create(settings).Single(a => a.Id == id);
        Assert.True(action.Accepts(item));
        Assert.False(action.NeedsFfmpeg(item));
        Dictionary<string, string> options = [];
        var planned = action.PlannedOutput!(item, options);
        Assert.NotNull(planned);
        var preview = new OutputPlanner(settings).PreviewPath(d.Path, planned.Value);
        Assert.False(File.Exists(preview));

        var result = await new JobRunner(1).RunAsync(action, [item], options,
            settings, new Tools(null), new Recorder(), CancellationToken.None);

        Assert.Equal(JobStatus.Done, result.Status);
        Assert.Equal(preview, result.Outputs.Single());
        using var output = new Bitmap(preview);
        Assert.Equal(3, output.Width);
        Assert.Equal(2, output.Height);
        Assert.Equal(mark.A, output.GetPixel(markedX, markedY).A);
        Assert.InRange(Math.Abs(mark.R - output.GetPixel(markedX, markedY).R), 0, 2);
        Assert.Equal(0, output.GetPixel(0, 0).A);
        Assert.Equal("Keep this existing file.", File.ReadAllText(existing));
        Assert.Equal(original, File.ReadAllBytes(input));
    }
}
