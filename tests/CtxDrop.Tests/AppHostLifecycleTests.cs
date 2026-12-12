using CtxDrop.Core;
using CtxDrop.UI;

namespace CtxDrop.Tests;

public sealed class AppHostLifecycleTests
{
    [Fact]
    public async Task ExitThreadThenRepeatedDisposeReleasesOwnedResourcesOnce()
    {
        // Test-project marker is mandatory: no shell synchronization outside the private test output.
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "CtxDrop.portable")));
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var settings = new Settings { Hotkey = HotkeyChord.Off, FileClick = new() { Enabled = false }, WatchRules = [] };
                var host = new AppHost(settings);
                host.ExitThread();
                host.Dispose();
                host.Dispose();
                completion.SetResult();
            }
            catch (Exception error) { completion.SetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(thread.Join(1000), "Owned host lifecycle thread did not exit.");
    }
}
