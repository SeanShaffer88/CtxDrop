namespace CtxDrop.Domain.Tests;
public class FloatingTargetResizeTests
{
    [Fact]
    public void High_resolution_wheels_accumulate_and_negative_steps_shrink_proportionally()
    {
        var first = FloatingTargetResize.Apply(100, 200, 60, 0, true, 64, 1024);
        Assert.False(first.Changed); Assert.Equal(60, first.Remainder);
        var second = FloatingTargetResize.Apply(first.Width, first.Height, 60, first.Remainder, true, 64, 1024);
        Assert.Equal((104, 208, 0), (second.Width, second.Height, second.Remainder));
        var smaller = FloatingTargetResize.Apply(104, 208, -120, 0, true, 64, 1024);
        Assert.Equal((100, 200), (smaller.Width, smaller.Height));
    }
    [Fact]
    public void Lock_and_style_disable_sizing_and_extreme_deltas_stay_bounded()
    {
        Assert.Equal(new WheelResizeResult(92, 92, 0, false), FloatingTargetResize.Apply(92, 92, 120, 100, false, 64, 1024));
        Assert.Equal(1024, FloatingTargetResize.Apply(92, 92, int.MaxValue, 119, true, 64, 1024).Width);
        Assert.Equal(64, FloatingTargetResize.Apply(92, 92, int.MinValue, -119, true, 64, 1024).Width);
        var ratio = FloatingTargetResize.Apply(64, 1024, 120, 0, true, 64, 1024);
        Assert.False(ratio.Changed);
    }
}
