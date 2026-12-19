using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CtxDrop.Core;

internal static class CodeStructure
{
    internal const string ActionId = "text.code.structure";
    internal const int MaxBytes = 256 * 1024, MaxMatches = 1000;
    internal static readonly string[] Extensions =
        [".cs", ".js", ".mjs", ".ts", ".jsx", ".tsx", ".py", ".rb", ".go", ".rs", ".java", ".kt", ".c", ".h", ".cpp", ".hpp", ".cc", ".lua", ".sh", ".ps1"];
    static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    static readonly Encoding Utf16Le = new UnicodeEncoding(false, false, true);
    static readonly Encoding Utf16Be = new UnicodeEncoding(true, false, true);

    internal static bool IsCandidate(ReadOnlySpan<byte> head, InputItem item) =>
        item.Readable && !item.CloudOnly && item.Kind == FileKind.Text && item.Size is > 0 and <= MaxBytes
        && Extensions.Contains(item.Ext, StringComparer.Ordinal) && head.Length > 0 && Detector.LooksLikeText(head);

    internal sealed record Hint(string kind, int? line, string? identifier);
    internal sealed record Report(string schema, string extension, bool heuristic, bool truncated, Hint[] hints);

    internal static Report Read(string path, string ext, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Extensions.Contains(ext, StringComparer.Ordinal)) throw Unsupported();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096);
        if (stream.Length is <= 0 or > MaxBytes) throw Unsupported();
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        ct.ThrowIfCancellationRequested();
        if (stream.ReadByte() != -1 || Detector.Sniff(bytes.AsSpan(0, Math.Min(bytes.Length, Detector.HeaderSize)), ext) is not null)
            throw Unsupported();
        string text;
        try { text = Decode(bytes); }
        catch (DecoderFallbackException) { throw Unsupported(); }
        if (text.Length == 0 || text.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t' or '\f')))
            throw Unsupported();

        var chunks = new List<ContextChunk>();
        var notes = new List<string>();
        try { ContextObjects.CodeSummary(text, ext, chunks, notes, ct, structureOnly: true, maxChunks: MaxMatches + 1); }
        catch (RegexMatchTimeoutException) { throw new ToolException("The line-pattern scan reached its time limit. No report was written."); }

        // Omit source lines and route arguments: reports may be shared separately from the original file.
        var hints = chunks.Skip(1).Take(MaxMatches)
            .Select(c => new Hint(c.Type, c.Loc.LineStart, c.Type == "outline" && c.Text.Length > 0 ? c.Text : null))
            .ToArray();
        return new("ctxdrop.code-structure/1", ext.TrimStart('.'), true, chunks.Count > MaxMatches + 1 || notes.Count > 1, hints);
    }

    static string Decode(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith(new byte[] { 0xFF, 0xFE }) ? Utf16Le.GetString(bytes[2..])
        : bytes.StartsWith(new byte[] { 0xFE, 0xFF }) ? Utf16Be.GetString(bytes[2..])
        : Utf8.GetString(bytes.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }) ? bytes[3..] : bytes);

    static ToolException Unsupported() =>
        new("Use a non-empty UTF-8 or BOM-marked UTF-16 source file of at most 256 KiB.");
}

public static partial class ActionRegistry
{
    static void AddCodeStructure(List<DropAction> actions) => actions.Add(new DropAction
    {
        Id = CodeStructure.ActionId, Title = "Save code structure", Section = Sections.Text,
        Detail = "List probable declarations, import and route lines in JSON. Does not run code.",
        Accepts = item => item.Readable && !item.CloudOnly && item.HasCodeStructure,
        Selection = items => items.Count > 32 ? "accepts at most 32 source files" : null,
        Descriptor = new ActionDescriptor(CodeStructure.ActionId, "Save code structure", Sections.Text,
            PackCatalog.PackForSection(Sections.Text).Id, CodeStructure.Extensions, Capability.None, ActionKind.Native,
            OutputExtension: "json", NativeHandlerId: CodeStructure.ActionId),
        Run = Handlers.ExportCodeStructure,
        PlannedOutput = (item, _) => PlannedName.FromSuffix(item, "_structure", ".json"),
    });
}

internal static partial class Handlers
{
    internal static async Task ExportCodeStructure(JobContext context, CancellationToken ct)
    {
        var report = CodeStructure.Read(context.Item.Path, context.Item.Ext, ct);
        var output = context.NewSuffixed("_structure", ".json");
        await using var stream = new FileStream(output.TempPath, FileMode.CreateNew, FileAccess.Write);
        await JsonSerializer.SerializeAsync(stream, report, new JsonSerializerOptions { WriteIndented = true }, ct).ConfigureAwait(false);
    }
}
