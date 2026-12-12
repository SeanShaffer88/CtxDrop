using CtxDrop.Platform;

namespace CtxDrop.Tests;

/// <summary>Opt-in owned desktop fixture probe; default test runs do not inspect another application's UI.</summary>
public sealed class NativeFileClickProbe
{
    [Fact]
    public async Task ResolvesOnlyOwnedExpectedFileAtObservedPoint()
    {
        var pointText = Environment.GetEnvironmentVariable("CTXDROP_FILE_CLICK_POINT");
        var expected = Environment.GetEnvironmentVariable("CTXDROP_FILE_CLICK_EXPECTED");
        if (pointText is null && expected is null) return;
        Assert.False(string.IsNullOrWhiteSpace(expected));
        var coordinates = pointText!.Split(',');
        Assert.Equal(2, coordinates.Length);
        var point = new Point(int.Parse(coordinates[0], System.Globalization.CultureInfo.InvariantCulture), int.Parse(coordinates[1], System.Globalization.CultureInfo.InvariantCulture));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var diagnostics = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var actual = await ExplorerFileResolver.ResolveAsync(point, cancellation.Token, diagnostics.Enqueue).WaitAsync(cancellation.Token);
        if (expected == "<none>") Assert.Null(actual);
        else Assert.True(string.Equals(Path.GetFullPath(expected!), actual, StringComparison.OrdinalIgnoreCase), string.Join("; ", diagnostics));
    }
}
