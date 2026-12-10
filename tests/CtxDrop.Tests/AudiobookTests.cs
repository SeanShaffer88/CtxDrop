using CtxDrop.Core;

namespace CtxDrop.Tests;

/// <summary>
/// The audiobook plan: chapter parsing from ffprobe JSON, the FFMETADATA block a
/// merge writes, and the split/merge argument shapes. FFmpeg is not in CI, so the
/// runs are proven at the plan level — the same level the video join is proven at.
/// </summary>
public class AudiobookTests
{
    const string Book = """
        {"chapters":[
          {"id":0,"time_base":"1/1000","start":0,"start_time":"0.000000","end":61500,"end_time":"61.500000","tags":{"title":"Arrival"}},
          {"id":1,"time_base":"1/1000","start":61500,"start_time":"61.500000","end":122000,"end_time":"122.000000","tags":{"title":"  The Long Night  "}},
          {"id":2,"time_base":"1/1000","start":122000,"start_time":"122.000000","end":180250,"end_time":"180.250000"}],
         "format":{"duration":"180.250000"}}
        """;

    [Fact]
    public void Chapters_read_numbers_times_and_titles()
    {
        var chapters = AudiobookChapters.ParseChapters(Book, "book.m4b");

        Assert.Equal(3, chapters.Count);
        Assert.Equal((1, 0.0, 61.5, "Arrival"),
            (chapters[0].Number, chapters[0].Start, chapters[0].End, chapters[0].Title));
        Assert.Equal("The Long Night", chapters[1].Title); // titles are trimmed
        Assert.Equal((3, 122.0, 180.25), (chapters[2].Number, chapters[2].Start, chapters[2].End));
    }

    [Fact]
    public void Chapters_without_a_title_have_none()
    {
        var chapters = AudiobookChapters.ParseChapters(Book, "book.m4b");

        Assert.Null(chapters[2].Title);
    }

    [Fact]
    public void Chapters_are_empty_when_the_file_has_none()
    {
        Assert.Empty(AudiobookChapters.ParseChapters("""{"chapters":[],"format":{"duration":"9"}}""", "song.mp3"));
        Assert.Empty(AudiobookChapters.ParseChapters("""{"format":{"duration":"9"}}""", "song.mp3"));
    }

    [Fact]
    public void Chapters_refuse_garbage_plainly()
    {
        var ex = Assert.Throws<ToolException>(() => AudiobookChapters.ParseChapters("not json", "book.m4b"));
        Assert.Contains("CtxDrop cannot read", ex.Message);
    }

    [Fact]
    public void Duration_comes_from_the_format_block()
    {
        Assert.Equal(180.25, AudiobookChapters.ParseDuration(Book));
        Assert.Equal(0, AudiobookChapters.ParseDuration("""{"chapters":[]}"""));
        Assert.Equal(0, AudiobookChapters.ParseDuration("not json"));
    }

    [Fact]
    public void Metadata_lays_the_parts_end_to_end_in_milliseconds()
    {
        var meta = AudiobookChapters.BuildMetadata([("Arrival", 61.5), ("The Long Night", 60.5)]);

        Assert.StartsWith(";FFMETADATA1\n", meta);
        Assert.Contains("[CHAPTER]\nTIMEBASE=1/1000\nSTART=0\nEND=61500\ntitle=Arrival\n", meta);
        Assert.Contains("[CHAPTER]\nTIMEBASE=1/1000\nSTART=61500\nEND=122000\ntitle=The Long Night\n", meta);
    }

    [Fact]
    public void Metadata_escapes_the_special_characters()
    {
        var meta = AudiobookChapters.BuildMetadata([("""A=B; C#D \ E""", 1.0)]);

        Assert.Contains("""title=A\=B\; C\#D \\ E""" + "\n", meta);
    }

    [Fact]
    public void Chapter_file_names_carry_the_number_and_title()
    {
        Assert.Equal("01 - Arrival.m4b", AudiobookChapters.FileName(new ChapterInfo(1, 0, 61.5, "Arrival"), ".m4b"));
        Assert.Equal("02.m4b", AudiobookChapters.FileName(new ChapterInfo(2, 61.5, 122, null), ".m4b"));
        Assert.Equal("12 - A_B.m4a", AudiobookChapters.FileName(new ChapterInfo(12, 0, 1, "A/B"), ".m4a"));
    }

    [Fact]
    public void Slice_args_stream_copy_the_chapter_range()
    {
        var args = FfArgs.ChapterSlice("book.m4b", "02 - The Long Night.m4b", 61.5, 60.5);

        Assert.True(args.IndexOf("-ss") >= 0 && args.IndexOf("-ss") < args.IndexOf("-i"));
        Assert.Equal("61.5", args[args.IndexOf("-ss") + 1]);
        Assert.Equal("60.5", args[args.IndexOf("-t") + 1]);
        Assert.Equal("copy", args[args.IndexOf("-c") + 1]);
        Assert.Equal("02 - The Long Night.m4b", args[^1]);
    }

    [Fact]
    public void Merge_args_concat_the_parts_and_map_the_chapter_block()
    {
        var args = FfArgs.MergeAudiobook(["part1.mp3", "part2.mp3"], "chapters.txt", "book.m4b");

        Assert.Equal(["-i", "part1.mp3", "-i", "part2.mp3", "-i", "chapters.txt"], args.Take(6).ToArray());
        var filter = args[args.IndexOf("-filter_complex") + 1];
        Assert.Contains("[0:a:0][1:a:0]concat=n=2:v=0:a=1[a]", filter);
        Assert.Equal("2", args[args.IndexOf("-map_metadata") + 1]);
        Assert.Contains("aac", args);
        Assert.Contains("+faststart", args);
        Assert.Equal("book.m4b", args[^1]);
    }

    [Fact]
    public void The_actions_sit_in_the_audio_group_beside_the_join()
    {
        using var d = new TestDir();
        var all = ActionRegistry.Create(Make.Settings());
        var split = all.Single(a => a.Id == "audiobook.chapters");
        var merge = all.Single(a => a.Id == "audiobook.merge");
        var book = Make.Item(d.File("book.m4b", "x"), d.Path);
        var part = Make.Item(d.File("part.mp3", "x"), d.Path);

        Assert.Equal(Sections.Audio, split.Section);
        Assert.Equal(ActionMode.PerFile, split.Mode);
        Assert.True(split.Accepts(book));

        Assert.Equal(Sections.Audio, merge.Section);
        Assert.Equal(ActionMode.Batch, merge.Mode);
        Assert.NotNull(merge.Selection);
        Assert.NotNull(merge.Selection!([book]));
        Assert.Null(merge.Selection([book, part]));
    }
}
