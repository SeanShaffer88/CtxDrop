using System.Drawing;
using System.Drawing.Imaging;
using System.Text;

namespace CtxDrop.Tests;

/// <summary>
/// Batch work over large images: "Images to PDF" writes pages as they are made (PdfPageWriter), and
/// "Combine images" plans from headers and loads each photo already shrunk to the rectangle it fills.
/// </summary>
public class BatchImageTests
{
    static readonly List<DropAction> Actions = ActionRegistry.Create(Make.Settings());
    static DropAction A(string id) => Actions.Single(a => a.Id == id);

    static Task<JobResult> Run(string id, params InputItem[] items) =>
        new JobRunner(2).RunAsync(A(id), items, Make.NoParams, Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);

    [Fact]
    public void Streaming_pdf_writer_matches_the_buffered_one_byte_for_byte()
    {
        using var d = new TestDir();
        var pages = new List<PdfWriter.Page>();
        for (int i = 0; i < 3; i++)
        {
            var src = d.Png($"p{i}.png", 120 + i * 30, 90, Color.FromArgb(40 * i, 90, 160));
            using var bmp = new Bitmap(src);
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Jpeg);
            pages.Add(new PdfWriter.Page(ms.ToArray(), bmp.Width, bmp.Height, 96, 96));
        }
        byte[] buffered, streamed;
        using (var ms = new MemoryStream()) { PdfWriter.Write(ms, pages); buffered = ms.ToArray(); }
        using (var ms = new MemoryStream())
        {
            using var writer = new PdfPageWriter(ms, pages.Count);
            foreach (var p in pages) writer.AddPage(p);
            writer.Finish();
            streamed = ms.ToArray();
        }
        Assert.Equal(buffered, streamed);
    }

    [Fact]
    public async Task Images_to_pdf_from_several_large_images()
    {
        using var d = new TestDir();
        var items = new List<InputItem>();
        for (int i = 0; i < 5; i++)
            items.Add(Make.Item(d.Png($"big{i}.png", 3000, 2000, Color.FromArgb(30 * i, 80, 200)), d.Path));
        var r = await Run("image.pdf", [.. items]);
        Assert.Equal(JobStatus.Done, r.Status);
        var pdf = Path.Combine(d.Path, "big0_combined.pdf");
        Assert.Equal(pdf, r.Outputs.Single());

        var text = Encoding.Latin1.GetString(File.ReadAllBytes(pdf));
        Assert.StartsWith("%PDF-1.4", text);
        Assert.Contains("/Count 5", text);
        Assert.Equal(5, CountOf(text, "/Subtype /Image"));
        // Every xref entry points at its "n 0 obj" header.
        int start = int.Parse(text[(text.LastIndexOf("startxref\n", StringComparison.Ordinal) + 10)..].Split('\n')[0]);
        var lines = text[start..].Split('\n');
        Assert.Equal("xref", lines[0]);
        int count = int.Parse(lines[1].Split(' ')[1]);
        Assert.Equal(2 + 5 * 3 + 1, count);
        for (int i = 1; i < count; i++)
        {
            long off = long.Parse(lines[2 + i][..10]);
            Assert.StartsWith($"{i} 0 obj", text[(int)off..]);
        }
    }

    [Fact]
    public void Plan_grid_geometry()
    {
        // Six 400×200 photos in 320px cells: fitted to 320×160, centered vertically in each cell.
        var plan = PixelOps.PlanCombine(Enumerable.Repeat((400, 200), 6).ToList(), "grid", gap: 8);
        Assert.Equal((976, 648), (plan.Width, plan.Height));
        Assert.Equal(new Rectangle(0, 80, 320, 160), plan.Dests[0]);
        Assert.Equal(new Rectangle(328, 80, 320, 160), plan.Dests[1]);
        Assert.Equal(new Rectangle(0, 408, 320, 160), plan.Dests[3]);
    }

    [Fact]
    public void Plan_row_scales_down_past_the_side_cap()
    {
        // Two 6000×6000 squares side by side would be 12000 wide; the plan caps the canvas at 8000.
        var plan = PixelOps.PlanCombine([(6000, 6000), (6000, 6000)], "row");
        Assert.Equal((8000, 4000), (plan.Width, plan.Height));
        Assert.Equal(new Rectangle(4000, 0, 4000, 4000), plan.Dests[1]);
    }

    [Fact]
    public async Task Combine_of_several_large_images_makes_the_planned_sheet()
    {
        using var d = new TestDir();
        var items = new List<InputItem>();
        for (int i = 0; i < 6; i++)
            items.Add(Make.Item(d.Png($"big{i}.png", 2400, 1800, Color.FromArgb(200, 30 * i, 60)), d.Path));
        var r = await Run("image.combine", [.. items]);
        Assert.Equal(JobStatus.Done, r.Status);
        Assert.Equal("976×648", r.Message);
        using var bmp = new Bitmap(r.Outputs.Single());
        Assert.Equal((976, 648), (bmp.Width, bmp.Height));
    }

    [Fact]
    public async Task Header_probe_reads_size_without_decoding()
    {
        using var d = new TestDir();
        var path = d.Png("probe.png", 1234, 876, Color.Teal);
        var size = ImageOps.TryProbeSize(path);
        Assert.NotNull(size);
        Assert.Equal((1234, 876), size.Value);
        var settings = Make.Settings();
        var item = Make.Item(path, d.Path);
        var ctx = new JobContext
        {
            Items = [item], Params = Make.NoParams, Settings = settings, Tools = new Tools(null),
            Progress = new Recorder(), Planner = new OutputPlanner(settings),
        };
        var probed = await ImageOps.ProbeSizeAsync(ctx, item, CancellationToken.None);
        Assert.NotNull(probed);
        Assert.Equal((1234, 876), probed.Value);
        using var reduced = await ImageOps.LoadReducedAsync(ctx, item, CancellationToken.None, 320, 320);
        Assert.Equal((320, 227), (reduced.Width, reduced.Height));
    }

    static int CountOf(string s, string what)
    {
        int n = 0;
        for (int i = s.IndexOf(what, StringComparison.Ordinal); i >= 0; i = s.IndexOf(what, i + 1, StringComparison.Ordinal)) n++;
        return n;
    }
}
