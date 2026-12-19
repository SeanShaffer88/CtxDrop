using CtxDrop.UI;

namespace CtxDrop.Tests;

public class DesktopJobProgressTests
{
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(0, 5, 0)]
    [InlineData(1, 4, .25)]
    [InlineData(4, 4, 1)]
    [InlineData(8, 4, 1)]
    [InlineData(-1, 4, 0)]
    public void FractionIsBasedOnSettledJobsOrReportedFileCounts(int finished, int total, double expected)
    {
        Assert.Equal(expected, MenuForm.JobProgressFraction(finished, total));
    }
}
