using System.Text.Json.Nodes;
using CtxDrop.Domain;

namespace CtxDrop.Core;

/// <summary>Immutable, opt-in MCP read boundary. Qualified only for fixed local Windows NTFS folders.
/// This is an application access policy, not an operating-system sandbox.</summary>
public sealed class McpAccessPolicy : IDisposable
{
    internal const int MaxInputBytes = 4 * 1024 * 1024;
    internal const int MaxFiles = 16;
    readonly List<(string Path, WindowsRestoreHandle Handle, FileIdentity Identity)> roots = [];
    bool disposed;
    readonly SemaphoreSlim operations = new(2, 2);
    static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".txt", ".md", ".cs", ".py", ".js", ".ts", ".json", ".yaml", ".yml" };
    internal static readonly string[] QualifiedTools = ["ctxdrop_extract_context", "ctxdrop_search_context", "ctxdrop_context_schema"];

    /// <summary>Pin explicit roots once. An empty list denies every file read; settings never change these roots.</summary>
    public McpAccessPolicy(IEnumerable<string> allowedRoots)
    {
        try
        {
            foreach (var input in allowedRoots)
            {
                if (roots.Count >= 16) throw Denied();
                string path = Normalize(input).TrimEnd('\\');
                // The existing native ancestor guard requires a parent directory.
                if (path.Length <= 3) throw Unsupported();
                var drive = new DriveInfo(Path.GetPathRoot(path)!);
                if (drive.DriveType != DriveType.Fixed || !string.Equals(drive.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase)) throw Unsupported();
                var handle = WindowsRestoreHandle.Open(path, directory: true, forRemoval: false, requireLocalContent: true);
                try { roots.Add((path, handle, handle.Identity())); }
                catch { handle.Dispose(); throw; }
            }
        }
        catch (AutomationException) { Dispose(); throw; }
        catch { Dispose(); throw Denied(); }
    }

    static AutomationException Denied() => new AutomationException("permission_denied", "The restricted MCP policy does not permit this file.");
    static AutomationException Unsupported() => new AutomationException("unsupported", "Restricted file access requires a qualified fixed local Windows NTFS folder.");
    static AutomationException NotAllowed() => new AutomationException("operation_not_allowed", "This operation is unavailable in restricted MCP mode.");

    static string Normalize(string path)
    {
        if (!OperatingSystem.IsWindows()) throw Unsupported();
        if (string.IsNullOrEmpty(path) || path.Length > 4096 || path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('\\' or '/') || path.AsSpan(2).Contains(':')) throw Denied();
        string normalized = path.Replace('/', '\\');
        foreach (var part in normalized[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
            if (part is "." or ".." || part.EndsWith('.') || part.EndsWith(' ') || part.IndexOfAny(['*', '?', '"', '<', '>', '|', '\0']) >= 0) throw Denied();
        try { return Path.GetFullPath(normalized); }
        catch { throw Denied(); }
    }

    byte[] Snapshot(string input, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ct.ThrowIfCancellationRequested();
        string path = Normalize(input);
        var matches = roots.Where(root => path.StartsWith(root.Path + "\\", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length == 0) throw Denied(); // No metadata or file content access before lexical permission.
        try
        {
            using var file = WindowsRestoreHandle.Open(path, directory: false, forRemoval: false, requireLocalContent: true);
            if (!matches.Any(root => file.ContainsDirectory(root.Identity))) throw Denied();
            if (file.LinkCount != 1) throw Denied();
            long length = file.ReadableLength;
            if (length > MaxInputBytes) throw new AutomationException("input_too_large", "Restricted input exceeds 4 MiB.");
            byte[] bytes = new byte[checked((int)length)];
            for (int offset = 0; offset < bytes.Length; offset += 65536)
            {
                ct.ThrowIfCancellationRequested();
                file.ReadAt(offset, bytes.AsSpan(offset, Math.Min(65536, bytes.Length - offset)));
            }
            ct.ThrowIfCancellationRequested();
            return bytes;
        }
        catch (AutomationException) { throw; }
        catch (OperationCanceledException) { throw; }
        catch { throw Denied(); }
    }

    internal JsonObject Call(string name, JsonObject args, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ct.ThrowIfCancellationRequested();
        if (!QualifiedTools.Contains(name, StringComparer.Ordinal)) throw NotAllowed();
        string[] allowed = name switch
        {
            "ctxdrop_extract_context" => ["paths", "params"],
            "ctxdrop_search_context" => ["bundle_path", "query"],
            _ => ["name", "bundle_path"],
        };
        if (args.Any(entry => !allowed.Contains(entry.Key, StringComparer.Ordinal))) throw NotAllowed();
        if (args.TryGetPropertyValue("params", out var options) && options is not null && (options is not JsonObject parameters || parameters.Count != 0)) throw NotAllowed();
        if (name == "ctxdrop_extract_context")
        {
            if (args["paths"] is not JsonArray paths || paths.Count == 0 || paths.Count > MaxFiles) throw NotAllowed();
            var inputs = paths.Select(node => node is JsonValue value && value.TryGetValue<string>(out var path) ? path : throw Denied()).ToArray();
            // Authorize all path shapes and extensions before any selected file is read.
            foreach (string path in inputs)
            {
                var full = Normalize(path);
                if (!roots.Any(root => full.StartsWith(root.Path + "\\", StringComparison.OrdinalIgnoreCase))) throw Denied();
                if (!TextExtensions.Contains(Path.GetExtension(full))) throw NotAllowed();
            }
            var objects = new JsonArray();
            foreach (string path in inputs)
                objects.Add(ContextObjects.ToJson(ContextObjects.ExtractTextSnapshot(Path.GetFileName(path), Snapshot(path, ct), ct)));
            return new JsonObject { ["ok"] = true, ["schema"] = ContextObjects.Schema, ["objects"] = objects, ["problems"] = new JsonArray(), ["truncated"] = false };
        }
        string argument = name == "ctxdrop_search_context" ? "query" : "name";
        if (args[argument] is not JsonValue argumentValue || !argumentValue.TryGetValue<string>(out var text)) throw NotAllowed();
        if (name == "ctxdrop_search_context" && (string.IsNullOrWhiteSpace(text) || text.Length > 1000)) throw NotAllowed();
        if (name == "ctxdrop_context_schema" && !ContextBundles.SchemaNames.Contains(text, StringComparer.Ordinal)) throw NotAllowed();
        JsonObject? bundle = null;
        if (args["bundle_path"] is { } raw)
        {
            if (raw is not JsonValue value || !value.TryGetValue<string>(out var path)) throw Denied();
            bundle = ContextRequests.ParseBundle(Snapshot(path, ct));
        }
        try
        {
            if (name == "ctxdrop_search_context")
            {
                if (bundle is null) throw Denied();
                return ContextBundles.Search(bundle, text, 20);
            }
            return bundle is null ? ContextBundles.OutputSchema(text) : ContextBundles.Project(bundle, text);
        }
        catch (ArgumentException) { throw new AutomationException("bad_arguments", "Invalid restricted context arguments.", Automation.ExitUsage); }
    }

    internal async Task<JsonObject> CallAsync(string name, JsonObject args, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // Never queue unbounded workers. Leave the stdio loop free to receive cancellation.
        if (!operations.Wait(0)) throw NotAllowed();
        try { return await Task.Run(() => Call(name, args, ct), ct).ConfigureAwait(false); }
        finally { operations.Release(); }
    }

    /// <summary>Release pinned root handles when the server ends.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var root in roots) root.Handle.Dispose();
        roots.Clear();
    }
}
