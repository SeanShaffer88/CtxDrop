namespace CtxDrop.Domain.Tests;

public class JobFailureTests
{
    [Fact]
    public void FromException_PreservesToolMessageAndAddsStableCode()
    {
        var failure = JobFailure.FromException(new ToolException("Unsupported file."));

        Assert.Equal(JobFailureKind.ActionFailed, failure.Kind);
        Assert.Equal("action_failed", failure.Code);
        Assert.Equal("Unsupported file.", failure.Message);
    }

    [Fact]
    public void FromException_UsesSafeMessagesForKnownFailures()
    {
        Assert.Equal("access_denied", JobFailure.FromException(new UnauthorizedAccessException("private path")).Code);
        Assert.Equal("file_not_found", JobFailure.FromException(new FileNotFoundException("private path")).Code);
        Assert.Equal("io_error", JobFailure.FromException(new IOException("read failed")).Code);
        Assert.Equal("The action failed because of an unexpected problem. Look in the local run.log file for the details.",
            JobFailure.FromException(new InvalidOperationException("private detail")).Message);
    }
}
