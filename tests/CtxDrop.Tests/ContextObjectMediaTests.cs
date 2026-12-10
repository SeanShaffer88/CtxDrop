using System.Text.Json.Nodes;
using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

/// <summary>Subtitle files, and audio and video through stand-in ffprobe.cmd and ffmpeg.cmd batch files.</summary>
public class ContextObjectMediaTests
{
    static InputItem Item(string path)
    {
        var i = new InputItem { Path = path, BaseDir = Path.GetDirectoryName(path)!, Size = new FileInfo(path).Length };
        Detector.Classify(i);
        return i;
    }

    static IEnumerable<string> Summary(ContextObject o) => o.Chunks.Select(c => $"{c.Type}:{c.Text}:{ContextObjects.Cite(c.Loc)}");

    [Fact]
    public async Task An_srt_file_gives_one_cue_chunk_per_cue_with_times()
    {
        using var dir = new TestDir();
        var path = Path.Combine(dir.Path, "talk.srt");
        File.WriteAllText(path, "1\r\n00:00:01,000 --> 00:00:03,500\r\n<i>Hello</i> there\r\n\r\n2\r\n00:01:02,250 --> 01:00:04,000\r\n{\\an8}Second\r\nline two\r\n\r\n3\r\n00:00:09,000 --> 00:00:10,000\r\n<b></b>\r\n");
        var i = Item(path);
        Assert.True(ContextObjects.Supports(i));
        var o = await ContextObjects.ExtractAsync(i, new Settings(), CancellationToken.None);
        Assert.Equal("subtitles", o.Extractor);
        Assert.Equal(["cue:Hello there:0:01–0:03.5", "cue:Second\nline two:1:02.25–1:00:04"], Summary(o));

        var loc = ContextObjects.ToJson(o)["chunks"]![0]!["loc"]!;
        Assert.Equal(1.0, (double)loc["time_start"]!);
        Assert.Equal(3.5, (double)loc["time_end"]!);
        Assert.Contains("Hello there\n*(0:01–0:03.5)*", ContextObjects.ToMarkdown(o));
    }

    [Fact]
    public async Task A_vtt_file_skips_its_header_notes_and_cue_tags()
    {
        using var dir = new TestDir();
        var path = Path.Combine(dir.Path, "talk.vtt");
        File.WriteAllText(path, "WEBVTT\n\nNOTE made by hand\n\nintro\n00:05.000 --> 00:06.000 align:start\n<v Ana>Hi <c.loud>all</c>\n");
        var o = await ContextObjects.ExtractAsync(Item(path), new Settings(), CancellationToken.None);
        Assert.Equal(["cue:Hi all:0:05–0:06"], Summary(o));
    }

    const string ProbeJson = """
        {"streams":[
          {"index":0,"codec_name":"h264","codec_type":"video","width":1920,"height":1080,"avg_frame_rate":"30000/1001","disposition":{"attached_pic":0}},
          {"index":1,"codec_name":"aac","codec_type":"audio","sample_rate":"48000","channels":2,"tags":{"language":"eng"}},
          {"index":2,"codec_name":"subrip","codec_type":"subtitle","tags":{"language":"eng"}},
          {"index":3,"codec_name":"hdmv_pgs_subtitle","codec_type":"subtitle","tags":{"language":"fra"}},
          {"index":4,"codec_name":"mjpeg","codec_type":"video","width":600,"height":600,"disposition":{"attached_pic":1}}],
         "chapters":[{"id":0,"start_time":"0.000000","end_time":"62.500000","tags":{"title":"Intro"}},{"id":1,"start_time":"62.500000","end_time":"3725.000000"}],
         "format":{"format_name":"matroska,webm","duration":"3725.000000","tags":{"TITLE":"Team  call","location":"+40.0-074.0/","encoder":"Lavf61","ARTIST":"Ana"}}}
        """;

    [Fact]
    public void The_probe_gives_details_without_location_or_encoder_tags()
    {
        var p = ContextObjects.ParseMediaProbe(ProbeJson, "call.mkv");
        Assert.Equal("Length: 1:02:05. Container: matroska,webm. Video: h264, 1920×1080, 29.97 fps. Audio: aac, 48000 Hz, 2 channels (eng). "
            + "Subtitles: subrip (eng). Subtitles: hdmv_pgs_subtitle (fra). Cover image: mjpeg, 600×600. Title: Team call. Artist: Ana.", p.Details);
        Assert.True(p.HasAudio);
        Assert.Equal(2, p.Chapters.Count);
        Assert.Equal(2, p.Subtitles.Count);
    }

    [Fact]
    public void Text_that_is_not_probe_json_is_refused()
    {
        Assert.Throws<ToolException>(() => ContextObjects.ParseMediaProbe("not json", "x.mp4"));
    }

    [Fact]
    public async Task A_video_gives_details_chapters_and_text_subtitle_cues()
    {
        using var dir = new TestDir();
        var tools = Directory.CreateDirectory(Path.Combine(dir.Path, "tools")).FullName;
        File.WriteAllText(Path.Combine(tools, "probe.json"), ProbeJson);
        File.WriteAllText(Path.Combine(tools, "track.srt"), "1\n00:00:02,000 --> 00:00:04,000\nWelcome\n\n");
        File.WriteAllText(Path.Combine(tools, "ffprobe.cmd"), "@echo off\r\ntype \"%~dp0probe.json\"\r\n");
        File.WriteAllText(Path.Combine(tools, "ffmpeg.cmd"), "@echo off\r\ntype \"%~dp0track.srt\"\r\n");
        var video = Path.Combine(dir.Path, "call.mkv");
        File.WriteAllBytes(video, [0x1A, 0x45, 0xDF, 0xA3, 0x9F, 0x42, 0x86, 0x81, 0x01]);

        var i = Item(video);
        Assert.True(ContextObjects.Supports(i));
        var chunks = new List<ContextChunk>();
        var notes = new List<string>();
        await ContextObjects.MediaAsync(i, Path.Combine(tools, "ffprobe.cmd"), Path.Combine(tools, "ffmpeg.cmd"), chunks, notes, CancellationToken.None);
        var o = new ContextObject("0", i.Name, "mkv", "video", i.Size, "media", chunks, false, notes);
        Assert.Equal("details", o.Chunks[0].Type);
        Assert.Equal(["chapter:Intro:0:00–1:02.5", "chapter:Chapter 2:1:02.5–1:02:05", "cue:Welcome:subtitle track 1, 0:02–0:04"], Summary(o).Skip(1));
        Assert.Equal(1, (int)ContextObjects.ToJson(o)["chunks"]![3]!["loc"]!["track"]!);
        Assert.Contains(o.Notes, n => n.Contains("Subtitle track 2 (hdmv_pgs_subtitle) is a picture format"));
        Assert.Contains(o.Notes, n => n.Contains("no transcript"));
        Assert.Equal("text", (string)ContextObjects.ToJson(o)["tier"]!);
    }
}
