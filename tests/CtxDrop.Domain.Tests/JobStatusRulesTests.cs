namespace CtxDrop.Domain.Tests;

public class JobStatusRulesTests
{
    [Theory]
    [InlineData(JobStatus.Queued, JobStatus.Running)]
    [InlineData(JobStatus.Queued, JobStatus.Canceled)]
    [InlineData(JobStatus.Running, JobStatus.Done)]
    [InlineData(JobStatus.Running, JobStatus.Skipped)]
    [InlineData(JobStatus.Running, JobStatus.Failed)]
    [InlineData(JobStatus.Running, JobStatus.Canceled)]
    public void Advance_AllowsValidTransitions(JobStatus current, JobStatus next) =>
        Assert.Equal(next, JobStatusRules.Advance(current, next));

    [Theory]
    [InlineData(JobStatus.Queued, JobStatus.Done)]
    [InlineData(JobStatus.Queued, JobStatus.Failed)]
    [InlineData(JobStatus.Done, JobStatus.Running)]
    [InlineData(JobStatus.Skipped, JobStatus.Failed)]
    [InlineData(JobStatus.Failed, JobStatus.Canceled)]
    [InlineData(JobStatus.Canceled, JobStatus.Done)]
    public void Advance_RejectsInvalidTransitions(JobStatus current, JobStatus next) =>
        Assert.Throws<InvalidOperationException>(() => JobStatusRules.Advance(current, next));

    [Theory]
    [InlineData(JobStatus.Queued, false)]
    [InlineData(JobStatus.Running, false)]
    [InlineData(JobStatus.Done, true)]
    [InlineData(JobStatus.Skipped, true)]
    [InlineData(JobStatus.Failed, true)]
    [InlineData(JobStatus.Canceled, true)]
    public void IsTerminal_IdentifiesFinishedStates(JobStatus status, bool expected) =>
        Assert.Equal(expected, JobStatusRules.IsTerminal(status));
}
