using System.Buffers.Binary;
using System.Text.Json.Nodes;
using Parquet;

namespace CtxDrop.Core;

/// <summary>Footer-only inspector for a local, plain Parquet file. No row, page, or external chunk is read.</summary>
internal static class ParquetInspection
{
    internal const long MaxFileBytes = 64L * 1024 * 1024;
    internal const int MaxFooterBytes = 1024 * 1024;
    const int MaxSchemaNodes = 512;
    const int MaxRowGroups = 1000;
    const int MaxSchemaDepth = 16;

    internal static bool Accepts(InputItem item) => item.Readable && !item.CloudOnly
        && item.Ext == ".parquet" && item.HasParquetHeader && item.Size is >= 13 and <= MaxFileBytes;

    internal static async Task<JsonObject> ReadAsync(InputItem item, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Accepts(item) || Detector.IsCloudOnly(File.GetAttributes(item.Path)))
            throw new ToolException("Select a readable local Parquet file of at most 64 MiB.");

        // With buffering disabled, deliberately read only the first four bytes and the footer.
        // Give the parser a separate memory stream that cannot seek into the original data pages.
        using var input = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 1,
            FileOptions.Asynchronous | FileOptions.RandomAccess);
        long size = input.Length;
        if (size is < 13 or > MaxFileBytes)
            throw new ToolException("The Parquet file is incomplete or exceeds the 64 MiB inspection limit.");

        var magic = new byte[4];
        await input.ReadExactlyAsync(magic, ct).ConfigureAwait(false);
        input.Position = size - 8;
        var tail = new byte[8];
        await input.ReadExactlyAsync(tail, ct).ConfigureAwait(false);
        if (!magic.AsSpan().SequenceEqual("PAR1"u8) || !tail.AsSpan(4).SequenceEqual("PAR1"u8))
            throw new ToolException("CtxDrop requires plain PAR1 headers and footers for Parquet inspection.");
        int footerSize = BinaryPrimitives.ReadInt32LittleEndian(tail);
        if (footerSize <= 0 || footerSize > MaxFooterBytes || footerSize > size - 12)
            throw new ToolException("The Parquet footer length is invalid or exceeds the 1 MiB inspection limit.");

        var footerOnly = new byte[footerSize + 12];
        magic.CopyTo(footerOnly, 0);
        tail.CopyTo(footerOnly, footerOnly.Length - tail.Length);
        input.Position = size - 8 - footerSize;
        await input.ReadExactlyAsync(footerOnly.AsMemory(4, footerSize), ct).ConfigureAwait(false);
        using var view = new MemoryStream(footerOnly, writable: false);
        try
        {
            await using var reader = await ParquetReader.CreateAsync(view, cancellationToken: ct).ConfigureAwait(false);
            var metadata = reader.Metadata ?? throw new ToolException("The Parquet footer has no file metadata.");
            if (metadata.EncryptionAlgorithm is not null || metadata.FooterSigningKeyMetadata is not null)
                throw new ToolException("Encrypted Parquet metadata is not supported.");
            if (metadata.Schema.Count is < 2 or > MaxSchemaNodes || reader.RowGroupCount > MaxRowGroups)
                throw new ToolException("The Parquet schema or row group count exceeds the inspection limit.");

            // Parquet stores the schema as a depth-first flat list. Walk it
            // iteratively and publish only columns, physical types and repetition.
            var parents = new Stack<(string? Name, int Remaining)>();
            var columns = new JsonArray();
            parents.Push((null, 1));
            bool root = true;
            foreach (var node in metadata.Schema)
            {
                ct.ThrowIfCancellationRequested();
                while (parents.Count > 0 && parents.Peek().Remaining == 0) parents.Pop();
                if (parents.Count == 0 || parents.Count > MaxSchemaDepth + 1)
                    throw new ToolException("The Parquet schema tree is invalid or too deep.");
                var parent = parents.Pop();
                parents.Push((parent.Name, parent.Remaining - 1));
                int children = node.NumChildren ?? 0;
                if (children < 0 || children > MaxSchemaNodes || (node.Type is null) != (children > 0)
                    || string.IsNullOrEmpty(node.Name) || node.Name.Length > 1024 || (root && children == 0))
                    throw new ToolException("The Parquet schema contains an invalid field.");
                if (children > 0)
                    parents.Push((root ? null : node.Name, children));
                else
                {
                    if (node.RepetitionType is not { } repetition)
                        throw new ToolException("The Parquet column has no repetition type.");
                    var path = parents.Reverse().Select(p => p.Name).OfType<string>().Append(node.Name);
                    columns.Add(new JsonObject
                    {
                        ["path"] = new JsonArray(path.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray()),
                        ["physical_type"] = node.Type!.Value.ToString(),
                        ["repetition"] = repetition.ToString(),
                    });
                }
                root = false;
            }
            if (parents.Any(p => p.Remaining != 0) || columns.Count == 0)
                throw new ToolException("The Parquet schema tree is incomplete.");

            long rows = 0;
            foreach (var group in metadata.RowGroups)
            {
                ct.ThrowIfCancellationRequested();
                if (group.NumRows < 0 || group.NumRows > long.MaxValue - rows)
                    throw new ToolException("The Parquet footer contains an invalid row count.");
                rows += group.NumRows;
            }
            if (rows != metadata.NumRows)
                throw new ToolException("The Parquet footer row count disagrees with its row groups.");

            return new JsonObject
            {
                ["schema"] = "ctxdrop.parquet-metadata/1",
                ["row_count"] = rows,
                ["row_group_count"] = reader.RowGroupCount,
                ["columns"] = columns,
                ["note"] = "Counts are from the file footer. Data pages, row values and column statistics were not inspected.",
            };
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or ToolException or OutOfMemoryException))
        {
            // Do not include decoder errors: they can contain source metadata.
            throw new ToolException("CtxDrop could not read the Parquet footer metadata.");
        }
    }
}
