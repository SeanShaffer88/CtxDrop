using System.Text.Json;

namespace CtxDrop.Core;

internal static partial class Handlers
{
    internal static async Task ConvertConfig(JobContext context, string target, bool yaml, CancellationToken ct)
    {
        var input = await ReadPlainTextForConversion(context, ct, yaml ? "YAML" : "JSON").ConfigureAwait(false);
        if (yaml) input = StructuredDataConversions.YamlToJson(input, ct);
        string result;
        try { result = RenderConfig(input, target, ct); }
        catch (JsonException) { throw new ToolException("Use a valid JSON object. No output was saved."); }
        catch (InvalidOperationException) { throw new ToolException("This input contains invalid Unicode or an unsupported value. No output was saved."); }
        await WriteText(context.NewOutput(target, "_converted"), result, ct).ConfigureAwait(false);
    }

    internal static string RenderConfig(string input, string target, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(input, new JsonDocumentOptions { MaxDepth = 32 });
        var output = new BoundedDataText(ct);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw Error("Expected an object");
        if (target == ".ini") Ini(root);
        else if (target == ".toml")
        {
            foreach (var property in Properties(root, StringComparer.Ordinal))
            {
                output.Add(Quoted(property.Name));
                output.Add(" = ");
                TomlValue(property.Value);
                output.Add("\n");
            }
        }
        else throw new ArgumentOutOfRangeException(nameof(target));
        return output.ToString();

        void Ini(JsonElement value)
        {
            var rootFields = Properties(value, StringComparer.OrdinalIgnoreCase).ToArray();
            // Invert CtxDrop's INI import representation, or accept an ordinary object with one level of section objects.
            var global = rootFields.FirstOrDefault(p => p.Name == "global").Value;
            var sections = rootFields.FirstOrDefault(p => p.Name == "sections").Value;
            if (rootFields.Length == 2 && global.ValueKind == JsonValueKind.Object && sections.ValueKind == JsonValueKind.Object
                && sections.EnumerateObject().All(p => p.Value.ValueKind == JsonValueKind.Object))
            {
                foreach (var property in Properties(global, StringComparer.OrdinalIgnoreCase)) IniField(property);
                foreach (var property in Properties(sections, StringComparer.OrdinalIgnoreCase)) Section(property);
                return;
            }
            foreach (var property in rootFields.Where(p => p.Value.ValueKind != JsonValueKind.Object)) IniField(property);
            foreach (var property in rootFields.Where(p => p.Value.ValueKind == JsonValueKind.Object)) Section(property);
        }

        void Section(JsonProperty property)
        {
            CheckIniText(property.Name, "section name");
            if (property.Name.Length == 0 || property.Name.IndexOfAny(['[', ']']) >= 0) throw Error("Invalid INI section name");
            output.Add("[" + property.Name + "]\n");
            foreach (var field in Properties(property.Value, StringComparer.OrdinalIgnoreCase)) IniField(field);
        }

        void IniField(JsonProperty property)
        {
            var name = property.Name;
            CheckIniText(name, "key");
            if (name.Length == 0 || name.Contains('=') || name[0] is '[' or ';' or '#') throw Error("Invalid INI key");
            var val = property.Value.ValueKind switch
            {
                JsonValueKind.String => property.Value.GetString()!,
                JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => property.Value.GetRawText(),
                _ => throw Error("INI cannot store null, lists, or nested objects as values"),
            };
            CheckIniText(val, "value");
            output.Add(name + "=" + val + "\n");
        }

        void TomlValue(JsonElement value)
        {
            ct.ThrowIfCancellationRequested();
            switch (value.ValueKind)
            {
                case JsonValueKind.String: output.Add(Quoted(value.GetString()!)); break;
                case JsonValueKind.True:
                case JsonValueKind.False: output.Add(value.GetRawText()); break;
                case JsonValueKind.Number:
                    string raw = value.GetRawText();
                    if (raw.IndexOfAny(['.', 'e', 'E']) < 0 ? !value.TryGetInt64(out _) :
                        !value.TryGetDouble(out double number) || !double.IsFinite(number))
                        throw Error("Number is outside the TOML integer or finite float range");
                    output.Add(raw);
                    break;
                case JsonValueKind.Array:
                    output.Add("[");
                    bool first = true;
                    foreach (var child in value.EnumerateArray())
                    {
                        if (!first) output.Add(", ");
                        first = false;
                        TomlValue(child);
                    }
                    output.Add("]");
                    break;
                case JsonValueKind.Object:
                    output.Add("{");
                    bool firstField = true;
                    foreach (var field in Properties(value, StringComparer.Ordinal))
                    {
                        if (!firstField) output.Add(", ");
                        firstField = false;
                        output.Add(Quoted(field.Name));
                        output.Add(" = ");
                        TomlValue(field.Value);
                    }
                    output.Add("}");
                    break;
                default: throw Error("TOML does not have a null value");
            }
        }

        IEnumerable<JsonProperty> Properties(JsonElement value, StringComparer comparer)
        {
            if (value.ValueKind != JsonValueKind.Object) throw Error("Expected an object");
            var keys = new HashSet<string>(comparer);
            foreach (var field in value.EnumerateObject())
            {
                ct.ThrowIfCancellationRequested();
                if (!keys.Add(field.Name)) throw Error("Repeated key");
                yield return field;
            }
        }
    }

    static void CheckIniText(string value, string label)
    {
        if (value.Trim() != value || value.Any(char.IsControl))
            throw Error($"An INI {label} contains surrounding whitespace or control characters");
    }

    static string Quoted(string value)
    {
        var result = new System.Text.StringBuilder(value.Length + 2).Append('"');
        foreach (char c in value)
        {
            if (c == '"') result.Append("\\\"");
            else if (c == '\\') result.Append("\\\\");
            else if (c < 32 || c == 127) result.Append("\\u").Append(((int)c).ToString("X4", System.Globalization.CultureInfo.InvariantCulture));
            else result.Append(c);
        }
        return result.Append('"').ToString();
    }

    static ToolException Error(string content) => new(content + ". No output was saved.");

    internal static Task ExcelToSqlite(JobContext context, CancellationToken ct)
    {
        IReadOnlyList<string[]> rows;
        try { rows = SpreadsheetCsv.Read(context.Item.Path, ct); }
        catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException)
        { throw new ToolException(ex.Message); }
        SaveRecordSqlite(context, rows, ct);
        return Task.CompletedTask;
    }
}
