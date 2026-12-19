using System.Text.RegularExpressions;

namespace CtxDrop.Core;

public static partial class ContextObjects
{
    static readonly Regex CodeOutline = new(@"^\s*(?:(?:public|private|protected|internal|static|export|async|abstract|sealed|partial|override)\s+)*(?:(?:class|interface|struct|record|enum|def|function|fn|func|module)\s+([\p{L}_$][\w$]*)|(?:[\w<>,?\[\].]+\s+)+([\p{L}_$][\w$]*)\s*\([^;]*\)\s*(?:\{|=>))", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    static readonly Regex CodeImport = new(@"^\s*(?:import\b|from\s+\S+\s+import\b|using\s+[\w.]+\s*;|#\s*include\b|require\s*\(|use\s+|mod\s+)", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    static readonly Regex CodeRoute = new(@"(?:\[Http(?:Get|Post|Put|Delete|Patch)|\[Route\(|@(?:app|router)\.(?:get|post|put|delete|patch)\(|\b(?:app|router)\.(?:get|post|put|delete|patch)\s*\(|\bMap(?:Get|Post|Put|Delete|Patch)\s*\()", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    static readonly Regex ConfigKey = new(@"^\s*(?:[""'](?<key>[^""'\r\n]{1,200})[""']|(?<key>[\p{L}_][\w.-]{0,199}))\s*[:=]", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    /// <summary>Heuristic outlines supplement exact raw code chunks; they are not a syntax tree or dependency resolver.</summary>
    internal static void CodeSummary(string text, string extension, List<ContextChunk> chunks, List<string> notes, CancellationToken ct,
        bool structureOnly = false, int maxChunks = MaxChunks)
    {
        notes.Add("Code outline, imports, routes and configuration keys use line patterns. They can include comments or miss multiline syntax.");
        chunks.Add(new("language", extension.TrimStart('.'), new()));
        var lines = Lines(text);
        bool config = extension is ".json" or ".jsonc" or ".yaml" or ".yml" or ".toml" or ".ini" or ".cfg" or ".conf" or ".xml";
        for (int i = 0; i < lines.Length && chunks.Count <= maxChunks; i++)
        {
            ct.ThrowIfCancellationRequested();
            var line = lines[i];
            if (line.Length > 20_000) { notes.Add($"Skipped code analysis for long line {i + 1}."); continue; }
            string? type = CodeImport.IsMatch(line) ? "import" : CodeRoute.IsMatch(line) ? "route" : null;
            var outline = type is null ? CodeOutline.Match(line) : null;
            if (outline?.Success == true) type = "outline";
            if (config && ConfigKey.Match(line) is { Success: true } key)
                chunks.Add(new("config-key", key.Groups["key"].Value, new(LineStart: i + 1, LineEnd: i + 1)));
            if (type is not null)
            {
                string match = structureOnly
                    ? outline is { Success: true } ? outline.Groups[1].Success ? outline.Groups[1].Value : outline.Groups[2].Value : ""
                    : line.Trim();
                chunks.Add(new(type, match, new(LineStart: i + 1, LineEnd: i + 1)));
            }
        }
    }
}
