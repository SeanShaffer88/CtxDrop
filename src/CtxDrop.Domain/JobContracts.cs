namespace CtxDrop.Domain;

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

    /// <summary>Returns only a stable code for a failed job. Safe to copy without job text or filenames.</summary>
    public static string? ShareableCode(JobResult result) =>
        result.Status == JobStatus.Failed ? result.Failure?.Code ?? "action_failed" : null;

    public static JobFailure FromException(Exception ex) => ex switch
    {
        ToolException => new(JobFailureKind.ActionFailed, SecretRedactor.Redact(ex.Message)),
        IOException io when io.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027)
            => new(JobFailureKind.DiskFull, "The disk is full."),
        IOException io when io.HResult == unchecked((int)0x80070020)
            => new(JobFailureKind.FileInUse, "Another program uses the file."),
        UnauthorizedAccessException => new(JobFailureKind.AccessDenied, "Access is denied."),
        FileNotFoundException => new(JobFailureKind.FileNotFound, "CtxDrop cannot find the file."),
        DirectoryNotFoundException => new(JobFailureKind.DirectoryNotFound, "CtxDrop cannot find the folder."),
        HttpRequestException => new(JobFailureKind.Network, "The network connection failed."),
        IOException => new(JobFailureKind.Io, SecretRedactor.Redact(ex.Message)),
        _ => new(JobFailureKind.Unexpected, "The action failed because of an unexpected problem. Look in the local run.log file for the details."),
    };
}

public sealed record JobResult(JobStatus Status, IReadOnlyList<string> Outputs, string? Message, string? ClipboardText,
    JobFailure? Failure = null, string? BackupBatchId = null)
{
    public static readonly JobResult Canceled = new(JobStatus.Canceled, [], "Canceled", null);
}
