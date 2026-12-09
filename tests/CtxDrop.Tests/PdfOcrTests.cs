using CtxDrop.Core;

namespace CtxDrop.Tests;

/// <summary>
/// doc.pdf.ocr: the plan level only — pdftoppm and Tesseract argument shapes, the
/// reading order of rendered pages, the join of the page texts, and the registry
/// surface. CI has neither tool, so the run itself stops at the pre-flight refusal,
/// which names the first missing tool.
/// </summary>
public class PdfOcrTests
{
    static DropAction A(string id) => ActionRegistry.Create(Make.Settings()).Single(a => a.Id == id);

    [Fact]
    public void Render_args_render_png_pages_at_300_dpi()
    {
        var args = PdfOcr.RenderArgs("in.pdf", "out/page");
        Assert.Equal(["-png", "-r", "300", "in.pdf", "out/page"], args);
    }

    [Fact]
    public void Ocr_args_read_one_page_with_the_chosen_language()
    {
        var args = PdfOcr.OcrArgs("page-1.png", "text0", "deu");
        Assert.Equal(["page-1.png", "text0", "-l", "deu"], args);
    }

    [Fact]
    public void Page_order_sorts_by_page_number_not_by_name()
    {
        var ordered = PdfOcr.PageOrder(["page-10.png", "page-2.png", "page-1.png"]);
        Assert.Equal(["page-1.png", "page-2.png", "page-10.png"], ordered);
    }

    [Fact]
    public void Page_order_reads_padded_numbers()
    {
        var ordered = PdfOcr.PageOrder(["page-010.png", "page-002.png", "page-001.png"]);
        Assert.Equal(["page-001.png", "page-002.png", "page-010.png"], ordered);
    }

    [Fact]
    public void Join_pages_trims_drops_empty_pages_and_separates_with_a_blank_line()
    {
        var joined = PdfOcr.JoinPages(["  first page \n", "", "  \n", "second page\n"]);
        Assert.Equal("first page\n\nsecond page", joined);
    }

    [Fact]
    public void Action_takes_pdfs_only_and_declares_poppler()
    {
        using var d = new TestDir();
        var action = A("doc.pdf.ocr");
        Assert.Equal(Capability.Poppler, action.RequiredCapability);
        Assert.True(action.Accepts(Make.Item(d.File("scan.pdf", "%PDF-1.4 stand-in"), d.Path)));
        Assert.False(action.Accepts(Make.Item(d.File("notes.txt", "text"), d.Path)));
    }

    [Fact]
    public void Language_param_matches_the_image_ocr_row()
    {
        var mine = A("doc.pdf.ocr").Params.Single();
        var theirs = A("image.ocr").Params.Single();
        Assert.Equal(theirs.Key, mine.Key);
        Assert.Equal(theirs.Kind, mine.Kind);
        Assert.Equal(theirs.Default, mine.Default);
        Assert.Equal(theirs.Choices, mine.Choices);
        Assert.Equal(theirs.ChoiceLabels, mine.ChoiceLabels);
    }

    [Fact]
    public async Task Run_without_poppler_fails_with_the_plain_tool_reason()
    {
        using var d = new TestDir();
        var settings = Make.Settings();
        if (ToolResolver.Resolve(Capability.Poppler, settings) is not null) return; // the refusal needs Poppler absent
        var item = Make.Item(d.File("scan.pdf", "%PDF-1.4 stand-in"), d.Path);

        var r = await new JobRunner(1).RunAsync(A("doc.pdf.ocr"), [item], Make.NoParams, settings,
            new Tools(null), new Recorder(), CancellationToken.None);

        Assert.Equal(JobStatus.Failed, r.Status);
        Assert.Contains("Poppler", r.Message);
    }
}
