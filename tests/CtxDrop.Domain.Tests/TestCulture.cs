using System.Globalization;
using System.Runtime.CompilerServices;

namespace CtxDrop.Domain.Tests;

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
