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
    JobFailure? Failure = null, string? BackupBatchId = null)
{
    public static readonly JobResult Canceled = new(JobStatus.Canceled, [], "Canceled", null);
}
