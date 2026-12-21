namespace CtxDrop.Core;

internal enum SubtitleInputRole { Mp4Video, TimedSubtitle }

/// <summary>Owns one independent tool input while denying writes/deletes to the selected source.</summary>
internal sealed class ExternalActionInput : IDisposable
{
    readonly WindowsRestoreHandle source;
    WindowsRestoreHandle? directory;
    FileIdentity? snapshotIdentity, directoryIdentity;
    string? privateDirectory;
    public string Path { get; private set; } = "";
    internal string? ImageDemuxer { get; private set; }
    internal string? SubtitleDemuxer { get; private set; }
    internal FileIdentity SourceIdentity => source.Identity();

    ExternalActionInput(WindowsRestoreHandle source) => this.source = source;

    internal static Task<ExternalActionInput> CreateAsync(ActionDescriptor descriptor, string sourcePath, CancellationToken ct) =>
        CreateCoreAsync(descriptor, sourcePath, ct, null, null);

    internal static Task<ExternalActionInput> CreateSubtitleAsync(SubtitleInputRole role, string path, CancellationToken ct,
        FileIdentity? distinctFrom = null) => CreateCoreAsync(null, path, ct, role, distinctFrom);

    static async Task<ExternalActionInput> CreateCoreAsync(ActionDescriptor? descriptor, string sourcePath, CancellationToken ct,
        SubtitleInputRole? role, FileIdentity? distinctFrom)
    {
        bool avif = descriptor is not null && ExternalActions.DepthRows.Any(row => row.Id == "image.avif" && ReferenceEquals(row, descriptor));
        if (role is not null && role is not (SubtitleInputRole.Mp4Video or SubtitleInputRole.TimedSubtitle))
            throw new ArgumentOutOfRangeException(nameof(role));
        if (role is null && !avif)
            throw new ToolException("This external action has no supported input-preservation policy.");
        sourcePath = System.IO.Path.GetFullPath(sourcePath);
        WindowsRestoreHandle held;
        try { held = WindowsRestoreHandle.Open(sourcePath, false, false, requireLocalContent: true); }
        catch (IOException) { throw new ToolException("The selected input cannot be protected. Use an unlocked local NTFS file without links or offline placeholders."); }
        var input = new ExternalActionInput(held);
        try
        {
            ct.ThrowIfCancellationRequested();
            if (distinctFrom is not null && held.Identity() == distinctFrom)
                throw new ToolException("Subtitle embedding requires two distinct source file identities; aliases and hard links are refused.");
            if (role is not null && held.ReadableLength > (role == SubtitleInputRole.Mp4Video ? SubtitleEmbedding.MaxVideoBytes : SubtitleEmbedding.MaxSubtitleBytes))
                throw new ToolException("Subtitle embedding requires MP4 input at most 256 MiB and timed UTF-8 subtitles at most 2 MiB.");
            if (avif && held.ReadableLength > 64L * 1024 * 1024)
                throw new ToolException("AVIF input exceeds the 64 MiB limit.");
            {
                var parents = WindowsRestoreHandle.PinParent(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ctxdrop-input-preflight.tmp"), requireLocalContent: true);
                try
                {
                    input.privateDirectory = Directory.CreateTempSubdirectory("ctxdrop-input-").FullName;
                    input.directory = WindowsRestoreHandle.Open(input.privateDirectory, true, false, requireLocalContent: true);
                    input.directoryIdentity = input.directory.Identity();
                }
                catch (IOException) { throw new ToolException($"Cannot identify the owned staging folder. If created, it was retained for review: {input.privateDirectory}"); }
                finally { WindowsRestoreHandle.DisposeParents(parents); }
                input.Path = System.IO.Path.Combine(input.privateDirectory, role == SubtitleInputRole.Mp4Video ? "video.bin" :
                    role is SubtitleInputRole.TimedSubtitle ? "subtitles.bin" : avif ? "input.bin" : System.IO.Path.GetFileName(sourcePath));
            }
            using (var copy = new FileStream(input.Path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536, FileOptions.Asynchronous))
            {
                try { input.snapshotIdentity = WindowsRestoreHandle.Identity(copy.SafeFileHandle); }
                catch (IOException) { throw new ToolException($"Cannot identify the owned staging file. It was retained for review: {input.Path}"); }
                byte[] buffer = new byte[65536];
                long length = held.ReadableLength;
                for (long offset = 0; offset < length;)
                {
                    ct.ThrowIfCancellationRequested();
                    int count = (int)Math.Min(buffer.Length, length - offset);
                    held.ReadAt(offset, buffer.AsSpan(0, count));
                    await copy.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
                    offset += count;
                }
                File.SetLastWriteTimeUtc(copy.SafeFileHandle, File.GetLastWriteTimeUtc(sourcePath));
            }
            if (avif || role is not null)
            {
                using var staged = WindowsRestoreHandle.Open(input.Path, false, false, requireLocalContent: true);
                if (staged.Identity() != input.snapshotIdentity || staged.ReadableLength != held.ReadableLength)
                    throw new ToolException("The staged input identity or length changed before validation.");
                if (role is not null)
                {
                    input.SubtitleDemuxer = SubtitleEmbedding.ValidateInput(role.Value, staged, System.IO.Path.GetExtension(sourcePath), ct);
                    return input;
                }
                byte[] header = new byte[16];
                if (staged.ReadableLength < header.Length) throw new ToolException("AVIF input is not a supported still-image signature.");
                staged.ReadAt(0, header);
                string extension = System.IO.Path.GetExtension(sourcePath).ToLowerInvariant();
                input.ImageDemuxer = extension switch
                {
                    ".png" when header.AsSpan(0, 8).SequenceEqual(new byte[] {137,80,78,71,13,10,26,10}) => "png_pipe",
                    ".jpg" or ".jpeg" when header[0] == 255 && header[1] == 216 && header[2] == 255 => "jpeg_pipe",
                    ".bmp" when header[0] == 'B' && header[1] == 'M' => "bmp_pipe",
                    ".tif" or ".tiff" when header.AsSpan(0,4).SequenceEqual("II*\0"u8) || header.AsSpan(0,4).SequenceEqual("MM\0*"u8) => "tiff_pipe",
                    ".webp" when header.AsSpan(0,4).SequenceEqual("RIFF"u8) && header.AsSpan(8,4).SequenceEqual("WEBP"u8) => "webp_pipe",
                    ".gif" when header.AsSpan(0,6).SequenceEqual("GIF87a"u8) || header.AsSpan(0,6).SequenceEqual("GIF89a"u8) => "gif",
                    _ => throw new ToolException("AVIF input extension and supported still-image signature must match. HEIC, HEIF, playlists and protocol inputs are not supported."),
                };
            }
            return input;
        }
        catch { input.Dispose(); throw; }
    }

    public void Dispose()
    {
        try
        {
            bool exists = false;
            if (Path.Length > 0)
            {
                try { _ = File.GetAttributes(Path); exists = true; }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
            // Only definitive absence may bypass identity checks. Unexpected types, links,
            // and access failures must not permit publication or delete replacement data.
            if (snapshotIdentity is null && exists)
                throw new IOException($"The staged file identity is unavailable; the file was retained for review: {Path}");
            if (snapshotIdentity is not null && exists)
            {
                using var snapshot = WindowsRestoreHandle.Open(Path, false, true, requireLocalContent: true);
                if (snapshot.Identity() != snapshotIdentity) throw new IOException("The staged input identity changed; it was not removed.");
                snapshot.Remove();
            }
            directory?.Dispose(); directory = null;
            if (privateDirectory is not null && directoryIdentity is not null)
            {
                using var folder = WindowsRestoreHandle.Open(privateDirectory, true, true, requireLocalContent: true);
                if (folder.Identity() != directoryIdentity) throw new IOException("The staging folder identity changed; it was not removed.");
                folder.Remove(); // Empty only. Never traverse or recursively delete tool-created entries.
            }
        }
        finally { directory?.Dispose(); source.Dispose(); }
    }
}
