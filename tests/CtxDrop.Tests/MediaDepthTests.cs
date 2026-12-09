namespace CtxDrop.Tests;

/// <summary>The v0.8.0 per-type depth slice: the new rows are registered in the right
/// sections, Poppler sibling tools resolve beside the main tool, and merging refuses
/// a single PDF before any tool is needed.</summary>
public class MediaDepthTests
{
    static readonly List<DropAction> Actions = ActionRegistry.Create(Make.Settings());
    static DropAction A(string id) => Actions.Single(a => a.Id == id);

    [Theory]
    [InlineData("audio.volume", "Audio")]
    [InlineData("image.avif", "Image")]
    [InlineData("video.speed", "Video")]
    [InlineData("doc.pdf.images", "Document")]
    [InlineData("doc.pdf.split", "Document")]
    [InlineData("doc.pdf.merge", "Document")]
    public void New_depth_actions_are_registered(string id, string section)
    {
        Assert.Equal(section, A(id).Section);
    }

    [Fact]
    public void Poppler_rows_name_their_sibling_executable()
    {
        Assert.Equal("pdftoppm.exe", A("doc.pdf.images").Descriptor!.ExeName);
        Assert.Equal("pdfseparate.exe", A("doc.pdf.split").Descriptor!.ExeName);
        Assert.Null(A("doc.pdftotext").Descriptor!.ExeName);
    }

    [Fact]
    public void Sibling_tools_resolve_beside_the_main_tool()
    {
        using var d = new TestDir();
        var main = d.File("pdftotext.exe", "fake");
        var sibling = d.File("pdfunite.exe", "fake");
        var settings = Make.Settings();
        settings.DependencyPaths["poppler"] = main;

        Assert.Equal(sibling, ToolResolver.ResolveSibling(Capability.Poppler, settings, "pdfunite.exe"));
        Assert.Null(ToolResolver.ResolveSibling(Capability.Poppler, settings, "pdfmissing.exe"));
    }

    [Fact]
    public async Task Merging_one_pdf_is_refused_by_the_selection_rule()
    {
        using var d = new TestDir();
        var settings = Make.Settings();
        settings.BackupDirectory = Path.Combine(d.Path, "backups");
        var item = Make.Item(d.File("one.pdf", "%PDF-1.4 fake"), d.Path);

        var r = await new JobRunner(1).RunAsync(A("doc.pdf.merge"), [item], Make.NoParams,
            settings, new Tools(null), new Recorder(), CancellationToken.None);

        Assert.Equal(JobStatus.Failed, r.Status);
        Assert.Contains("at least 2", r.Message);
    }

    [Fact]
    public void Speed_arguments_scale_timestamps_and_tempo_together()
    {
        var args = FfArgs.Speed("in.mp4", "out.mp4", 2.0);
        Assert.Contains("setpts=0.5*PTS", args);
        Assert.Contains("atempo=2", args);
    }
}
