namespace CtxDrop.Core;

public enum FileKind { Video, Image, Audio, Archive, Text, Document, Other }

/// <summary>One file the user dropped (or that came out of a dropped folder).</summary>
public sealed class InputItem
{
    public required string Path { get; init; }

    /// <summary>The folder the user's drop was relative to; used for zip entry names.</summary>
    public required string BaseDir { get; init; }

    /// <summary>The dropped folder this file was found in; null for a file dropped on its own.</summary>
    public string? Root { get; init; }

    public long Size { get; init; }
    public FileKind Kind { get; set; } = FileKind.Other;

    /// <summary>Detected container/format token, e.g. "png", "jpeg", "mp4", "webp"; documents are "word", "sheet", "slides" or "pdf".</summary>
    public string Format { get; set; } = "";

    public bool Animated { get; set; }
    public bool Readable { get; set; } = true;
    /// <summary>A cloud file (OneDrive and the like) not downloaded yet: classified by its name so the menu doesn't download it.</summary>
    public bool CloudOnly { get; set; }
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

/// <summary>External programs found on this machine (null = not available).</summary>
public sealed record Tools(string? Ffmpeg, string? Office = null);

public sealed class ToolException(string message) : Exception(message);

public enum JobStatus { Queued, Running, Done, Skipped, Failed, Canceled }

public enum JobFailureKind { ActionFailed, DiskFull, FileInUse, AccessDenied, FileNotFound, DirectoryNotFound, Io, Network, Unexpected }

/// <summary>A stable, machine-readable failure category and a safe message for the caller.</summary>
public sealed record JobFailure(JobFailureKind Kind, string Message)
{
    public string Code => Kind switch
    {
        JobFailureKind.ActionFailed => "action_failed",
        JobFailureKind.DiskFull => "disk_full",
        JobFailureKind.FileInUse => "file_in_use",
        JobFailureKind.AccessDenied => "access_denied",
        JobFailureKind.FileNotFound => "file_not_found",
        JobFailureKind.DirectoryNotFound => "directory_not_found",
        JobFailureKind.Io => "io_error",
        JobFailureKind.Network => "network_error",
        _ => "unexpected_error",
    };

    public static JobFailure FromException(Exception ex) => ex switch
    {
        ToolException => new(JobFailureKind.ActionFailed, SecretRedactor.Redact(ex.Message)),
        IOException io when io.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027)
            => new(JobFailureKind.DiskFull, "Out of disk space."),
        IOException io when io.HResult == unchecked((int)0x80070020)
            => new(JobFailureKind.FileInUse, "The file is in use by another program."),
        UnauthorizedAccessException => new(JobFailureKind.AccessDenied, "Access denied."),
        FileNotFoundException => new(JobFailureKind.FileNotFound, "The file no longer exists."),
        DirectoryNotFoundException => new(JobFailureKind.DirectoryNotFound, "The folder no longer exists."),
        HttpRequestException => new(JobFailureKind.Network, "A network request failed."),
        IOException => new(JobFailureKind.Io, SecretRedactor.Redact(ex.Message)),
        _ => new(JobFailureKind.Unexpected, "The action failed unexpectedly. Check the local run.log for details."),
    };
}

public sealed record JobResult(JobStatus Status, IReadOnlyList<string> Outputs, string? Message, string? ClipboardText,
    JobFailure? Failure = null)
{
    public static readonly JobResult Canceled = new(JobStatus.Canceled, [], "Canceled", null);
}
