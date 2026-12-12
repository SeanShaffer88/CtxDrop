namespace CtxDrop.Tests;
public class MediaUtilityTests
{
    [Fact]
    public void Media_plans_reject_filter_injection_and_nonfinite_scores()
    {
        Assert.Equal(-16, MediaUtilityOperations.Loudness(Make.NoParams));
        foreach (var (target, expected) in new[] { ("-14", -14), ("-16", -16), ("-23", -23) })
            Assert.Equal(expected, MediaUtilityOperations.Loudness(new Dictionary<string,string>{{"loudness",target}}));
        Assert.Throws<ArgumentException>(() => MediaUtilityOperations.Loudness(new Dictionary<string,string>{{"loudness","-16,volume=99"}}));
        Assert.Throws<ArgumentException>(() => MediaUtilityOperations.SceneThreshold(new Dictionary<string,string>{{"scene_threshold","NaN"}}));
        Assert.Throws<ArgumentException>(() => MediaUtilityOperations.VideoFilter("crop",new Dictionary<string,string>{{"video_aspect","1:1;movie=http://x"}}));
        Assert.Equal("vflip",MediaUtilityOperations.VideoFilter("flip",new Dictionary<string,string>{{"video_flip","vertical"}}));
    }
}
