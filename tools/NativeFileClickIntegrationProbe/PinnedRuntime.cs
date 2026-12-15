using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

internal sealed record RuntimeFile(string Name, string Sha256);
internal sealed record RuntimeManifest(string Schema, string Revision, RuntimeFile[] Files);

/// <summary>Load only controller-hashed managed dependencies copied from the actual native app snapshot.</summary>
internal sealed class PinnedRuntime : IDisposable
{
    readonly Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase);
    readonly List<SafeFileHandle> held = [];
    internal RuntimeManifest Manifest { get; }
    internal PinnedRuntime(string expectedHash, string revision)
    {
        byte[] bytes = Fixtures.ReadBounded(Path.Combine(AppContext.BaseDirectory, "runtime-manifest.json"), 65536);
        Fixtures.Require(Convert.ToHexString(SHA256.HashData(bytes)).Equals(expectedHash, StringComparison.OrdinalIgnoreCase), "Runtime manifest changed.");
        Manifest = JsonSerializer.Deserialize<RuntimeManifest>(bytes) ?? throw new InvalidDataException("Missing runtime manifest.");
        Fixtures.Require(Manifest.Schema == "ctxdrop.live-file-click-runtime/1" && Regex.IsMatch(revision, "\\A[0-9a-f]{40}\\z") && Manifest.Revision == revision, "Runtime source mismatch.");
        Fixtures.Require(Manifest.Files.Length is >= 2 and <= 128, "Runtime file count exceeds its bound.");
        try
        {
            foreach (var file in Manifest.Files)
            {
                Fixtures.Require(Regex.IsMatch(file.Name, "\\A[A-Za-z0-9._-]+\\.dll\\z") && Regex.IsMatch(file.Sha256, "\\A[a-fA-F0-9]{64}\\z"), "Invalid pinned runtime member.");
                string path = Path.Combine(AppContext.BaseDirectory, file.Name);
                Fixtures.Require(files.TryAdd(Path.GetFileNameWithoutExtension(file.Name), path), "Duplicate pinned assembly.");
                held.Add(Fixtures.HoldFile(path, file.Sha256, 32 * 1024 * 1024));
            }
            Fixtures.Require(files.ContainsKey("CtxDrop") && files.ContainsKey("CtxDrop.Domain"), "The real application and domain assemblies are required.");
            string? version = System.Diagnostics.FileVersionInfo.GetVersionInfo(files["CtxDrop"]).ProductVersion;
            Fixtures.Require(version?.Split('+').LastOrDefault() == revision, "Application informational version does not match the selected source.");
            AssemblyLoadContext.Default.Resolving += Resolve;
        }
        catch { foreach (var handle in held) handle.Dispose(); throw; }
    }
    Assembly? Resolve(AssemblyLoadContext context, AssemblyName requested) => requested.Name is { } name && files.TryGetValue(name, out string? path) ? context.LoadFromAssemblyPath(path) : null;
    public void Dispose() { AssemblyLoadContext.Default.Resolving -= Resolve; foreach (var handle in held) handle.Dispose(); }
}
