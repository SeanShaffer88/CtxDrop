using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using System.Security.Cryptography;
using System.Globalization;

namespace CtxDrop.Tests;

public class PdfUtilityTests
{
    [Theory]
    [InlineData("doc.pdf.encrypt", "new_password_file")]
    [InlineData("doc.pdf.decrypt", "password_file")]
    public void Password_actions_require_private_input_for_each_run(string id, string key)
    {
        var action = ActionRegistry.Create(Make.Settings()).Single(a => a.Id == id);
        var parameter = Assert.Single(action.Params, p => p.Key == key);
        Assert.True(parameter.Sensitive); Assert.False(parameter.Optional); Assert.Empty(parameter.Default);
        Assert.Throws<AutomationException>(() => Automation.ResolveParams(action, Make.NoParams));
    }

    static T InvariantFixture<T>(Func<T> create)
    {
        var previous = CultureInfo.CurrentCulture;
        try { CultureInfo.CurrentCulture = CultureInfo.InvariantCulture; return create(); }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    static string Fixture(TestDir directory, int count = 3, DateTime? created = null) => InvariantFixture(() =>
    {
        string path = Path.Combine(directory.Path, "original.pdf");
        using var document = new PdfDocument();
        for (int i = 1; i <= count; i++)
        {
            var page = document.AddPage(); page.Width = XUnit.FromPoint(i * 100); page.Height = XUnit.FromPoint(400);
            using var graphics = XGraphics.FromPdfPage(page); graphics.DrawRectangle(XBrushes.Blue, 10, 10, 20, 20);
        }
        document.Info.Title = "Original title";
        document.Info.CreationDate = created ?? new DateTime(2020, 6, 1, 12, 34, 56, DateTimeKind.Utc);
        document.Save(path);
        return path;
    });

    [Theory]
    [InlineData("", 2020)]
    [InlineData("en-US", 2020)]
    [InlineData("ar-SA", 1800)]
    [InlineData("ar-SA", 2020)]
    [InlineData("de-DE", 2020)]
    [InlineData("tr-TR", 2020)]
    public void Pdf_dates_use_Gregorian_io_and_restore_the_callers_culture(string culture, int year)
    {
        var previous = CultureInfo.CurrentCulture;
        var ui = CultureInfo.CurrentUICulture;
        var defaultCulture = CultureInfo.DefaultThreadCurrentCulture;
        var defaultUi = CultureInfo.DefaultThreadCurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            var caller = CultureInfo.CurrentCulture;
            void AssertAmbient()
            {
                Assert.Same(caller, CultureInfo.CurrentCulture);
                Assert.Same(ui, CultureInfo.CurrentUICulture);
                Assert.Same(defaultCulture, CultureInfo.DefaultThreadCurrentCulture);
                Assert.Same(defaultUi, CultureInfo.DefaultThreadCurrentUICulture);
            }
            using var directory = new TestDir();
            string source = Fixture(directory, 1, new DateTime(year, 6, 1, 12, 34, 56, DateTimeKind.Utc));
            var sourceHash = SHA256.HashData(File.ReadAllBytes(source));
            var originalDate = InvariantFixture(() => { using var doc = PdfReader.Open(source); return doc.Info.CreationDate; });
            Assert.Equal(year, originalDate.Year);
            AssertAmbient();
            Assert.Equal(1, PdfUtilities.ValidateInput(source, null));
            AssertAmbient();
            string output = Path.Combine(directory.Path, "culture-copy.pdf");
            PdfUtilities.Edit(source, output, "metadata", new Dictionary<string, string> { ["title"] = "Gregorian metadata" });
            AssertAmbient();
            var savedDate = InvariantFixture(() =>
            {
                using var doc = PdfReader.Open(output);
                var metadata = doc.Internals.Catalog.Elements.GetDictionary("/Metadata");
                Assert.NotNull(metadata);
                var xmp = System.Xml.Linq.XDocument.Parse(System.Text.Encoding.UTF8.GetString(metadata.Stream.UnfilteredValue));
                var created = Assert.Single(xmp.Descendants(System.Xml.Linq.XName.Get("CreateDate", "http://ns.adobe.com/xap/1.0/"))).Value;
                Assert.StartsWith(year.ToString(CultureInfo.InvariantCulture) + "-06-01T", created);
                return doc.Info.CreationDate;
            });
            Assert.Equal(originalDate, savedDate);
            Assert.Equal(year, savedDate.Year);
            Assert.Throws<ArgumentException>(() => PdfUtilities.Edit(source, Path.Combine(directory.Path, "unknown.pdf"), "unknown", Make.NoParams));
            AssertAmbient();
            string invalid = directory.File("invalid.pdf", "not a PDF");
            Assert.Throws<InvalidDataException>(() => PdfUtilities.ValidateInput(invalid, null));
            AssertAmbient();
            Assert.Equal(sourceHash, SHA256.HashData(File.ReadAllBytes(source)));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Fact]
    public void Page_operations_preserve_original_and_reorder_without_dropping_pages()
    {
        using var directory = new TestDir();
        string source = Fixture(directory); var hash = SHA256.HashData(File.ReadAllBytes(source));
        string reordered = Path.Combine(directory.Path, "order.pdf");
        PdfUtilities.Edit(source, reordered, "reorder", new Dictionary<string, string> { ["pages"] = "3,1" });
        using (var doc = PdfReader.Open(reordered)) Assert.Equal([300d, 100d, 200d], doc.Pages.Cast<PdfPage>().Select(p => p.Width.Point));
        string deleted = Path.Combine(directory.Path, "delete.pdf");
        PdfUtilities.Edit(source, deleted, "delete", new Dictionary<string, string> { ["pages"] = "2" });
        using (var doc = PdfReader.Open(deleted)) Assert.Equal([100d, 300d], doc.Pages.Cast<PdfPage>().Select(p => p.Width.Point));
        string rotated = Path.Combine(directory.Path, "rotate.pdf");
        PdfUtilities.Edit(source, rotated, "rotate", new Dictionary<string, string> { ["pages"] = "2", ["degrees"] = "90" });
        using (var doc = PdfReader.Open(rotated)) Assert.Equal([0, 90, 0], doc.Pages.Cast<PdfPage>().Select(p => p.Rotate));
        Assert.Equal(hash, SHA256.HashData(File.ReadAllBytes(source)));
    }

    [Fact]
    public void Password_files_encrypt_and_decrypt_without_plaintext_in_the_pdf()
    {
        using var directory = new TestDir(); string source = Fixture(directory, 1);
        const string password = "fixture-private-value";
        var privateFile = directory.File("private.txt", password + "\r\n");
        string encrypted = Path.Combine(directory.Path, "encrypted.pdf");
        PdfUtilities.Edit(source, encrypted, "encrypt", new Dictionary<string, string> { ["new_password_file"] = privateFile });
        Assert.Throws<PdfReaderException>(() => PdfReader.Open(encrypted));
        Assert.Throws<PdfReaderException>(() => PdfReader.Open(encrypted, "wrong-fixture-value"));
        using (var doc = PdfReader.Open(encrypted, password)) Assert.Equal(1, doc.PageCount);
        var bytes = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(encrypted));
        Assert.Contains("/Encrypt", bytes);
        Assert.DoesNotContain(password, bytes);
        string decrypted = Path.Combine(directory.Path, "unlocked.pdf");
        PdfUtilities.Edit(encrypted, decrypted, "decrypt", new Dictionary<string, string> { ["password_file"] = privateFile });
        using var opened = PdfReader.Open(decrypted); Assert.False(opened.SecuritySettings.IsEncrypted);
    }

    [Fact]
    public void User_password_does_not_bypass_owner_edit_restrictions()
    {
        using var directory = new TestDir();
        string source = Path.Combine(directory.Path, "restricted.pdf");
        InvariantFixture(() =>
        {
            using var doc = new PdfDocument();
            doc.AddPage(); doc.SecuritySettings.UserPassword = "read-only"; doc.SecuritySettings.OwnerPassword = "owner-only";
            doc.SecuritySettings.PermitModifyDocument = false; doc.SecurityHandler.SetEncryptionToV5(); doc.Save(source);
            return true;
        });
        string file = directory.File("reader.txt", "read-only"); string output = Path.Combine(directory.Path, "denied.pdf");
        Assert.Throws<InvalidDataException>(() => PdfUtilities.Edit(source, output, "metadata", new Dictionary<string, string> { ["password_file"] = file, ["title"] = "Changed" }));
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Metadata_and_png_watermark_round_trip()
    {
        using var directory = new TestDir(); string source = Fixture(directory, 1);
        string metadata = Path.Combine(directory.Path, "metadata.pdf");
        PdfUtilities.Edit(source, metadata, "metadata", new Dictionary<string, string> { ["title"] = "New title", ["author"] = "Fixture author" });
        using (var doc = PdfReader.Open(metadata)) { Assert.Equal("New title", doc.Info.Title); Assert.Equal("Fixture author", doc.Info.Author); }
        string mark = directory.Png("mark.png", 16, 16); string watermarked = Path.Combine(directory.Path, "watermarked.pdf");
        PdfUtilities.Edit(source, watermarked, "watermark", new Dictionary<string, string> { ["watermark_png"] = mark });
        using var read = UglyToad.PdfPig.PdfDocument.Open(watermarked);
        Assert.NotEmpty(read.GetPage(1).GetImages());
    }

    [Fact]
    public async Task Embedded_png_extracts_to_a_new_folder_and_never_overwrites()
    {
        using var directory = new TestDir(); string source = Fixture(directory, 1);
        string mark = directory.Png("logo.png", 16, 16); string marked = Path.Combine(directory.Path, "marked.pdf");
        PdfUtilities.Edit(source, marked, "watermark", new Dictionary<string, string> { ["watermark_png"] = mark });
        string folder = Path.Combine(directory.Path, "images");
        var result = await PdfEmbeddedImages.ExtractAsync(marked, folder, null, CancellationToken.None);
        Assert.Equal(1, result.Saved); Assert.Equal(0, result.Skipped);
        Assert.Equal(new byte[] {137,80,78,71,13,10,26,10}, File.ReadAllBytes(Assert.Single(Directory.GetFiles(folder)))[..8]);
        await Assert.ThrowsAsync<ArgumentException>(() => PdfEmbeddedImages.ExtractAsync(marked, folder, null, CancellationToken.None));
    }

    [Fact]
    public void Invalid_pages_existing_outputs_and_cancellation_do_not_change_input()
    {
        using var directory = new TestDir(); string source = Fixture(directory, 1);
        string output = directory.File("existing.pdf", "keep");
        Assert.Throws<ArgumentException>(() => PdfUtilities.Edit(source, output, "rotate", Make.NoParams));
        Assert.Equal("keep", File.ReadAllText(output));
        Assert.Throws<ArgumentException>(() => PdfUtilities.Pages("1,1", 2));
        Assert.Throws<ArgumentException>(() => PdfUtilities.Pages("3-1", 3));
        Assert.Throws<ArgumentException>(() => PdfUtilities.Edit(source, Path.Combine(directory.Path, "empty.pdf"), "delete", Make.NoParams));
        Assert.Throws<OperationCanceledException>(() => PdfUtilities.Edit(source, Path.Combine(directory.Path, "cancel.pdf"), "rotate", Make.NoParams, new CancellationToken(true)));
    }
}
