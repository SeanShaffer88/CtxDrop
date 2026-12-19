using System.Text;
using System.Text.Json.Nodes;

namespace CtxDrop.Tests;

public sealed class SubtitleRetimeTests
{
    const string Srt = "1\n00:00:01,000 --> 00:00:02,000\nFirst\n\n2\n00:01:00,000 --> 00:01:01,500\nLater\n";
    const string Vtt = "WEBVTT - Local test\n\nNOTE This is not a cue --> leave it alone\n\nSTYLE\n::cue { color: red; }\n\nintro\n00:03.000 --> 00:04.000 align:start\nCafé\n";

    [Fact]
    public void Scales_elapsed_time_and_applies_offset_after_scale()
    {
        var r = SubtitleRetime.Apply(Srt, false, 102, -0.25m, default);
        Assert.Equal(2, r.Kept);
        Assert.Equal(0, r.Dropped);
        Assert.Contains("00:00:00,770 --> 00:00:01,790", r.Text);
        Assert.Contains("00:01:00,950 --> 00:01:02,480", r.Text);
    }

    [Fact]
    public void Clamps_and_drops_earlier_cues_and_renumbers_survivors()
    {
        var r = SubtitleRetime.Apply(Srt, false, 100, -60.2m, default);
        Assert.Equal(1, r.Kept);
        Assert.Equal(1, r.Dropped);
        Assert.Equal(1, r.Clamped);
        Assert.Equal("1\n00:00:00,000 --> 00:00:01,300\nLater\n\n", r.Text);
    }

    [Fact]
    public void Preserves_webvtt_header_notes_style_and_cue_settings()
    {
        var r = SubtitleRetime.Apply(Vtt.Replace("\n", "\r\n"), true, 110, 1, default);
        Assert.Equal(1, r.Kept);
        Assert.Contains("NOTE This is not a cue --> leave it alone\n\nSTYLE\n::cue", r.Text);
        Assert.Contains("WEBVTT - Local test", r.Text);
        Assert.Contains("intro\n00:00:04.300 --> 00:00:05.400 align:start\nCafé", r.Text);
    }

    [Theory]
    [InlineData(false, "garbage")]
    [InlineData(false, "1\n00:00:03,000 --> 00:00:02,000\nReversed")]
    [InlineData(false, "1\n00:62:00,000 --> 00:63:00,000\nInvalid minute")]
    [InlineData(false, "1\n00:00:02,000 --> 00:00:02,001\nRounded to zero")]
    [InlineData(true, "WEBVTT\n\n00:02.000 --> 00:03.000\n<00:02.500>Inline")]
    [InlineData(true, "WEBVTT\nX-TIMESTAMP-MAP=LOCAL:00:00:00.000,MPEGTS:900000\n\n00:02.000 --> 00:03.000\nCue")]
    [InlineData(true, "Header missing\n\n00:02.000 --> 00:03.000\nCue")]
    public void Refuses_malformed_or_unsupported_cues_exactly(bool vtt, string input)
    {
        var ex = Assert.Throws<ToolException>(() => SubtitleRetime.Apply(input, vtt, 25, 0, default));
        Assert.Contains("No output was saved", ex.Message);
    }

    [Fact]
    public void Enforces_limits_and_cancellation()
    {
        Assert.Throws<ToolException>(() => SubtitleRetime.Apply(Srt, false, 100, 0, default, maxCues: 1));
        Assert.Throws<ToolException>(() => SubtitleRetime.Apply(new string('x', 4 * 1024 * 1024 + 1),
            false, 100, 0, default));
        Assert.Throws<OperationCanceledException>(() => SubtitleRetime.Apply(Srt, false, 100, 0, new(true)));
        Assert.Throws<ToolException>(() => SubtitleRetime.Apply("1\n999:58:00,000 --> 999:59:00,000\nOver",
            false, 101, 0, default));
    }

    [Fact]
    public async Task Registry_and_job_handle_mixed_inputs_without_overwriting_or_guessing()
    {
        using var d = new TestDir();
        string good = d.File("a.srt", Srt), other = d.File("b.txt", Srt), invalid = d.File("c.vtt", "bad");
        string existing = d.File("a_retimed.srt", "keep");
        var action = ActionRegistry.Create(Make.Settings()).Single(a => a.Id == "sub.retime");
        var items = new[] { good, other, invalid }.Select(p => Make.Item(p, d.Path)).ToArray();
        Assert.Equal([good, invalid], action.Targets(items).Select(x => x.Path));
        var state = await Automation.RunAsync(new("sub.retime", [good, other, invalid],
            new Dictionary<string, string> { ["timing_scale"] = "102", ["timing_offset"] = "-0.25" }, null),
            Make.Settings(), null, default);
        var output = Assert.Single(state["outputs"]!.AsArray())!.GetValue<string>();
        Assert.Contains("00:01:00,950", await File.ReadAllTextAsync(output, Encoding.UTF8));
        Assert.Equal("keep", await File.ReadAllTextAsync(existing));
        Assert.Equal(Srt, await File.ReadAllTextAsync(good));
        Assert.False(File.Exists(Path.Combine(d.Path, "c_retimed.vtt")));
    }
}
