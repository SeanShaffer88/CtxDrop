using System.Text.Json.Nodes;

namespace CtxDrop.Core;

internal enum ConversionFormatId { Txt, Csv, Tsv, Markdown, Html, Pdf }
internal enum ConversionFidelity { ValuesPreserved, LiteralTextWrapped, Rendered }
internal enum ConversionRequirement { Native, WindowsCourierNew }

internal sealed record ConversionFormat(ConversionFormatId Id, string Key, string Extension,
    string MimeType, string Family, string[] ExtensionAliases, string[] MimeAliases);

/// <summary>Discovery metadata only. An edge names an existing action and never executes it.</summary>
internal sealed record ConversionEdge(ConversionFormatId From, ConversionFormatId To, string ActionId,
    ConversionFidelity Fidelity, ConversionRequirement Requirement, int RelativeCost,
    string Description);

internal sealed record ConversionRoute(ConversionEdge Edge, bool Available, string? Reason);

/// <summary>A deliberately curated directed graph, with one explicit executable edge per route.</summary>
internal static class ConversionCatalog
{
    const int MaxInspectedBytesPerFile = 64 * 1024;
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
    ];

    static readonly IReadOnlyDictionary<ConversionFormatId, ConversionFormat> ById = Formats.ToDictionary(f => f.Id);
    static readonly IReadOnlyDictionary<string, ConversionFormat> ByExtension = Formats
        .SelectMany(f => f.ExtensionAliases.Prepend(f.Extension).Select(ext => (ext, f)))
        .ToDictionary(x => x.ext, x => x.f, StringComparer.OrdinalIgnoreCase);
    static readonly IReadOnlyDictionary<ConversionFormatId, ConversionEdge[]> Outgoing = Edges
        .GroupBy(e => e.From).ToDictionary(g => g.Key, g => g.ToArray());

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
                !Outgoing.TryGetValue(format.Id, out var edges)) continue;

            // Text containers don't have a unique signature. Keep the declared format separate
            // from content evidence; a text extension by itself must never offer a route.
            string status, reason;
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
                (status, reason) = CheckInput(item, format.Id, ct);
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
                foreach (var edge in edges.OrderBy(e => e.Fidelity).ThenBy(e => e.RelativeCost)
                    .ThenBy(e => e.ActionId, StringComparer.Ordinal))
                {
                    // An engine can be unavailable even when the file is valid text.
                    // Never offer a route whose existing action isn't actually selected by the same file.
                    var matches = configured[edge.ActionId].ToArray();
                    if (matches.Length != 1) continue;
                    var action = matches[0];
                    if (edge.Requirement == ConversionRequirement.WindowsCourierNew && !canRenderPdf)
                    {
                        entry["unavailable_routes"]!.AsArray().Add(RouteJson(new(edge, false,
                            "The stock Windows Courier New font is required.")));
                        continue;
                    }
                    if (action.Targets([item]).Count != 1 ||
                        action.PlannedOutput?.Invoke(item, new Dictionary<string, string>()) is not { } output ||
                        output.Folder || output.Ext != ById[edge.To].Extension) continue;
                    entry["routes"]!.AsArray().Add(RouteJson(new(edge, true, null)));
                }
            }
            results.Add(entry);
        }
        return new JsonObject
        {
            ["schema"] = "ctxdrop.conversions/1",
            ["max_hops"] = 1,
            ["formats"] = new JsonArray([.. Formats.Select(FormatJson)]),
            ["inputs"] = results,
        };
    }

    static (string Status, string Reason) CheckInput(InputItem item, ConversionFormatId format, CancellationToken ct)
    {
        if (OperatingSystem.IsWindows() && item.Path.StartsWith(@"\\", StringComparison.Ordinal))
            return ("unavailable", "Conversion discovery does not open UNC or device paths.");
        try
        {
            var attrs = File.GetAttributes(item.Path);
            if (Detector.IsCloudOnly(attrs) || (attrs & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
                return ("unavailable", "Conversion discovery does not open cloud, device or linked files.");
            using var stream = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length != item.Size)
                return ("unverified", "The file size changed during discovery. List actions again.");
            var bytes = new byte[(int)item.Size];
            stream.ReadExactly(bytes);
            ct.ThrowIfCancellationRequested();
            if (stream.ReadByte() != -1)
                return ("unverified", "The file size changed during discovery. List actions again.");

            // Reuse execution's strict decoder and delimiters. An audio/image/archive header
            // that gets mistaken for text by the legacy extension hint still has to pass validation.
            var text = Handlers.DecodePlainTextForConversion(bytes);
            foreach (char ch in text)
                if (char.IsControl(ch) && ch is not ('\r' or '\n' or '\t'))
                    return ("rejected", "The file contains unsupported control characters.");
            if (format is ConversionFormatId.Csv or ConversionFormatId.Tsv &&
                Handlers.ParseDelimitedRows(text, format == ConversionFormatId.Csv ? ',' : '\t', ct).Count == 0)
                return ("rejected", "The file has no delimited records to convert.");
            return ("validated", "The complete text passed the checks for its declared input format.");
        }
        catch (ToolException)
        {
            return ("rejected", "The file did not pass the encoding or delimited-text checks.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return ("unverified", "The file could not be checked safely. List actions again if it becomes available.");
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
        var edge = route.Edge;
        var target = ById[edge.To];
        return new JsonObject
        {
            ["action"] = edge.ActionId,
            ["target"] = target.Key,
            ["extension"] = target.Extension,
            ["mime_type"] = target.MimeType,
            ["family"] = target.Family,
            ["hops"] = 1,
            ["fidelity"] = edge.Fidelity switch
            {
                ConversionFidelity.ValuesPreserved => "values_preserved",
                ConversionFidelity.LiteralTextWrapped => "literal_text_wrapped",
                _ => "rendered",
            },
            ["requirement"] = edge.Requirement == ConversionRequirement.WindowsCourierNew
                ? "windows_courier_new" : "native",
            ["available"] = route.Available,
            ["review_fidelity"] = edge.Fidelity == ConversionFidelity.Rendered,
            ["reason"] = route.Reason,
            ["detail"] = edge.Description,
            ["revalidate_on_run"] = true,
        };
    }
}
