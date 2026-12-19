using System.Text.Json;
using System.Xml;

namespace CtxDrop.Core;

// A structural projection, not a schema-driven object conversion. Distinct XML node
// kinds and arrays keep ordering, repeated elements, namespace identity, and mixed content.
internal static class XmlStructuralConversion
{
    const int MaxDepth = 64;
    const int MaxEvents = 100_000;
    const int MaxOutputBytes = 16 * 1024 * 1024;
    const string XmlnsUri = "http://www.w3.org/2000/xmlns/";

    internal static byte[] ToJson(ReadOnlySpan<byte> input, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (input.Length > Handlers.PlainTextConversionMaxBytes)
            throw new ToolException("Use an XML file that is 4 MiB or smaller.");

        var source = Handlers.DecodePlainTextForConversion(input, "XML");
        string encoding = input.StartsWith(new byte[] { 0xff, 0xfe }) ? "UTF-16LE" :
            input.StartsWith(new byte[] { 0xfe, 0xff }) ? "UTF-16BE" : "UTF-8";

        try
        {
            using var reader = XmlReader.Create(new StringReader(source), new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                MaxCharactersInDocument = Handlers.PlainTextConversionMaxBytes,
                CheckCharacters = true, ConformanceLevel = ConformanceLevel.Document,
            });
            using var stream = new MemoryStream();
            using var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
            int events = 0;
            void CheckBounds(bool countEvent = true)
            {
                ct.ThrowIfCancellationRequested();
                if (countEvent && ++events > MaxEvents)
                    throw new ToolException("The XML exceeds 100000 conversion events.");
                if (json.BytesCommitted + json.BytesPending >= MaxOutputBytes)
                    throw new ToolException("The converted JSON exceeds 16 MiB.");
            }

            json.WriteStartObject();
            json.WriteStartArray("document");
            while (reader.Read())
            {
                CheckBounds();
                switch (reader.NodeType)
                {
                    case XmlNodeType.XmlDeclaration:
                        string? declared = reader.GetAttribute("encoding");
                        if (declared is not null &&
                            !declared.Equals(encoding, StringComparison.OrdinalIgnoreCase) &&
                            !(encoding != "UTF-8" && declared.Equals("UTF-16", StringComparison.OrdinalIgnoreCase)))
                            throw new ToolException("The XML encoding declaration does not match supported input bytes. Save the file as UTF-8 or BOM-marked UTF-16 and update the declaration.");
                        break;
                    case XmlNodeType.Element:
                        if (reader.Depth >= MaxDepth)
                            throw new ToolException("XML nesting exceeds 64 levels.");
                        bool empty = reader.IsEmptyElement;
                        StartNode(json, "element");
                        WriteName(json, reader);
                        json.WriteStartObject("namespaces");
                        for (int i = 0; i < reader.AttributeCount; i++)
                        {
                            CheckBounds();
                            reader.MoveToAttribute(i);
                            if (reader.NamespaceURI == XmlnsUri)
                                json.WriteString(reader.Prefix.Length == 0 ? "" : reader.LocalName, reader.Value);
                        }
                        reader.MoveToElement();
                        json.WriteEndObject();
                        json.WriteStartArray("attributes");
                        for (int i = 0; i < reader.AttributeCount; i++)
                        {
                            CheckBounds(countEvent: false);
                            reader.MoveToAttribute(i);
                            if (reader.NamespaceURI != XmlnsUri)
                            {
                                json.WriteStartObject();
                                WriteName(json, reader);
                                json.WriteString("value", reader.Value);
                                json.WriteEndObject();
                            }
                        }
                        reader.MoveToElement();
                        json.WriteEndArray();
                        json.WriteStartArray("content");
                        if (empty) EndElement(json);
                        break;
                    case XmlNodeType.EndElement:
                        EndElement(json);
                        break;
                    case XmlNodeType.Text:
                    case XmlNodeType.Whitespace:
                    case XmlNodeType.SignificantWhitespace:
                        WriteValue(json, "text", reader.Value);
                        break;
                    case XmlNodeType.CDATA:
                        WriteValue(json, "cdata", reader.Value);
                        break;
                    case XmlNodeType.Comment:
                        WriteValue(json, "comment", reader.Value);
                        break;
                    case XmlNodeType.ProcessingInstruction:
                        StartNode(json, "processingInstruction");
                        json.WriteString("target", reader.Name);
                        json.WriteString("value", reader.Value);
                        json.WriteEndObject();
                        break;
                    default:
                        throw new ToolException("The XML contains an unsupported node type.");
                }
            }
            json.WriteEndArray();
            json.WriteEndObject();
            ct.ThrowIfCancellationRequested();
            if (json.BytesCommitted + json.BytesPending >= MaxOutputBytes)
                throw new ToolException("The converted JSON exceeds 16 MiB.");
            json.Flush();
            stream.WriteByte((byte)'\n');
            return stream.ToArray();
        }
        catch (XmlException ex)
        {
            throw new ToolException($"The XML is malformed or contains a prohibited DTD (line {ex.LineNumber}, column {ex.LinePosition}).");
        }
    }

    static void StartNode(Utf8JsonWriter json, string type)
    {
        json.WriteStartObject();
        json.WriteString("kind", type);
    }

    static void EndElement(Utf8JsonWriter json)
    {
        json.WriteEndArray();
        json.WriteEndObject();
    }

    static void WriteName(Utf8JsonWriter json, XmlReader reader)
    {
        json.WriteStartObject("name");
        json.WriteString("local", reader.LocalName);
        json.WriteString("namespace", reader.NamespaceURI);
        json.WriteString("prefix", reader.Prefix);
        json.WriteEndObject();
    }

    static void WriteValue(Utf8JsonWriter json, string kind, string value)
    {
        StartNode(json, kind);
        json.WriteString("value", value);
        json.WriteEndObject();
    }
}
