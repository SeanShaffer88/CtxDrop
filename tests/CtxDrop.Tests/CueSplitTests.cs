using CtxDrop.Core;

namespace CtxDrop.Tests;

/// <summary>
/// Split by cue sheet: the pure sheet parse (tracks, titles, the 75-frames-per-
/// second time math), the part plan, the file names, the stream-copy argument
/// shape, and the two handler answers that need no FFmpeg — the missing-sheet
/// skip and the malformed-sheet failure. FFmpeg is not in CI, so the cuts
/// themselves are proven at the plan level, the same level as the chapter and
/// join work.
/// </summary>
public class CueSplitTests
{
    static DropAction A(string id) => ActionRegistry.Create(Make.Settings()).Single(a => a.Id == id);

    const string Album = """
        REM GENRE Rock
        FILE "album.flac" WAVE
          TRACK 01 AUDIO
            TITLE "First Song"
            INDEX 01 00:00:00
          TRACK 02 AUDIO
            TITLE "Second Song"
            INDEX 01 03:25:50
          TRACK 03 AUDIO
            INDEX 01 07:10:12
        """;

    [Fact]
    public void Parse_reads_tracks_titles_and_starts()
    {
        var sheet = CueSheet.Parse(Album);

        Assert.Equal(3, sheet.Tracks.Count);
        Assert.Equal(new CueTrack(1, "First Song", 0), sheet.Tracks[0]);
        Assert.Equal(2, sheet.Tracks[1].Number);
        Assert.Equal("Second Song", sheet.Tracks[1].Title);
        Assert.Equal(3 * 60 + 25 + 50 / 75.0, sheet.Tracks[1].Start, 9);
        Assert.Null(sheet.Tracks[2].Title);
        Assert.Equal(7 * 60 + 10 + 12 / 75.0, sheet.Tracks[2].Start, 9);
    }

    [Fact]
    public void Parse_ignores_the_album_title_and_a_pregap_index()
    {
        var sheet = CueSheet.Parse("""
            FILE "album.flac" WAVE
              TITLE "The Album"
              TRACK 01 AUDIO
                INDEX 00 00:00:00
                INDEX 01 00:02:00
            """);

        var track = Assert.Single(sheet.Tracks);
        Assert.Null(track.Title);
        Assert.Equal(2.0, track.Start);
    }

    [Fact]
    public void Parse_refuses_a_sheet_with_no_track_starts()
    {
        var ex = Assert.Throws<ToolException>(() => CueSheet.Parse("""
            FILE "album.flac" WAVE
              TRACK 01 AUDIO
                TITLE "No start"
            """));
        Assert.Contains("INDEX 01", ex.Message);
    }

    [Theory]
    [InlineData("00:00:00", 0.0)]
    [InlineData("01:30:37", 90 + 37 / 75.0)]
    [InlineData("74:59:74", 74 * 60 + 59 + 74 / 75.0)]
    public void Cue_times_run_at_75_frames_per_second(string text, double want)
    {
        Assert.True(CueSheet.TryParseTime(text, out var got));
        Assert.Equal(want, got, 9);
    }

    [Theory]
    [InlineData("01:60:00")]  // seconds stop at 59
    [InlineData("01:00:75")]  // frames stop at 74
    [InlineData("01:00")]     // a field short
    [InlineData("aa:bb:cc")]
    public void Cue_times_refuse_bad_shapes(string text) =>
        Assert.False(CueSheet.TryParseTime(text, out _));

    [Fact]
    public void Parts_run_to_the_next_track_and_the_last_to_the_file_end()
    {
        var parts = CueSheet.BuildParts(CueSheet.Parse(Album).Tracks, duration: 600);

        Assert.Equal(3, parts.Count);
        Assert.Equal(3 * 60 + 25 + 50 / 75.0, parts[0].Length!.Value, 9);
        Assert.Equal(600 - (7 * 60 + 10 + 12 / 75.0), parts[2].Length!.Value, 9);
    }

    [Fact]
    public void The_last_part_stays_open_when_the_length_is_unknown()
    {
        var parts = CueSheet.BuildParts(CueSheet.Parse(Album).Tracks, duration: 0);

        Assert.Null(parts[^1].Length);
    }

    [Fact]
    public void One_track_yields_one_part()
    {
        var sheet = CueSheet.Parse("""
            FILE "album.flac" WAVE
              TRACK 01 AUDIO
                TITLE "Only Song"
                INDEX 01 00:00:00
            """);

        var part = Assert.Single(CueSheet.BuildParts(sheet.Tracks, duration: 240));
        Assert.Equal(240, part.Length!.Value, 9);
        Assert.Equal("01 - Only Song.flac", part.FileName(".flac"));
    }

    [Fact]
    public void File_names_carry_the_number_and_a_safe_title()
    {
        Assert.Equal("02.flac", new CuePart(2, null, 10, 30).FileName(".flac"));
        Assert.Equal("03 - A_B_ C.flac", new CuePart(3, "A/B: C", 40, 30).FileName(".flac"));
    }

    [Fact]
    public void Slice_args_copy_the_audio_stream()
    {
        var args = FfArgs.CueSlice("in.flac", "out.flac", start: 65.5, length: 30);

        var ss = args.IndexOf("-ss");
        Assert.True(ss >= 0 && ss < args.IndexOf("-i"), "the seek comes before the input");
        Assert.Equal("65.5", args[ss + 1]);
        var t = args.IndexOf("-t");
        Assert.Equal("30", args[t + 1]);
        var c = args.IndexOf("-c:a");
        Assert.Equal("copy", args[c + 1]);
        Assert.Equal("out.flac", args[^1]);
    }

    [Fact]
    public void Slice_args_omit_the_seek_at_the_file_start()
    {
        var args = FfArgs.CueSlice("in.mp3", "out.mp3", start: 0, length: null);

        Assert.DoesNotContain("-ss", args);
        Assert.DoesNotContain("-t", args);
    }

    [Fact]
    public void The_action_sits_in_the_audio_pack_and_takes_audio_only()
    {
        using var d = new TestDir();
        var action = A("audio.cue.split");

        Assert.Equal(Sections.Audio, action.Section);
        Assert.True(action.Accepts(Make.Item(d.File("song.flac", "x"), d.Path)));
        Assert.False(action.Accepts(Make.Item(d.File("notes.txt", "x"), d.Path)));
    }

    static async Task<JobResult> RunCue(InputItem item) =>
        await new JobRunner(1).RunAsync(A("audio.cue.split"), [item], Make.NoParams,
            Make.Settings(), new Tools("ffmpeg.exe"), new Recorder(), CancellationToken.None);

    [Fact]
    public async Task No_sheet_beside_the_audio_skips_and_names_the_sheet()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("album.flac", "x"), d.Path);

        var r = await RunCue(item);

        Assert.Equal(JobStatus.Skipped, r.Status);
        Assert.Contains("album.cue", r.Message);
        Assert.Empty(r.Outputs);
    }

    [Fact]
    public async Task A_sheet_with_no_track_starts_fails_with_the_reason()
    {
        using var d = new TestDir();
        d.File("album.cue", "FILE \"album.flac\" WAVE\n  TRACK 01 AUDIO\n    TITLE \"No start\"\n");
        var item = Make.Item(d.File("album.flac", "x"), d.Path);

        var r = await RunCue(item);

        Assert.Equal(JobStatus.Failed, r.Status);
        Assert.Contains("INDEX 01", r.Message);
        Assert.Empty(r.Outputs);
    }
}
