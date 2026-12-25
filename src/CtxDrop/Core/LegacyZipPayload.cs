using System.IO.Compression;

namespace CtxDrop.Core;

/// <summary>Checks the bytes exposed by the ZIP decoder before the runner can publish a staged folder.</summary>
internal static class LegacyZipPayload
{
    internal const int BufferSize = 65536;

    internal static async Task ExtractAsync(ZipArchiveEntry entry, string destination, byte[] buffer,
        Action<long> copied, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            BufferSize = BufferSize,
            Options = FileOptions.Asynchronous,
        };
        // Keep the existing development-only Unix permission behaviour.
        // On the supported Windows host no Unix modes are applied.
        if (!OperatingSystem.IsWindows())
        {
            var mode = (UnixFileMode)((entry.ExternalAttributes >> 16) & 0x1FF);
            if (mode != UnixFileMode.None) options.UnixCreateMode = mode;
        }

        try
        {
            await using (var input = entry.Open())
            await using (var output = new FileStream(destination, options))
            {
                await CopyVerifiedAsync(input, output, entry.Length, entry.Crc32, buffer, copied, ct).ConfigureAwait(false);
                await output.FlushAsync(ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
        {
            throw IntegrityFailure();
        }

        ct.ThrowIfCancellationRequested();
        // Preserve ZIP's local timestamp when supported, as ExtractToFile does.
        try { File.SetLastWriteTime(destination, entry.LastWriteTime.DateTime); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        ct.ThrowIfCancellationRequested();
    }

    internal static async Task CopyVerifiedAsync(Stream input, Stream output, long length, uint expectedCrc,
        byte[] buffer, Action<long> copied, CancellationToken ct)
    {
        if (length < 0) throw IntegrityFailure();
        if (buffer.Length == 0) throw new ArgumentException("Buffer must not be empty.", nameof(buffer));

        var crc = new Crc32();
        long remaining = length;
        while (remaining > 0)
        {
            ct.ThrowIfCancellationRequested();
            int count = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(remaining, buffer.Length)), ct).ConfigureAwait(false);
            if (count == 0) throw IntegrityFailure();
            crc.Append(buffer.AsSpan(0, count));
            await output.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
            remaining -= count;
            copied(length - remaining);
        }

        // The framework may cap Deflate's decoded stream at the header size.
        // This verifies the exposed bytes, not hidden compressed stream content.
        ct.ThrowIfCancellationRequested();
        if (await input.ReadAsync(buffer.AsMemory(0, 1), ct).ConfigureAwait(false) != 0 || crc.Value != expectedCrc)
            throw IntegrityFailure();
    }

    internal static ToolException IntegrityFailure() =>
        new("The extracted ZIP entry does not match its expected size or CRC. No completed folder was saved.");
}
