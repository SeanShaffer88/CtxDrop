using System.Globalization;
using System.Runtime.CompilerServices;

namespace CtxDrop.Tests;

/// <summary>
/// CTXDROP_TEST_CULTURE=de-DE runs the suite with that culture's number and date formats (decimal commas,
/// day-first dates), the way CI's second run does, to catch code that formats or parses with the current
/// culture where it means the invariant one. The UI language is left alone: messages stay English.
/// </summary>
static class TestCulture
{
    [ModuleInitializer]
    internal static void Apply()
    {
        var name = Environment.GetEnvironmentVariable("CTXDROP_TEST_CULTURE");
        if (string.IsNullOrWhiteSpace(name)) return;
        var culture = CultureInfo.GetCultureInfo(name);
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.CurrentCulture = culture;
    }
}

public class TestCultureTests
{
    [Fact]
    public void The_requested_culture_is_in_effect()
    {
        var name = Environment.GetEnvironmentVariable("CTXDROP_TEST_CULTURE");
        if (string.IsNullOrWhiteSpace(name)) return;
        Assert.Equal(name, CultureInfo.CurrentCulture.Name);
        Assert.Equal(1.5.ToString(CultureInfo.GetCultureInfo(name)), 1.5.ToString());
    }
}
