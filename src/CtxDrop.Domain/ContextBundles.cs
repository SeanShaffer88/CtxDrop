using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Globalization;

namespace CtxDrop.Domain;

/// <summary>Pure, bounded context search and deterministic projection into named output schemas.</summary>
public static class ContextBundles
{
    public const string Schema = "ctxdrop.bundle/1";
    public static readonly string[] SchemaNames = ["Contacts", "Action items", "Line items", "Risks"];
    static readonly Regex Email = new(@"[\w.+-]+@[\w.-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    static readonly Regex Url = new(@"https?://[^\s<>""']+", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Searches literal whitespace-separated terms. Ranking and ties are stable; no user regex is evaluated.</summary>
    public static JsonObject Search(JsonObject bundle, string query, int limit = 20)
    {
        Validate(bundle);
        if (string.IsNullOrWhiteSpace(query) || query.Length > 1000) throw new ArgumentException("Use 1 to 1000 query characters.", nameof(query));
        if (limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit));
        var terms = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToArray();
        var hits = new List<(int Score, string Path, string Id, JsonObject Hit)>();
        int inspected = 0;
        foreach (var file in bundle["files"]!.AsArray().OfType<JsonObject>())
        {
            var context = file["context"] as JsonObject;
            if (context?["chunks"] is not JsonArray chunks) continue;
            foreach (var chunk in chunks.OfType<JsonObject>())
            {
                if (++inspected > 100_000) throw new ArgumentException("The bundle has too many searchable chunks.");
                var text = (string?)chunk["text"] ?? "";
                if (text.Length > 4_000_000) throw new ArgumentException("A searchable chunk exceeds 4 million characters.");
                var score = terms.Count(term => text.Contains(term, StringComparison.OrdinalIgnoreCase));
                if (score == 0) continue;
                var path = (string?)file["path"] ?? "";
                var id = (string?)chunk["id"] ?? "";
                int first = terms.Select(term => text.IndexOf(term, StringComparison.OrdinalIgnoreCase)).Where(i => i >= 0).DefaultIfEmpty(0).Min();
                int start = Math.Max(0, first - 80);
                var hit = Citation(context, file, chunk);
                hit["score"] = score; hit["snippet"] = text.Substring(start, Math.Min(500, text.Length - start));
                hits.Add((score, path, id, hit));
            }
        }
        return new JsonObject { ["ok"] = true, ["schema"] = "ctxdrop.search/1", ["query"] = query,
            ["matches"] = new JsonArray([.. hits.OrderByDescending(h => h.Score).ThenBy(h => h.Path, StringComparer.Ordinal)
                .ThenBy(h => h.Id, StringComparer.Ordinal).Take(limit).Select(h => (JsonNode)h.Hit)]), ["truncated"] = hits.Count > limit };
    }

    /// <summary>Returns a JSON Schema. Reasoning fields are nullable and are never fabricated by deterministic extraction.</summary>
    public static JsonObject OutputSchema(string name)
    {
        if (!SchemaNames.Contains(name, StringComparer.Ordinal)) throw new ArgumentException("Unknown output schema.", nameof(name));
        string[] fields = name switch { "Contacts" => ["email", "url", "name"], "Action items" => ["action", "owner", "due"],
            "Line items" => ["cells", "description", "quantity", "amount"], _ => ["risk", "severity", "mitigation"] };
        var properties = new JsonObject();
        foreach (var field in fields) properties[field] = new JsonObject { ["type"] = new JsonArray("string", "null") };
        properties["citation"] = new JsonObject { ["type"] = "object" };
        return new JsonObject { ["$schema"] = "https://json-schema.org/draft/2020-12/schema", ["title"] = name,
            ["type"] = "object", ["properties"] = new JsonObject { ["items"] = new JsonObject { ["type"] = "array",
                ["items"] = new JsonObject { ["type"] = "object", ["properties"] = properties, ["required"] = new JsonArray("citation") } } } };
    }

    /// <summary>Fills only emails, links and source table/form values. Semantic inferences remain explicitly empty.</summary>
    public static JsonObject Project(JsonObject bundle, string name)
    {
        Validate(bundle);
        var schema = OutputSchema(name);
        var items = new JsonArray();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int inspected = 0;
        long outputCharacters = 0;
        foreach (var file in bundle["files"]!.AsArray().OfType<JsonObject>())
        {
            if (file["context"] is not JsonObject context || context["chunks"] is not JsonArray chunks) continue;
            foreach (var chunk in chunks.OfType<JsonObject>())
            {
                var text = (string?)chunk["text"] ?? "";
                if (++inspected > 100_000 || text.Length > 4_000_000) throw new ArgumentException("The projection exceeds its chunk or text limit.");
                var citation = Citation(context, file, chunk);
                if (name == "Contacts")
                {
                    foreach (var (regex, key) in new[] { (Email, "email"), (Url, "url") })
                        foreach (Match match in regex.Matches(text))
                        {
                            if (items.Count >= 1000) break;
                            if (seen.Add(key + ":" + match.Value)) items.Add(new JsonObject { [key] = match.Value, ["name"] = null,
                                ["citation"] = citation.DeepClone(), ["needs_reasoning"] = true });
                        }
                }
                else if (name == "Line items" && (string?)chunk["type"] is "table" or "form")
                {
                    outputCharacters += text.Length;
                    if (outputCharacters > 16_000_000) throw new ArgumentException("The projection exceeds its output text limit.");
                    items.Add(new JsonObject { ["cells"] = text, ["description"] = null, ["quantity"] = null, ["amount"] = null,
                        ["citation"] = citation, ["needs_reasoning"] = true });
                }
                if (items.Count >= 1000) break;
            }
            if (items.Count >= 1000) break;
        }
        return new JsonObject { ["ok"] = true, ["schema"] = "ctxdrop.projection/1", ["name"] = name,
            ["output_schema"] = schema, ["items"] = items, ["needs_reasoning"] = true,
            ["note"] = "Only literal source values are filled. Your AI tool supplies reasoning fields.", ["truncated"] = items.Count >= 1000 };
    }

    static void Validate(JsonObject bundle)
    {
        if ((string?)bundle["schema"] != Schema || bundle["files"] is not JsonArray)
            throw new ArgumentException("Expected ctxdrop.bundle/1 with a files array.", nameof(bundle));
    }

    static JsonObject Citation(JsonObject context, JsonObject file, JsonObject chunk)
    {
        string Value(JsonNode? value, int max)
        {
            if (value is JsonValue scalar && scalar.TryGetValue<string>(out var text) && text.Length <= max) return text;
            throw new ArgumentException("A context citation contains an invalid or oversized identifier.");
        }
        var location = new JsonObject();
        if (chunk["loc"] is not null)
        {
            if (chunk["loc"] is not JsonObject input || input.Count > 20) throw new ArgumentException("A context location must be a bounded object.");
            string[] numbers = ["line_start", "line_end", "paragraph", "table", "row", "row_start", "row_end", "page", "slide", "track", "time_start", "time_end"];
            foreach (var (key, value) in input)
            {
                if (numbers.Contains(key, StringComparer.Ordinal) && value is JsonValue scalar
                    && scalar.ToJsonString().Length <= 64 && double.TryParse(scalar.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                    && double.IsFinite(number) && number is >= 0 and <= 1_000_000_000_000)
                    location[key] = value!.DeepClone();
                else if (key is "path" or "sheet" or "range") location[key] = Value(value, 1000);
                else if (key == "box" && value is JsonObject box && box.Count == 4)
                {
                    var safeBox = new JsonObject();
                    foreach (var coordinate in new[] { "x", "y", "w", "h" })
                    {
                        if (box[coordinate] is not JsonValue n || !n.TryGetValue<int>(out var integer) || integer < 0 || integer > 1_000_000)
                            throw new ArgumentException("A context pixel box is invalid.");
                        safeBox[coordinate] = integer;
                    }
                    location[key] = safeBox;
                }
                else throw new ArgumentException("A context location has an unknown field or invalid value.");
            }
        }
        return new JsonObject { ["file_id"] = Value(context["file"]?["id"], 100), ["path"] = Value(file["path"], 2000),
            ["chunk_id"] = Value(chunk["id"], 100), ["loc"] = location };
    }
}
