namespace CtxDrop.Core;

/// <summary>Explicit extraction tiers and hard ceilings. Speech and video OCR never start by default.</summary>
public sealed record ContextExtractionOptions
{
    public bool AnalyzeData { get; init; } = true;
    public bool AnalyzeCode { get; init; } = true;
    /// <summary>Explicit request only; ordinary context never exports form dictionaries or answers.</summary>
    public bool IncludePdfFormValues { get; init; }
    public bool Speech { get; init; }
    public bool Silence { get; init; }
    public bool VideoFrames { get; init; }
    public bool FrameOcr { get; init; }
    public bool RecurseArchives { get; init; }
    public string? WhisperModel { get; init; }
    public string Language { get; init; } = "en";
    public int MaxFrames { get; init; } = 20;
    public double SceneThreshold { get; init; } = .3;
    public int MaxArchiveDepth { get; init; } = 3;
    public int MaxEntries { get; init; } = 1000;
    public long MaxEntryBytes { get; init; } = 32L * 1024 * 1024;
    public long MaxTotalBytes { get; init; } = 256L * 1024 * 1024;
    public TimeSpan ToolTimeout { get; init; } = TimeSpan.FromMinutes(10);

    internal void Validate()
    {
        if (MaxFrames is < 1 or > 100 || !double.IsFinite(SceneThreshold) || SceneThreshold is < .01 or > 1
            || MaxArchiveDepth is < 0 or > 5 || MaxEntries is < 1 or > 5000 || MaxEntryBytes is < 1 or > 64L * 1024 * 1024
            || MaxTotalBytes < MaxEntryBytes || MaxTotalBytes > 1024L * 1024 * 1024 || ToolTimeout <= TimeSpan.Zero || ToolTimeout > TimeSpan.FromHours(2)
            || Language.Length is < 2 or > 10 || Language.Any(c => !char.IsAsciiLetter(c) && c != '-'))
            throw new ArgumentException("Context extraction options exceed the supported limits.");
        if (FrameOcr && !VideoFrames) throw new ArgumentException("Frame OCR requires video frames.");
        if (Speech && (string.IsNullOrWhiteSpace(WhisperModel) || !Path.IsPathFullyQualified(WhisperModel) || !File.Exists(WhisperModel)))
            throw new ToolException("Speech extraction needs an explicit local whisper.cpp model file.");
    }
}

public static partial class ContextObjects
{
    /// <summary>Extracts from a stable, bounded snapshot so file identity describes the bytes that were parsed.</summary>
    public static async Task<ContextObject> ExtractAsync(InputItem item, Settings settings, ContextExtractionOptions options, CancellationToken ct)
    {
        options.Validate();
        var dir = Path.Combine(AppPaths.TempDir, "context-snapshot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var snapshot = Path.Combine(dir, item.Name);
            await CopyBoundedAsync(item.Path, snapshot, options.MaxTotalBytes, ct).ConfigureAwait(false);
            var frozen = new InputItem { Path = snapshot, BaseDir = dir, Size = new FileInfo(snapshot).Length, Kind = item.Kind,
                Format = item.Format, Animated = item.Animated, Readable = item.Readable };
            return await ExtractCoreAsync(frozen, settings, options, ct).ConfigureAwait(false);
        }
        finally { DeleteContextStaging(dir); }
    }

    internal static async Task<long> CopyBoundedAsync(string source, string destination, long limit, CancellationToken ct)
    {
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
        if (input.Length > limit) throw new ToolException("The file exceeds the context byte limit.");
        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
        long total = 0;
        var buffer = new byte[65536];
        int read;
        while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > limit) throw new ToolException("The file exceeds the context byte limit.");
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
        }
        return total;
    }

    internal static void DeleteContextStaging(string directory)
    {
        try { Directory.Delete(directory, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Context staging cleanup failed", ex); }
    }
}
