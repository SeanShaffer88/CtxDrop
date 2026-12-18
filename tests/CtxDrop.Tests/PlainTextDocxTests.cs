using System.IO.Compression;
using System.Xml.Linq;
using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

public sealed class PlainTextDocxTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"ctxdrop-docx-{Guid.NewGuid():N}.docx");

    [Fact]
    public void Word_package_round_trips_text_lines_tabs_unicode_and_markup()
    {
        PlainTextDocx.Write(_path, "  <text> & \"quoted\"  \t한글 🐈\r\n\rA\nB\rC\t\t\n", default);

        Assert.Equal(["  <text> & \"quoted\"  \t한글 🐈", "", "A", "B", "C\t\t", ""], ReadWordText(_path));
    }

    [Fact]
    public void Empty_document_has_an_empty_paragraph()
    {
        PlainTextDocx.Write(_path, "", default);

        Assert.Equal([""], ReadWordText(_path));
    }

    [Fact]
    public void Non_Word_zip_disguised_as_docx_fails_package_verification()
    {
        using (var zip = ZipFile.Open(_path, ZipArchiveMode.Create))
            zip.CreateEntry("word/document.xml");

        Assert.Throws<InvalidDataException>(() => ReadWordText(_path));
        Assert.Throws<InvalidDataException>(() => PlainTextDocx.VerifyStaged(_path, default));
    }

    [Fact]
    public void Invalid_xml_characters_are_rejected_before_staging()
    {
        Assert.Throws<InvalidDataException>(() => PlainTextDocx.Write(_path, "one\0two", default));
        Assert.False(File.Exists(_path));
        Assert.Throws<InvalidDataException>(() => PlainTextDocx.Write(_path, "one\uD800two", default));
        Assert.False(File.Exists(_path));
    }

    [Fact]
    public void Cancelled_write_does_not_create_a_file()
    {
        Assert.Throws<OperationCanceledException>(() => PlainTextDocx.Write(_path, "text", new CancellationToken(true)));
        Assert.False(File.Exists(_path));
    }

    [Fact]
    public void Existing_staging_path_is_not_overwritten()
    {
        File.WriteAllText(_path, "keep this file");

        Assert.ThrowsAny<IOException>(() => PlainTextDocx.Write(_path, "replacement", default));
        Assert.Equal("keep this file", File.ReadAllText(_path));
    }

    [Fact]
    public void Oversized_document_is_rejected_before_staging()
    {
        Assert.Throws<InvalidDataException>(() => PlainTextDocx.Write(_path, new string('a', 8 * 1024 * 1024 + 1), default));
        Assert.False(File.Exists(_path));
    }

    // Test reader resolves the package relationship and verifies the content type before reading
    // paragraph text. Checking a ZIP signature or a file extension would accept the negative control.
    private static string[] ReadWordText(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        XNamespace content = "http://schemas.openxmlformats.org/package/2006/content-types";
        XNamespace word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        const string officeDocumentRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";
        var relationship = ReadPart("_rels/.rels").Element(rel + "Relationships")?.Elements(rel + "Relationship")
            .SingleOrDefault(item => (string?)item.Attribute("Type") == officeDocumentRel);
        if (relationship is null || (string?)relationship.Attribute("Target") is not { Length: > 0 } target ||
            relationship.Attribute("TargetMode") is not null)
            throw new InvalidDataException("No internal Word document relationship.");

        var part = target.TrimStart('/');
        Assert.Contains(ReadPart("[Content_Types].xml").Element(content + "Types")!.Elements(content + "Override"), item =>
            (string?)item.Attribute("PartName") == "/" + part &&
            (string?)item.Attribute("ContentType") == "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml");
        var body = ReadPart(part).Element(word + "document")?.Element(word + "body")
            ?? throw new InvalidDataException("No Word document body.");

        return body.Elements(word + "p").Select(p => string.Concat(p.Elements(word + "r").Elements().Select(element =>
        {
            if (element.Name == word + "tab")
                return "\t";
            Assert.Equal(word + "t", element.Name);
            Assert.Equal("preserve", (string?)element.Attribute(XNamespace.Xml + "space"));
            return element.Value;
        }))).ToArray();

        XDocument ReadPart(string name)
        {
            using var stream = (zip.GetEntry(name) ?? throw new InvalidDataException($"Missing package part {name}.")).Open();
            return XDocument.Load(stream, LoadOptions.PreserveWhitespace);
        }
    }

    public void Dispose() => File.Delete(_path);
}
