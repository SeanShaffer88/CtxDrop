using System.Text.Json.Nodes;
using System.Text.Json;
using CtxDrop.Domain;
using SharpCompress.Archives;

namespace CtxDrop.Core;

/// <summary>Builds context bundles from stable local snapshots under one shared archive and output budget.</summary>
public static class ContextBundleOperations
{
    sealed class Budget { public int Entries; public long Bytes; public long Text; public bool Truncated; }

    public static async Task<JsonObject> CreateAsync(IReadOnlyList<string> paths, Settings settings, ContextExtractionOptions options, CancellationToken ct)
    {
        options.Validate();
        if (paths.Count == 0 || paths.Count > options.MaxEntries || paths.Any(p => !Path.IsPathFullyQualified(p)))
            throw new AutomationException("bad_arguments", "Give absolute file or folder paths within the context entry limit.", Automation.ExitUsage);
        var (items, problems, truncated) = Automation.Inspect(paths, settings);
        var files = new JsonArray();
        var budget = new Budget { Truncated = truncated };
        var root = Path.Combine(AppPaths.TempDir, "context-bundle-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            foreach (var item in items.OrderBy(i => i.Path, StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                if (budget.Entries >= options.MaxEntries) { budget.Truncated = true; break; }
                var logical = item.Root is null ? item.Name : Path.GetFileName(item.Root) + "/" + item.RelativePath.Replace('\\', '/');
                await AddFile(item.Path, logical, 0).ConfigureAwait(false);
            }
            var result = new JsonObject { ["ok"] = files.Any(f => f?["context"] is not null), ["schema"] = ContextBundles.Schema,
                ["files"] = files, ["problems"] = new JsonArray([.. problems.Select(p => (JsonNode?)JsonValue.Create(p))]),
                ["truncated"] = budget.Truncated, ["budgeted_bytes"] = budget.Bytes };
            ValidateEncodedSize(result, 64L * 1024 * 1024);
            return result;
        }
        finally { ContextObjects.DeleteContextStaging(root); }

        async Task AddFile(string source, string logical, int depth, bool precharged = false)
        {
            if (budget.Entries >= options.MaxEntries) { budget.Truncated = true; return; }
            int index = ++budget.Entries;
            var extension = Path.GetExtension(source);
            if (extension.Length > 20 || extension.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '.')) extension = "";
            var frozen = Path.Combine(root, index.ToString(System.Globalization.CultureInfo.InvariantCulture) + extension);
            try
            {
                if (depth == 0 && Detector.IsCloudOnly(File.GetAttributes(source))) // copying it would download it
                {
                    files.Add(new JsonObject { ["path"] = logical, ["error"] = Detector.NotOnThisComputer });
                    return;
                }
                long remaining = precharged ? options.MaxEntryBytes : options.MaxTotalBytes - budget.Bytes;
                if (remaining <= 0) { budget.Truncated = true; return; }
                long copied = await ContextObjects.CopyBoundedAsync(source, frozen, depth == 0 ? remaining : Math.Min(options.MaxEntryBytes, remaining), ct).ConfigureAwait(false);
                if (!precharged) budget.Bytes += copied;
                var item = new InputItem { Path = frozen, BaseDir = root, Size = copied };
                Detector.Classify(item);
                if (ContextObjects.Supports(item))
                {
                    var context = await ContextObjects.ExtractAsync(item, settings, options, ct).ConfigureAwait(false);
                    context = context with { Name = logical.Split('/')[^1] };
                    long text = context.Chunks.Sum(c => (long)c.Text.Length);
                    if (budget.Text + text > 32L * 1024 * 1024) { budget.Truncated = true; files.Add(new JsonObject { ["path"] = logical, ["error"] = "The bundle text limit was reached." }); return; }
                    budget.Text += text;
                    files.Add(new JsonObject { ["path"] = logical, ["context"] = ContextObjects.ToJson(context) });
                    if (context.Truncated) budget.Truncated = true;
                }
                else files.Add(new JsonObject { ["path"] = logical, ["error"] = "No context extractor supports this file." });
                if (options.RecurseArchives && item.Kind == FileKind.Archive)
                {
                    if (depth >= options.MaxArchiveDepth) { budget.Truncated = true; return; }
                    await ReadArchive(frozen, logical, depth + 1).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is ToolException or IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException or System.Text.Json.JsonException)
            {
                files.Add(new JsonObject { ["path"] = logical, ["error"] = "CtxDrop could not extract this file within the context limits." });
                budget.Truncated = true;
            }
        }

        async Task ReadArchive(string archivePath, string logical, int depth)
        {
            using var archive = ArchiveFactory.OpenArchive(archivePath);
            var entries = archive.Entries.Take(options.MaxEntries + 1).ToArray();
            if (entries.Length > options.MaxEntries) budget.Truncated = true;
            foreach (var entry in entries.OrderBy(e => e.Key, StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                if (entry.IsDirectory) continue;
                if (budget.Entries >= options.MaxEntries) { budget.Truncated = true; break; }
                var key = entry.Key?.Replace('\\', '/') ?? "";
                if (!SafeEntry(key) || entry.IsEncrypted || !string.IsNullOrEmpty(entry.LinkTarget)
                    || entry.Attrib is { } attr && ((attr & (int)FileAttributes.ReparsePoint) != 0 || (attr & 0xF000) == 0xA000 || ((attr >> 16) & 0xF000) == 0xA000)
                    || entry.Size < 0 || entry.Size > options.MaxEntryBytes
                    || entry.CompressedSize > 0 && entry.Size / Math.Max(1, entry.CompressedSize) > 1000)
                {
                    budget.Truncated = true;
                    files.Add(new JsonObject { ["path"] = logical + "!/" + key, ["error"] = "Unsafe, protected, linked or oversized archive entry was skipped." });
                    ++budget.Entries;
                    continue;
                }
                var extension = Path.GetExtension(key);
                if (extension.Length > 20 || extension.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '.')) extension = "";
                var staged = Path.Combine(root, "entry-" + Guid.NewGuid().ToString("N") + extension);
                try
                {
                    await using (var input = entry.OpenEntryStream())
                    await using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
                    {
                        var buffer = new byte[65536];
                        long written = 0;
                        int read;
                        while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                        {
                            written += read;
                            if (written > options.MaxEntryBytes || budget.Bytes + read > options.MaxTotalBytes)
                                throw new ToolException("The archive exceeds the expanded context byte limit.");
                            budget.Bytes += read;
                            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                        }
                    }
                    await AddFile(staged, logical + "!/" + key, depth, precharged: true).ConfigureAwait(false);
                }
                finally { try { File.Delete(staged); } catch (IOException) { } }
            }
        }
    }

    internal static bool SafeEntry(string key) => key.Length is > 0 and <= 1000 && !key.StartsWith('/') && !key.Contains(':') && !key.Contains('\0')
        && key.Split('/').All(segment => segment.Length > 0 && segment is not ("." or "..") && !segment.Any(char.IsControl));

    // Count encoded bytes without allocating another full JSON string. Escaping and structured cells can exceed raw text size.
    internal static void ValidateEncodedSize(JsonNode node, long maximum)
    {
        using var sink = new BoundedJsonSink(maximum);
        using var writer = new Utf8JsonWriter(sink, new JsonWriterOptions { Indented = true });
        node.WriteTo(writer); writer.Flush();
    }
    sealed class BoundedJsonSink(long maximum) : Stream
    {
        long written;
        public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
        public override long Length => written; public override long Position { get => written; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> buffer)
        { if (buffer.Length > maximum - written) throw new ToolException("The encoded context bundle exceeds 64 MiB. Select fewer or smaller files."); written += buffer.Length; }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
