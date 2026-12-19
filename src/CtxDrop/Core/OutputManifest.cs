using System.Text.Json.Nodes;

namespace CtxDrop.Core;

/// <summary>Projects the current run's already-measured output evidence. No file or journal is opened.</summary>
internal static class OutputManifest
{
    // Do not retain the full undo records, which can contain many folder children.
    internal sealed record Evidence(string Path, bool IsFolder, long? Size, string? Sha256);

    internal static JsonObject Build(IEnumerable<(JobResult Result, List<Evidence>? Evidence)> groups)
    {
        var entries = new JsonArray();
        int resultIndex = 0;
        foreach (var (result, evidence) in groups)
        {
            if (result.Status == JobStatus.Done)
            {
                var byPath = new Dictionary<string, Evidence?>(PathIdentity.Comparer);
                if (evidence is not null)
                    foreach (var item in evidence)
                        if (!byPath.TryAdd(item.Path, item)) byPath[item.Path] = null;
                for (int outputIndex = 0; outputIndex < result.Outputs.Count; outputIndex++)
                {
                    byPath.TryGetValue(result.Outputs[outputIndex], out var proof);
                    var entry = new JsonObject
                    {
                        ["result_index"] = resultIndex,
                        ["output_index"] = outputIndex,
                        ["status"] = proof?.IsFolder == true ? "folder_not_hashed" : "unavailable",
                    };
                    if (proof is { IsFolder: false, Size: >= 0, Sha256: { Length: 64 } sha }
                        && sha.All(char.IsAsciiHexDigit))
                    {
                        entry["status"] = "measured";
                        entry["bytes"] = proof.Size!.Value;
                        entry["sha256"] = sha.ToLowerInvariant();
                    }
                    entries.Add(entry);
                }
            }
            resultIndex++;
        }
        return new()
        {
            ["schema"] = "ctxdrop.output-manifest/1",
            ["algorithm"] = "sha256",
            ["entries"] = entries,
        };
    }
}
