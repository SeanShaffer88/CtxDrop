using System.IO.Compression;
using System.Text;
using System.Xml;

namespace CtxDrop.Core;

/// <summary>Writes plain text as a minimal WordprocessingML package without an external converter.</summary>
internal static class PlainTextDocx
{
    private const string Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string Xml = "http://www.w3.org/XML/1998/namespace";
    private const string ContentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string Relationships = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string MainDocumentContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml";
    private const string OfficeDocument = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";
    private const int MaxTextChars = 8 * 1024 * 1024;

    /// <summary>Writes to a fresh staging path. The caller owns staging cleanup and final publication.</summary>
    internal static void Write(string path, string source, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (source.Length > MaxTextChars)
            throw new InvalidDataException("The text is too large to export to Word.");

        try
        {
            XmlConvert.VerifyXmlChars(source);
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException("The text contains characters that cannot be represented in a Word document.", ex);
        }

        ct.ThrowIfCancellationRequested();
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create);
        using (var writer = OpenPart(zip, "[Content_Types].xml"))
        {
            writer.WriteStartElement("Types", ContentTypes);
            writer.WriteStartElement("Default", ContentTypes);
            writer.WriteAttributeString("Extension", "rels");
            writer.WriteAttributeString("ContentType", "application/vnd.openxmlformats-package.relationships+xml");
            writer.WriteEndElement();
            writer.WriteStartElement("Override", ContentTypes);
            writer.WriteAttributeString("PartName", "/word/document.xml");
            writer.WriteAttributeString("ContentType", MainDocumentContentType);
            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        using (var writer = OpenPart(zip, "_rels/.rels"))
        {
            writer.WriteStartElement("Relationships", Relationships);
            writer.WriteStartElement("Relationship", Relationships);
            writer.WriteAttributeString("Id", "rId1");
            writer.WriteAttributeString("Type", OfficeDocument);
            writer.WriteAttributeString("Target", "word/document.xml");
            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        using (var writer = OpenPart(zip, "word/document.xml"))
        {
            writer.WriteStartElement("w", "document", Word);
            writer.WriteStartElement("w", "body", Word);
            writer.WriteStartElement("w", "p", Word);
            var segmentStart = 0;
            var runOpen = false;
            var nextCancellationCheck = 0;
            for (var i = 0; i < source.Length; i++)
            {
                if (i >= nextCancellationCheck)
                {
                    ct.ThrowIfCancellationRequested();
                    nextCancellationCheck = i + 4096;
                }
                var ch = source[i];
                if (ch is not ('\t' or '\r' or '\n'))
                    continue;

                WriteText(i);
                if (ch == '\t')
                {
                    StartRun();
                    writer.WriteStartElement("w", "tab", Word);
                    writer.WriteEndElement();
                }
                else
                {
                    if (runOpen)
                    {
                        writer.WriteEndElement();
                        runOpen = false;
                    }
                    writer.WriteEndElement();
                    writer.WriteStartElement("w", "p", Word);
                    if (ch == '\r' && i + 1 < source.Length && source[i + 1] == '\n')
                        i++;
                }
                segmentStart = i + 1;
            }

            ct.ThrowIfCancellationRequested();
            WriteText(source.Length);
            if (runOpen)
                writer.WriteEndElement();
            writer.WriteEndElement(); // p
            writer.WriteEndElement(); // body
            writer.WriteEndElement(); // document

            void StartRun()
            {
                if (runOpen)
                    return;
                writer.WriteStartElement("w", "r", Word);
                runOpen = true;
            }

            void WriteText(int end)
            {
                if (segmentStart == end)
                    return;
                StartRun();
                writer.WriteStartElement("w", "t", Word);
                writer.WriteAttributeString("xml", "space", Xml, "preserve");
                writer.WriteString(source[segmentStart..end]);
                writer.WriteEndElement();
            }
        }
        ct.ThrowIfCancellationRequested();
    }


    /// <summary>Checks our staging package before the job commits the destination.</summary>
    internal static void VerifyStaged(string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var zip = ZipFile.OpenRead(path);
        if (zip.Entries.Count != 3) throw new InvalidDataException("The Word package has unexpected parts.");

        using (var types = ReadPart("[Content_Types].xml", 16 * 1024))
        {
            types.MoveToContent();
            if (types.LocalName != "Types" || types.NamespaceURI != ContentTypes)
                throw new InvalidDataException("The Word package has no valid content types.");
            var found = false;
            while (types.Read())
                found |= types.NodeType == XmlNodeType.Element && types.Depth == 1 &&
                    types.LocalName == "Override" && types.NamespaceURI == ContentTypes &&
                    types.GetAttribute("PartName") == "/word/document.xml" &&
                    types.GetAttribute("ContentType") == MainDocumentContentType;
            if (!found) throw new InvalidDataException("The Word package has no main document content type.");
        }
        using (var rels = ReadPart("_rels/.rels", 16 * 1024))
        {
            rels.MoveToContent();
            if (rels.LocalName != "Relationships" || rels.NamespaceURI != Relationships)
                throw new InvalidDataException("The Word package has no valid relationships.");
            var found = false;
            while (rels.Read())
                found |= rels.NodeType == XmlNodeType.Element && rels.Depth == 1 &&
                    rels.LocalName == "Relationship" && rels.NamespaceURI == Relationships &&
                    rels.GetAttribute("Type") == OfficeDocument && rels.GetAttribute("Target") == "word/document.xml" &&
                    rels.GetAttribute("TargetMode") is null;
            if (!found) throw new InvalidDataException("The Word package does not point to an internal document.");
        }
        using var document = ReadPart("word/document.xml", 64 * 1024 * 1024);
        document.MoveToContent();
        if (document.LocalName != "document" || document.NamespaceURI != Word)
            throw new InvalidDataException("The Word document part is not valid WordprocessingML.");
        var bodyFound = false;
        int nodes = 0;
        while (document.Read())
        {
            if ((nodes++ & 0xfff) == 0) ct.ThrowIfCancellationRequested();
            bodyFound |= document.NodeType == XmlNodeType.Element && document.Depth == 1 &&
                document.LocalName == "body" && document.NamespaceURI == Word;
        }
        if (!bodyFound) throw new InvalidDataException("The Word document has no body.");

        XmlReader ReadPart(string name, int limit)
        {
            var part = zip.GetEntry(name);
            if (part is null || part.Length <= 0 || part.Length > limit)
                throw new InvalidDataException($"Missing or oversized Word package part: {name}.");
            return XmlReader.Create(part.Open(), new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                CloseInput = true,
                MaxCharactersInDocument = limit,
            });
        }
    }


    private static XmlWriter OpenPart(ZipArchive zip, string name) => XmlWriter.Create(
        zip.CreateEntry(name, CompressionLevel.Fastest).Open(),
        new XmlWriterSettings { Encoding = new UTF8Encoding(false), CloseOutput = true });
}
