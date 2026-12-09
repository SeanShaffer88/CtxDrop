namespace CtxDrop.Domain;

/// <summary>Valid lifecycle transitions for a queued job.</summary>
public static class JobStatusRules
{
    public static bool IsTerminal(JobStatus status) =>
        status is JobStatus.Done or JobStatus.Skipped or JobStatus.Failed or JobStatus.Canceled;

    public static bool CanTransition(JobStatus current, JobStatus next) =>
        current == next || (current, next) switch
        {
            (JobStatus.Queued, JobStatus.Running or JobStatus.Canceled) => true,
            (JobStatus.Running, JobStatus.Done or JobStatus.Skipped or JobStatus.Failed or JobStatus.Canceled) => true,
            _ => false,
        };

    public static JobStatus Advance(JobStatus current, JobStatus next)
    {
        if (!CanTransition(current, next))
            throw new InvalidOperationException($"Invalid job status transition: {current} → {next}.");
        return next;
    }
}
