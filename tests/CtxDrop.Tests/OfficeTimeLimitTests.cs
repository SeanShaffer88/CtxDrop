namespace CtxDrop.Tests;

/// <summary>LibreOffice is silent while converting, so it gets a time limit that grows with the document.</summary>
public class OfficeTimeLimitTests
{
    const long MB = 1024 * 1024;

    [Theory]
    [InlineData(0, 5)]
    [InlineData(200 * 1024, 6)]     // a typical document: just over 5 minutes
    [InlineData(10 * MB, 7)]
    [InlineData(50 * MB, 15)]
    [InlineData(500 * MB, 60)]      // capped at an hour
    [InlineData(-1, 5)]
    public void Limit_grows_with_size(long bytes, int minutes) =>
        Assert.Equal(TimeSpan.FromMinutes(minutes), Office.TimeLimit(bytes));

    [Fact]
    public void Timeout_message_says_what_happened() =>
        Assert.Equal("LibreOffice did not complete in 15 minutes, so CtxDrop stopped it. The file can be damaged, or too large to convert here.",
            Office.TimedOut(TimeSpan.FromMinutes(15)));
}
