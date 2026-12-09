using System.IO.Compression;
using System.Text;

namespace CtxDrop.Tests;

/// <summary>
/// The ebook actions: cover extraction from a synthetic EPUB (managed code, so the
/// whole run is proven here), the metadata value rule, and the Calibre argument
/// shapes. Calibre is not in CI, so convert and metadata runs are proven at the
/// plan level — the same level the video join is proven at.
/// </summary>
public class EbookTests
{
    static readonly List<DropAction> Actions = ActionRegistry.Create(Make.Settings());
    static DropAction A(string id) => Actions.Single(a => a.Id == id);

    const string Container = """
        <?xml version="1.0" encoding="UTF-8"?>
        <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
          <rootfiles><rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml"/></rootfiles>
        </container>
        """;

    const string OpfMarkedCover = """
        <?xml version="1.0" encoding="UTF-8"?>
        <package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="bookid">
          <manifest>
            <item id="cover" href="images/cover.jpg" media-type="image/jpeg" properties="cover-image"/>
            <item id="fig" href="images/fig.png" media-type="image/png"/>
            <item id="ch1" href="ch1.xhtml" media-type="application/xhtml+xml"/>
          </manifest>
        </package>
        """;

    const string OpfMetaCover = """
        <?xml version="1.0" encoding="UTF-8"?>
        <package xmlns="http://www.idpf.org/2007/opf" version="2.0" unique-identifier="bookid">
          <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
            <meta name="cover" content="coverimg"/>
          </metadata>
          <manifest>
            <item id="coverimg" href="pics/front.png" media-type="image/png"/>
            <item id="ch1" href="ch1.xhtml" media-type="application/xhtml+xml"/>
          </manifest>
        </package>
        """;

    const string OpfIdCover = """
        <?xml version="1.0" encoding="UTF-8"?>
        <package xmlns="http://www.idpf.org/2007/opf" version="2.0" unique-identifier="bookid">
          <manifest>
            <item id="cover" href="art/front.jpg" media-type="image/jpeg"/>
            <item id="ch1" href="ch1.xhtml" media-type="application/xhtml+xml"/>
          </manifest>
        </package>
        """;

    const string OpfNoCover = """
        <?xml version="1.0" encoding="UTF-8"?>
        <package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="bookid">
          <manifest>
            <item id="fig1" href="images/fig1.png" media-type="image/png"/>
            <item id="ch1" href="ch1.xhtml" media-type="application/xhtml+xml"/>
          </manifest>
        </package>
        """;

    static string WriteEpub(TestDir d, string name, string opf, params (string Entry, byte[] Data)[] files)
    {
        var path = Path.Combine(d.Path, name);
        using var fs = new FileStream(path, FileMode.CreateNew);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        void Add(string entry, byte[] data)
        {
            var e = zip.CreateEntry(entry);
            using var s = e.Open();
            s.Write(data, 0, data.Length);
        }
        Add("META-INF/container.xml", Encoding.UTF8.GetBytes(Container));
        Add("OEBPS/content.opf", Encoding.UTF8.GetBytes(opf));
        foreach (var (entry, data) in files) Add(entry, data);
        return path;
    }

    static byte[] ImageBytes(System.Drawing.Imaging.ImageFormat format)
    {
        using var bmp = new Bitmap(6, 4);
        using var ms = new MemoryStream();
        bmp.Save(ms, format);
        return ms.ToArray();
    }

    static EpubCover.Cover? FindCover(string epubPath)
    {
        using var zip = ZipFile.OpenRead(epubPath);
        return EpubCover.FindCover(zip);
    }

    // ---------- cover: finding ----------

    [Fact]
    public void Cover_prefers_the_item_marked_as_the_cover_image()
    {
        using var d = new TestDir();
        var book = WriteEpub(d, "book.epub", OpfMarkedCover,
            ("OEBPS/images/cover.jpg", ImageBytes(System.Drawing.Imaging.ImageFormat.Jpeg)),
            ("OEBPS/images/fig.png", ImageBytes(System.Drawing.Imaging.ImageFormat.Png)));

        var cover = FindCover(book);

        Assert.NotNull(cover);
        Assert.Equal("OEBPS/images/cover.jpg", cover.EntryPath);
        Assert.Equal(".jpg", cover.Extension);
    }

    [Fact]
    public void Cover_reads_the_epub2_meta_tag()
    {
        using var d = new TestDir();
        var book = WriteEpub(d, "book.epub", OpfMetaCover,
            ("OEBPS/pics/front.png", ImageBytes(System.Drawing.Imaging.ImageFormat.Png)));

        var cover = FindCover(book);

        Assert.NotNull(cover);
        Assert.Equal("OEBPS/pics/front.png", cover.EntryPath);
        Assert.Equal(".png", cover.Extension);
    }

    [Fact]
    public void Cover_falls_back_to_the_cover_id()
    {
        using var d = new TestDir();
        var book = WriteEpub(d, "book.epub", OpfIdCover,
            ("OEBPS/art/front.jpg", ImageBytes(System.Drawing.Imaging.ImageFormat.Jpeg)));

        var cover = FindCover(book);

        Assert.NotNull(cover);
        Assert.Equal("OEBPS/art/front.jpg", cover.EntryPath);
    }

    [Fact]
    public void Cover_is_null_when_the_book_names_none()
    {
        using var d = new TestDir();
        var book = WriteEpub(d, "book.epub", OpfNoCover,
            ("OEBPS/images/fig1.png", ImageBytes(System.Drawing.Imaging.ImageFormat.Png)));

        Assert.Null(FindCover(book));
    }

    // ---------- cover: the run ----------

    static Task<JobResult> Run(DropAction a, params InputItem[] items) =>
        new JobRunner(2).RunAsync(a, items, Make.NoParams, Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);

    [Fact]
    public async Task Cover_run_writes_the_cover_beside_the_book()
    {
        using var d = new TestDir();
        var jpeg = ImageBytes(System.Drawing.Imaging.ImageFormat.Jpeg);
        var book = WriteEpub(d, "novel.epub", OpfMarkedCover,
            ("OEBPS/images/cover.jpg", jpeg),
            ("OEBPS/images/fig.png", ImageBytes(System.Drawing.Imaging.ImageFormat.Png)));

        var r = await Run(A("ebook.cover"), Make.Item(book, d.Path));

        Assert.Equal(JobStatus.Done, r.Status);
        var output = Assert.Single(r.Outputs);
        Assert.Equal(Path.Combine(d.Path, "novel_cover.jpg"), output);
        Assert.Equal(jpeg, File.ReadAllBytes(output));
    }

    [Fact]
    public async Task Cover_run_skips_a_book_with_no_cover()
    {
        using var d = new TestDir();
        var book = WriteEpub(d, "plain.epub", OpfNoCover,
            ("OEBPS/images/fig1.png", ImageBytes(System.Drawing.Imaging.ImageFormat.Png)));

        var r = await Run(A("ebook.cover"), Make.Item(book, d.Path));

        Assert.Equal(JobStatus.Skipped, r.Status);
        Assert.Empty(r.Outputs);
    }

    // ---------- metadata ----------

    [Fact]
    public async Task Meta_with_neither_value_skips()
    {
        using var d = new TestDir();
        var book = WriteEpub(d, "book.epub", OpfNoCover);
        var settings = Make.Settings();
        var ctx = new JobContext
        {
            Items = [Make.Item(book, d.Path)], Params = Make.NoParams, Settings = settings,
            Tools = new Tools(null), Progress = new Recorder(), Planner = new OutputPlanner(settings),
        };

        await Handlers.SetEbookMeta(ctx, CancellationToken.None);

        Assert.True(ctx.Skipped);
    }

    [Fact]
    public void Meta_args_carry_only_the_values_given()
    {
        Assert.Equal(["book.epub", "--title", "Dune"], Handlers.EbookMetaArgs("book.epub", "Dune", ""));
        Assert.Equal(["book.epub", "--authors", "Frank Herbert"], Handlers.EbookMetaArgs("book.epub", "", "Frank Herbert"));
        Assert.Equal(["book.epub", "--title", "Dune", "--authors", "Frank Herbert"], Handlers.EbookMetaArgs("book.epub", "Dune", "Frank Herbert"));
    }

    // ---------- convert ----------

    [Fact]
    public void Convert_args_are_input_then_output() =>
        Assert.Equal(["in.epub", "out.mobi"], Handlers.EbookConvertArgs("in.epub", "out.mobi"));

    // ---------- registry surface ----------

    [Fact]
    public void Registry_offers_the_ebook_actions_for_ebook_files()
    {
        using var d = new TestDir();
        var epub = Make.Item(WriteEpub(d, "a.epub", OpfNoCover), d.Path);
        var mobi = Make.Item(d.File("b.mobi", "mobi"), d.Path);
        var azw3 = Make.Item(d.File("c.azw3", "azw3"), d.Path);
        var fb2 = Make.Item(d.File("d.fb2", "<FictionBook/>"), d.Path);
        var pdf = Make.Item(d.File("e.pdf", "%PDF-1.4 fake"), d.Path);

        foreach (var book in new[] { epub, mobi, azw3, fb2 })
        {
            Assert.True(A("ebook.convert").Accepts(book), book.Name);
            Assert.True(A("ebook.meta").Accepts(book), book.Name);
        }
        Assert.True(A("ebook.cover").Accepts(epub));
        Assert.False(A("ebook.cover").Accepts(mobi));
        Assert.False(A("ebook.convert").Accepts(pdf));
        Assert.False(A("ebook.meta").Accepts(pdf));
        Assert.False(A("ebook.cover").Accepts(pdf));

        var format = A("ebook.convert").Params.Single(p => p.Key == "bookformat");
        Assert.Equal("epub", format.Default);
        Assert.Equal(["epub", "mobi", "azw3", "pdf", "txt"], format.Choices!);
        Assert.Equal(Capability.Calibre, A("ebook.convert").RequiredCapability);
        Assert.Equal(Capability.Calibre, A("ebook.meta").RequiredCapability);
        Assert.Equal(Capability.None, A("ebook.cover").RequiredCapability);
    }
}
