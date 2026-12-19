using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace CtxDrop.Core;

/// <summary>Converts data using JSON scalar resolution, without YAML deserialization or reference expansion.</summary>
internal static partial class StructuredDataConversions
{
    const int MaxDepth = 64;
    const int MaxEvents = 100_000;
    const int MaxOutputBytes = 16 * 1024 * 1024;
    static readonly UTF8Encoding StrictUtf8 = new(false, true);

    [GeneratedRegex(@"\A-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex JsonNumber();

    static void CheckInput(string source, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (source.Length > Handlers.PlainTextConversionMaxBytes)
            throw new ToolException("Use a JSON or YAML file that is 4 MiB or smaller.");
    }

    public static string JsonToYaml(string source, CancellationToken ct = default)
    {
        CheckInput(source, ct);
        try
        {
            using var document = JsonDocument.Parse(source, new JsonDocumentOptions { MaxDepth = MaxDepth });
            using var output = new LimitedTextWriter(ct);
            var emitter = new Emitter(output, new EmitterSettings(2, int.MaxValue, false, 1024, newLine: "\n"));
            int events = 0;
            Emit(new StreamStart());
            Emit(new DocumentStart());
            Write(document.RootElement);
            Emit(new DocumentEnd(true));
            Emit(new StreamEnd());
            return output.ToString();

            void Emit(ParsingEvent data)
            {
                ct.ThrowIfCancellationRequested();
                if (++events > MaxEvents) throw new ToolException("The document exceeds 100000 conversion events.");
                emitter.Emit(data);
            }

            void Scalar(string value, bool quoted)
            {
                _ = StrictUtf8.GetByteCount(value);
                Emit(new Scalar(AnchorName.Empty, TagName.Empty, value,
                    quoted ? ScalarStyle.DoubleQuoted : ScalarStyle.Plain, !quoted, quoted));
            }

            void Write(JsonElement value)
            {
                switch (value.ValueKind)
                {
                    case JsonValueKind.Object:
                        var seen = new HashSet<string>(StringComparer.Ordinal);
                        Emit(new MappingStart(AnchorName.Empty, TagName.Empty, true, MappingStyle.Block));
                        foreach (var property in value.EnumerateObject())
                        {
                            if (!seen.Add(property.Name)) throw new ToolException("Duplicate JSON object keys are not supported.");
                            Scalar(property.Name, true);
                            Write(property.Value);
                        }
                        Emit(new MappingEnd());
                        break;
                    case JsonValueKind.Array:
                        Emit(new SequenceStart(AnchorName.Empty, TagName.Empty, true, SequenceStyle.Block));
                        foreach (var element in value.EnumerateArray()) Write(element);
                        Emit(new SequenceEnd());
                        break;
                    case JsonValueKind.String:
                        Scalar(value.GetString()!, true);
                        break;
                    default:
                        Scalar(value.GetRawText(), false);
                        break;
                }
            }
        }
        catch (JsonException) { throw new ToolException("The input is not valid JSON within the 64-level nesting limit."); }
        catch (EncoderFallbackException) { throw new ToolException("The JSON contains an invalid Unicode character."); }
        catch (InvalidOperationException) { throw new ToolException("The JSON contains an invalid Unicode string."); }
        catch (YamlException) { throw new ToolException("Could not write YAML for this JSON document."); }
    }

    public static string YamlToJson(string source, CancellationToken ct = default)
    {
        CheckInput(source, ct);
        var parser = new Parser(new StringReader(source));
        var count = 0;
        using var output = new LimitedByteStream(ct);
        using var json = new Utf8JsonWriter(output, new JsonWriterOptions
        {
            Indented = true,
            MaxDepth = MaxDepth,
            Encoder = JavaScriptEncoder.Default,
        });
        try
        {
            Next();
            Consume<StreamStart>();
            if (parser.Current is not DocumentStart)
                throw new ToolException("The YAML file must contain one document.");
            Consume<DocumentStart>();
            Read(0);
            Consume<DocumentEnd>();
            if (parser.Current is not StreamEnd)
                throw new ToolException("YAML files with more than one document are not supported.");
            json.Flush();
            ct.ThrowIfCancellationRequested();
            return Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length) + "\n";
        }
        catch (YamlException ex) { throw new ToolException("Not valid YAML near line " + ex.Start.Line + "."); }
        catch (EncoderFallbackException) { throw new ToolException("The YAML contains an invalid Unicode character."); }

        void Next()
        {
            ct.ThrowIfCancellationRequested();
            if (++count > MaxEvents) throw new ToolException("The document exceeds 100000 conversion events.");
            parser.MoveNext();
            if (parser.Current is AnchorAlias || parser.Current is NodeEvent node && !node.Anchor.IsEmpty)
                throw new ToolException("YAML anchors and aliases are not supported for JSON conversion.");
            if (parser.Current is NodeEvent tagged && !tagged.Tag.IsEmpty)
                throw new ToolException("Explicit YAML tags are not supported for JSON conversion.");
        }

        T Consume<T>() where T : ParsingEvent
        {
            if (parser.Current is not T next) throw new ToolException("Expected a valid YAML document.");
            Next();
            return next;
        }

        void Read(int depth)
        {
            if (depth >= MaxDepth && parser.Current is MappingStart or SequenceStart)
                throw new ToolException("YAML nesting exceeds 64 levels.");
            switch (parser.Current)
            {
                case MappingStart:
                    Next();
                    json.WriteStartObject();
                    var keys = new HashSet<string>(StringComparer.Ordinal);
                    while (parser.Current is not MappingEnd)
                    {
                        if (parser.Current is not Scalar key || IsTypedScalar(key) ||
                            key.Style == ScalarStyle.Plain && key.Value == "<<")
                            throw new ToolException("JSON object keys must be YAML strings. Quote typed keys; merge keys are not supported.");
                        var name = Consume<Scalar>().Value;
                        if (!keys.Add(name)) throw new ToolException("Duplicate YAML mapping keys are not supported.");
                        _ = StrictUtf8.GetByteCount(name);
                        json.WritePropertyName(name);
                        Read(depth + 1);
                    }
                    Next();
                    json.WriteEndObject();
                    break;
                case SequenceStart:
                    Next();
                    json.WriteStartArray();
                    while (parser.Current is not SequenceEnd) Read(depth + 1);
                    Next();
                    json.WriteEndArray();
                    break;
                case Scalar:
                    var scalar = Consume<Scalar>();
                    _ = StrictUtf8.GetByteCount(scalar.Value);
                    if (scalar.Style != ScalarStyle.Plain)
                        json.WriteStringValue(scalar.Value);
                    else if (scalar.Value is "" or "null")
                        json.WriteNullValue();
                    else if (scalar.Value is "true" or "false")
                        json.WriteBooleanValue(scalar.Value == "true");
                    else if (JsonNumber().IsMatch(scalar.Value))
                        json.WriteRawValue(scalar.Value, skipInputValidation: true);
                    else
                        json.WriteStringValue(scalar.Value);
                    break;
                default:
                    throw new ToolException("Expected a JSON-compatible YAML value.");
            }
        }
    }

    static bool IsTypedScalar(Scalar value) => value.Style == ScalarStyle.Plain &&
        (value.Value is "" or "null" or "true" or "false" || JsonNumber().IsMatch(value.Value));

    sealed class LimitedTextWriter(CancellationToken ct) : TextWriter
    {
        readonly StringBuilder buffer = new();
        public override Encoding Encoding => Encoding.UTF8;
        public override void Write(char value)
        {
            if ((buffer.Length & 0xfff) == 0) ct.ThrowIfCancellationRequested();
            // At most 3 UTF-8 bytes per UTF-16 code unit, including astral pairs.
            if (buffer.Length >= MaxOutputBytes / 3) throw new ToolException("The converted YAML exceeds the output limit.");
            buffer.Append(value);
        }
        public override void Write(string? value) { if (value is not null) foreach (char c in value) Write(c); }
        public override void Write(char[] buffer, int index, int count) { foreach (char c in buffer.AsSpan(index, count)) Write(c); }
        public override string ToString() => buffer.ToString();
    }

    sealed class LimitedByteStream(CancellationToken ct) : MemoryStream
    {
        void Check(int size)
        {
            ct.ThrowIfCancellationRequested();
            if (Position + size >= MaxOutputBytes) throw new ToolException("The converted JSON exceeds the output limit.");
        }
        public override void Write(byte[] buffer, int offset, int count) { Check(count); base.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { Check(buffer.Length); base.Write(buffer); }
        public override void WriteByte(byte value) { Check(1); base.WriteByte(value); }
    }
}
