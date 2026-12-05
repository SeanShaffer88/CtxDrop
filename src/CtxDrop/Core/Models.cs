namespace CtxDrop.Core;

public enum FileKind { Video, Image, Audio, Archive, Text, Other }

/// <summary>One file the user dropped (or that came out of a dropped folder).</summary>
public sealed class InputItem
{
    public required string Path { get; init; }

    /// <summary>The folder the user's drop was relative to; used for zip entry names.</summary>
    public required string BaseDir { get; init; }

    public long Size { get; init; }
    public FileKind Kind { get; set; } = FileKind.Other;

    /// <summary>Detected container/format token, e.g. "png", "jpeg", "mp4", "webp".</summary>
    public string Format { get; set; } = "";

    public bool Animated { get; set; }
    public bool Readable { get; set; } = true;
    public string? Note { get; set; }

    public string Name => System.IO.Path.GetFileName(Path);
    public string Ext => System.IO.Path.GetExtension(Path).ToLowerInvariant();
    public string Stem => System.IO.Path.GetFileNameWithoutExtension(Path);
    public string Dir => System.IO.Path.GetDirectoryName(Path) ?? "";
    public string RelativePath => System.IO.Path.GetRelativePath(BaseDir, Path);

    /// <summary>Whether GDI+ (System.Drawing) can decode this file without FFmpeg.</summary>
    public bool GdiDecodable =>
        Kind == FileKind.Image && (Format is "png" or "jpeg" or "gif" or "bmp" or "tiff" or "ico");

    public override string ToString() => $"{Name} [{Kind}/{Format}]";
}

public sealed record Tools(string? Ffmpeg);

public sealed class ToolException(string message) : Exception(message);

public enum JobStatus { Queued, Running, Done, Skipped, Failed, Canceled }

public sealed record JobResult(JobStatus Status, IReadOnlyList<string> Outputs, string? Message, string? ClipboardText)
{
    public static readonly JobResult Canceled = new(JobStatus.Canceled, [], "Canceled", null);
}
