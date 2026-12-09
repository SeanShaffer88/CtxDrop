using System.Drawing;
using System.IO.Compression;

namespace CtxDrop.Tests;

/// <summary>
/// Comic book archives (.cbz): natural page order, page extraction, and building a
/// comic from dropped images. No tool is involved; the runs are plain zip work.
/// </summary>
public class ComicTests
{
    static readonly List<DropAction> Actions = ActionRegistry.Create(Make.Settings());
    static DropAction A(string id) => Actions.Single(a => a.Id == id);

    static Task<JobResult> Run(string id, params InputItem[] items) =>
        new JobRunner(2).RunAsync(A(id), items, Make.NoParams, Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);

    static string Cbz(TestDir d, string name, params (string Entry, byte[] Bytes)[] entries)
    {
        var path = Path.Combine(d.Path, name);
        using (var fs = new FileStream(path, FileMode.CreateNew))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            foreach (var (entryName, bytes) in entries)
            {
                using var s = zip.CreateEntry(entryName).Open();
                s.Write(bytes, 0, bytes.Length);
            }
        return path;
    }

    [Theory]
    [InlineData("page9.jpg", "page10.jpg", -1)]
    [InlineData("page10.jpg", "page9.jpg", 1)]
    [InlineData("001.jpg", "002.jpg", -1)]
    [InlineData("a2.jpg", "a10.jpg", -1)]
    [InlineData("Page1.jpg", "page2.jpg", -1)] // the text part ignores case
    [InlineData("a01.jpg", "a1.jpg", -1)]      // same value, other padding: ordinal decides
    [InlineData("same.jpg", "same.jpg", 0)]
    public void Natural_order_compares_digit_runs_by_value(string a, string b, int sign) =>
        Assert.Equal(sign, Math.Sign(ComicArchive.CompareNatural(a, b)));

    [Theory]
    [InlineData("001.jpg", true)]
    [InlineData("page.PNG", true)]
    [InlineData("sub/dir/012.webp", true)]
    [InlineData("ComicInfo.xml", false)]
    [InlineData("__MACOSX/._001.jpg", false)] // a macOS resource fork is not a page
    [InlineData("._001.jpg", false)]
    [InlineData("folder/", false)]
    [InlineData("cover.ico", false)]
    public void IsPage_knows_a_page(string name, bool expected) =>
        Assert.Equal(expected, ComicArchive.IsPage(name));

    [Fact]
    public void Plan_orders_pages_naturally_and_counts_the_rest()
    {
        var (pages, skipped) = ComicArchive.Plan(
            ["010.jpg", "ComicInfo.xml", "002.jpg", "notes.txt", "001.jpg", "folder/", "__MACOSX/._001.jpg", "sub/003.png"]);
        Assert.Equal(["001.jpg", "002.jpg", "010.jpg", "sub/003.png"], pages);
        Assert.Equal(3, skipped); // ComicInfo.xml, notes.txt, and the resource fork; the folder entry is not a file
    }

    [Fact]
    public async Task Extract_writes_the_pages_and_counts_what_was_left_out()
    {
        using var d = new TestDir();
        var cbz = Cbz(d, "book.cbz",
            ("010.jpg", new byte[] { 10 }),
            ("ComicInfo.xml", new byte[] { 1 }),
            ("002.jpg", new byte[] { 2 }),
            ("readme.txt", new byte[] { 3 }),
            ("001.jpg", new byte[] { 1 }));
        var r = await Run("comic.extract", Make.Item(cbz, d.Path));
        Assert.True(r.Status == JobStatus.Done, $"expected Done, got {r.Status}: {r.Message}");
        var folder = Assert.Single(r.Outputs);
        Assert.Equal(Path.Combine(d.Path, "book_pages"), folder);
        Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(Path.Combine(folder, "001.jpg")));
        Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(Path.Combine(folder, "002.jpg")));
        Assert.Equal(new byte[] { 10 }, File.ReadAllBytes(Path.Combine(folder, "010.jpg")));
        Assert.Equal(3, Directory.GetFiles(folder).Length);
        Assert.Contains("2 left out", r.Message);
    }

    [Fact]
    public async Task Extract_with_no_pages_skips()
    {
        using var d = new TestDir();
        var cbz = Cbz(d, "empty.cbz",
            ("ComicInfo.xml", new byte[] { 1 }),
            ("notes.txt", new byte[] { 2 }));
        var r = await Run("comic.extract", Make.Item(cbz, d.Path));
        Assert.Equal(JobStatus.Skipped, r.Status);
        Assert.Empty(r.Outputs);
        Assert.Contains("No page images", r.Message);
    }

    [Fact]
    public async Task Build_writes_pages_in_drop_order_with_numbered_names()
    {
        using var d = new TestDir();
        var a = d.Png("a.png", 12, 9, Color.Red);
        var b = d.Png("b.png", 20, 7, Color.Blue);
        var c = d.Png("c.png", 6, 30, Color.Green);
        // Dropped b, a, c on purpose: the pages must follow the drop, not the names.
        var items = new[] { Make.Item(b, d.Path), Make.Item(a, d.Path), Make.Item(c, d.Path) };
        var r = await Run("comic.build", items);
        Assert.True(r.Status == JobStatus.Done, $"expected Done, got {r.Status}: {r.Message}");
        var cbz = Assert.Single(r.Outputs);
        Assert.EndsWith(".cbz", cbz);
        using var zip = ZipFile.OpenRead(cbz);
        Assert.Equal(["page-001.png", "page-002.png", "page-003.png"], zip.Entries.Select(e => e.FullName));
        var expected = new[] { b, a, c };
        for (int i = 0; i < expected.Length; i++)
        {
            using var s = zip.Entries[i].Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            Assert.Equal(File.ReadAllBytes(expected[i]), ms.ToArray());
        }
    }

    [Fact]
    public void Accepts_matrix()
    {
        using var d = new TestDir();
        var cbz = Make.Item(Cbz(d, "book.cbz", ("001.jpg", new byte[] { 1 })), d.Path);
        var zip = Make.Item(d.File("plain.zip", new byte[] { 1, 2 }), d.Path);
        var png = Make.Item(d.Png("page.png", 8, 8), d.Path);
        var txt = Make.Item(d.File("notes.txt", "hello"), d.Path);

        Assert.True(A("comic.extract").Accepts(cbz));
        Assert.False(A("comic.extract").Accepts(zip));
        Assert.False(A("comic.extract").Accepts(png));

        Assert.True(A("comic.build").Accepts(png));
        Assert.False(A("comic.build").Accepts(txt));
        Assert.False(A("comic.build").Accepts(cbz));
    }
}
