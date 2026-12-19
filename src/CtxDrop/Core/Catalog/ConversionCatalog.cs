using System.Text.Json.Nodes;

namespace CtxDrop.Core;

internal enum ConversionFormatId { Txt, Csv, Tsv, Markdown, Html, Pdf, Yaml, Json, Toml }
internal enum ConversionFidelity { ValuesPreserved, LiteralTextWrapped, NormalizedStructure, Rendered }
internal enum ConversionRequirement { Native, WindowsCourierNew }

internal sealed record ConversionFormat(ConversionFormatId Id, string Key, string Extension,
    string MimeType, string Family, string[] ExtensionAliases, string[] MimeAliases);

/// <summary>Discovery metadata only. An edge names an existing action and never executes it.</summary>
internal sealed record ConversionEdge(ConversionFormatId From, ConversionFormatId To, string ActionId,
    ConversionFidelity Fidelity, ConversionRequirement Requirement, int RelativeCost,
    string Description);

internal sealed record ConversionPath(IReadOnlyList<ConversionEdge> Steps, string ActionId)
{
    internal ConversionEdge Last => Steps[^1];
    internal ConversionFidelity Fidelity => Steps.Max(step => step.Fidelity);
    internal int Cost => Steps.Sum(step => step.RelativeCost);
}
internal sealed record ConversionRoute(ConversionPath Path, bool Available, string? Reason);

/// <summary>A curated directed graph. Only named, vetted native pairs may compose.</summary>
internal static class ConversionCatalog
{
    const int MaxInspectedBytesPerFile = NativeConversionPivots.MaxInputBytes;
    const int MaxInspectedBytes = 2 * 1024 * 1024;
    const int MaxInspectedFiles = 128;

    static readonly ConversionFormat[] Formats =
    [
        new(ConversionFormatId.Txt, "txt", ".txt", "text/plain", "document", [], []),
        new(ConversionFormatId.Csv, "csv", ".csv", "text/csv", "data", [], []),
        new(ConversionFormatId.Tsv, "tsv", ".tsv", "text/tab-separated-values", "data", [], []),
        new(ConversionFormatId.Markdown, "markdown", ".md", "text/markdown", "document", [".markdown"], ["text/x-markdown"]),
        new(ConversionFormatId.Html, "html", ".html", "text/html", "document", [".htm"], []),
        new(ConversionFormatId.Pdf, "pdf", ".pdf", "application/pdf", "document", [], []),
        new(ConversionFormatId.Yaml, "yaml", ".yaml", "application/yaml", "data", [".yml"], ["text/yaml"]),
        new(ConversionFormatId.Json, "json", ".json", "application/json", "data", [], []),
        new(ConversionFormatId.Toml, "toml", ".toml", "application/toml", "data", [], []),
    ];

    static readonly ConversionEdge[] Edges =
    [
        new(ConversionFormatId.Csv, ConversionFormatId.Tsv, "text.csv.tsv",
            ConversionFidelity.ValuesPreserved, ConversionRequirement.Native, 1,
            "Cell values are unchanged. Encoding, delimiters and record endings change. Read with a TSV reader that supports quoted fields."),
        new(ConversionFormatId.Tsv, ConversionFormatId.Csv, "text.tsv.csv",
            ConversionFidelity.ValuesPreserved, ConversionRequirement.Native, 1,
            "Cell values are unchanged. Encoding, delimiters and record endings change."),
        new(ConversionFormatId.Txt, ConversionFormatId.Markdown, "text.txt.md",
            ConversionFidelity.LiteralTextWrapped, ConversionRequirement.Native, 1,
            "Wraps literal text in a Markdown code block. Encoding and line endings may change."),
        new(ConversionFormatId.Txt, ConversionFormatId.Html, "text.txt.html",
            ConversionFidelity.LiteralTextWrapped, ConversionRequirement.Native, 1,
            "Wraps escaped literal text in a web page. Encoding and line endings may change."),
        new(ConversionFormatId.Txt, ConversionFormatId.Pdf, "text.txt.pdf",
            ConversionFidelity.Rendered, ConversionRequirement.WindowsCourierNew, 2,
            "Renders searchable pages. Tabs and line wrapping change. Unsupported text or glyphs are rejected at run time."),
        new(ConversionFormatId.Yaml, ConversionFormatId.Json, "text.yaml.json",
            ConversionFidelity.NormalizedStructure, ConversionRequirement.Native, 1,
            "Keeps JSON-compatible values. YAML comments and style are not kept; aliases and tags are refused."),
        new(ConversionFormatId.Json, ConversionFormatId.Toml, "text.json.toml",
            ConversionFidelity.NormalizedStructure, ConversionRequirement.Native, 1,
            "Writes a configuration object. TOML readers use ordinary floating-point precision; null is refused."),
    ];

    static readonly IReadOnlyDictionary<ConversionFormatId, ConversionFormat> ById = Formats.ToDictionary(f => f.Id);
    static readonly IReadOnlyDictionary<string, ConversionFormat> ByExtension = Formats
        .SelectMany(f => f.ExtensionAliases.Prepend(f.Extension).Select(ext => (ext, f)))
        .ToDictionary(x => x.ext, x => x.f, StringComparer.OrdinalIgnoreCase);
    static readonly IReadOnlyDictionary<ConversionFormatId, ConversionEdge[]> Outgoing = Edges
        .GroupBy(e => e.From).ToDictionary(g => g.Key, g => g.ToArray());

    // No reflection over handlers or action chains: only this exact pair has an audited native
    // composite executor and private intermediate. Adding an edge is not an opt-in to pivoting.
    static readonly IReadOnlyDictionary<(string First, string Second), string> VettedPivots =
        new Dictionary<(string, string), string>
        {
            [("text.yaml.json", "text.json.toml")] = NativeConversionPivots.YamlToTomlActionId,
        };

    static IEnumerable<ConversionPath> Paths(ConversionFormatId source)
    {
        if (!Outgoing.TryGetValue(source, out var firstSteps)) yield break;
        foreach (var first in firstSteps)
        {
            yield return new([first], first.ActionId);
            if (first.Requirement != ConversionRequirement.Native ||
                !Outgoing.TryGetValue(first.To, out var secondSteps)) continue;
            foreach (var second in secondSteps)
            {
                if (second.To == source || second.Requirement != ConversionRequirement.Native ||
                    !VettedPivots.TryGetValue((first.ActionId, second.ActionId), out var id)) continue;
                yield return new([first, second], id);
            }
        }
    }

    internal static JsonObject Discover(IReadOnlyList<InputItem> items, IReadOnlyList<DropAction> actions,
        CancellationToken ct, bool? pdfFontAvailable = null)
    {
        var configured = actions.Where(a => a.Run is not null && a.Mode == ActionMode.PerFile
            && a.Chain is null && !a.MayTouchInputs).ToLookup(a => a.Id, StringComparer.Ordinal);
        bool canRenderPdf = pdfFontAvailable ?? PlainTextPdf.IsAvailable;
        var results = new JsonArray();
        int filesInspected = 0, bytesRemaining = MaxInspectedBytes;

        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            if (!ByExtension.TryGetValue(item.Ext, out var format) ||
                !Outgoing.ContainsKey(format.Id)) continue;

            // Text containers don't have a unique signature. Keep the declared format separate
            // from content evidence; a text extension by itself must never offer a route.
            string status, reason;
            string? text = null;
            if (item.CloudOnly || !item.Readable)
                (status, reason) = ("unavailable", "The file is online-only or unreadable.");
            else if (item.Kind != FileKind.Text || item.Format != "text")
                (status, reason) = ("rejected", "The detected content does not match this text format.");
            else if (item.Size < 0 || item.Size > Handlers.PlainTextConversionMaxBytes)
                (status, reason) = ("rejected", "These direct conversions require a file of 4 MiB or smaller.");
            else if (filesInspected >= MaxInspectedFiles || item.Size > Math.Min(bytesRemaining, MaxInspectedBytesPerFile))
                (status, reason) = ("unverified", "The read-only conversion discovery limit did not allow a complete check.");
            else
            {
                filesInspected++;
                bytesRemaining -= (int)item.Size;
                (status, reason, text) = CheckInput(item, format.Id, ct);
            }

            var entry = new JsonObject
            {
                ["path"] = item.Path,
                ["declared_format"] = format.Key,
                ["evidence"] = status,
                ["reason"] = reason,
                ["routes"] = new JsonArray(),
                ["unavailable_routes"] = new JsonArray(),
            };

            if (status == "validated")
            {
                // Only the fixed native transforms are called here; never invoke DropAction.Run.
                foreach (var path in Paths(format.Id).OrderBy(p => p.Fidelity).ThenBy(p => p.Steps.Count)
                    .ThenBy(p => p.Cost).ThenBy(p => p.ActionId, StringComparer.Ordinal))
                {
                    var matches = configured[path.ActionId].ToArray();
                    if (matches.Length != 1 || path.Steps.Any(step => configured[step.ActionId].Count() != 1)) continue;
                    var action = matches[0];
                    if (path.Last.Requirement == ConversionRequirement.WindowsCourierNew && !canRenderPdf)
                    {
                        entry["unavailable_routes"]!.AsArray().Add(RouteJson(new(path, false,
                            "The stock Windows Courier New font is required.")));
                        continue;
                    }
                    if (action.Targets([item]).Count != 1 ||
                        action.PlannedOutput?.Invoke(item, new Dictionary<string, string>()) is not { } output ||
                        output.Folder || output.Ext != ById[path.Last.To].Extension) continue;
                    if (!RouteCompatible(path, text!, ct))
                    {
                        entry["unavailable_routes"]!.AsArray().Add(RouteJson(new(path, false,
                            "The input does not fit this route's object, value or size limits.")));
                        continue;
                    }
                    entry["routes"]!.AsArray().Add(RouteJson(new(path, true, null)));
                }
            }
            results.Add(entry);
        }
        return new JsonObject
        {
            ["schema"] = "ctxdrop.conversions/1",
            ["max_hops"] = 2,
            ["formats"] = new JsonArray([.. Formats.Select(FormatJson)]),
            ["inputs"] = results,
        };
    }

    static (string Status, string Reason, string? Text) CheckInput(InputItem item, ConversionFormatId format, CancellationToken ct)
    {
        if (OperatingSystem.IsWindows() && item.Path.StartsWith(@"\\", StringComparison.Ordinal))
            return ("unavailable", "Conversion discovery does not open UNC or device paths.", null);
        try
        {
            var attrs = File.GetAttributes(item.Path);
            if (Detector.IsCloudOnly(attrs) || (attrs & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
                return ("unavailable", "Conversion discovery does not open cloud, device or linked files.", null);
            using var stream = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length != item.Size)
                return ("unverified", "The file size changed during discovery. List actions again.", null);
            var bytes = new byte[(int)item.Size];
            stream.ReadExactly(bytes);
            ct.ThrowIfCancellationRequested();
            if (stream.ReadByte() != -1)
                return ("unverified", "The file size changed during discovery. List actions again.", null);

            // Reuse execution's strict decoder and delimiters. An audio/image/archive header
            // that gets mistaken for text by the legacy extension hint still has to pass validation.
            var text = Handlers.DecodePlainTextForConversion(bytes);
            foreach (char ch in text)
                if (char.IsControl(ch) && ch is not ('\r' or '\n' or '\t'))
                    return ("rejected", "The file contains unsupported control characters.", null);
            if (format is ConversionFormatId.Csv or ConversionFormatId.Tsv &&
                Handlers.ParseDelimitedRows(text, format == ConversionFormatId.Csv ? ',' : '\t', ct).Count == 0)
                return ("rejected", "The file has no delimited records to convert.", null);
            return ("validated", "The complete text passed the checks for its declared input format.", text);
        }
        catch (ToolException)
        {
            return ("rejected", "The file did not pass the encoding or delimited-text checks.", null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return ("unverified", "The file could not be checked safely. List actions again if it becomes available.", null);
        }
    }

    static bool RouteCompatible(ConversionPath path, string source, CancellationToken ct)
    {
        try
        {
            return path.ActionId switch
            {
                "text.yaml.json" => StructuredDataConversions.YamlToJson(source, ct).Length != 0,
                "text.json.toml" => Handlers.RenderConfig(source, ".toml", ct).Length != 0,
                NativeConversionPivots.YamlToTomlActionId => NativeConversionPivots.YamlToToml(source, ct).Length != 0,
                _ => true,
            };
        }
        catch (Exception ex) when (ex is ToolException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return false;
        }
    }

    static JsonObject FormatJson(ConversionFormat f) => new()
    {
        ["format"] = f.Key,
        ["extensions"] = new JsonArray([.. f.ExtensionAliases.Prepend(f.Extension).Select(e => JsonValue.Create(e))]),
        ["mime_types"] = new JsonArray([.. f.MimeAliases.Prepend(f.MimeType).Select(m => JsonValue.Create(m))]),
        ["family"] = f.Family,
    };

    static JsonObject RouteJson(ConversionRoute route)
    {
        var path = route.Path;
        var edge = path.Last;
        var target = ById[edge.To];
        return new JsonObject
        {
            ["action"] = path.ActionId,
            ["steps"] = new JsonArray([.. path.Steps.Select(step => JsonValue.Create(step.ActionId))]),
            ["target"] = target.Key,
            ["extension"] = target.Extension,
            ["mime_type"] = target.MimeType,
            ["family"] = target.Family,
            ["hops"] = path.Steps.Count,
            ["fidelity"] = path.Fidelity switch
            {
                ConversionFidelity.ValuesPreserved => "values_preserved",
                ConversionFidelity.LiteralTextWrapped => "literal_text_wrapped",
                ConversionFidelity.NormalizedStructure => "normalized_structure",
                _ => "rendered",
            },
            ["requirement"] = edge.Requirement == ConversionRequirement.WindowsCourierNew
                ? "windows_courier_new" : "native",
            ["available"] = route.Available,
            ["review_fidelity"] = path.Fidelity is ConversionFidelity.NormalizedStructure or ConversionFidelity.Rendered,
            ["reason"] = route.Reason,
            ["detail"] = string.Join(" ", path.Steps.Select(step => step.Description)),
            ["revalidate_on_run"] = true,
        };
    }
}
