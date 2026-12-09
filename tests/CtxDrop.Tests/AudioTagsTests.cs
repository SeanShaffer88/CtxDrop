using System.Text;
using CtxDrop.Core;

namespace CtxDrop.Tests;

/// <summary>
/// The audio.tags action (adopted from Kid3): the FFmpeg argument shape (stream
/// copy, only the set fields written, clear drops existing metadata first, the
/// track key follows the format family), the all-empty skip rule, and the
/// registry surface. FFmpeg is not in CI, so the run itself is proven at the
/// plan level — the same level the other audio actions are proven at.
/// </summary>
public class AudioTagsTests
{
    static DropAction A(string id) => ActionRegistry.Create(Make.Settings()).Single(a => a.Id == id);

    static readonly AudioTags None = new("", "", "", "", "", "");

    [Fact]
    public void Args_write_only_the_set_fields_and_copy_the_stream()
    {
        var tags = new AudioTags("Song", "Singer", "", "", "", "");
        var args = FfArgs.TagAudio("in.mp3", "out.mp3", tags, clear: false);

        Assert.Equal("out.mp3", args[^1]);
        var copy = args.IndexOf("-c");
        Assert.True(copy >= 0);
        Assert.Equal("copy", args[copy + 1]);
        Assert.Contains("title=Song", args);
        Assert.Contains("artist=Singer", args);
        Assert.DoesNotContain(args, a => a.StartsWith("album=", StringComparison.Ordinal));
        Assert.DoesNotContain(args, a => a.StartsWith("date=", StringComparison.Ordinal));
        Assert.DoesNotContain(args, a => a.StartsWith("track=", StringComparison.Ordinal));
        Assert.DoesNotContain(args, a => a.StartsWith("genre=", StringComparison.Ordinal));
        Assert.DoesNotContain("-map_metadata", args);
    }

    [Fact]
    public void Args_clear_drops_existing_metadata_before_the_new_values()
    {
        var tags = new AudioTags("Song", "", "", "", "", "");
        var args = FfArgs.TagAudio("in.flac", "out.flac", tags, clear: true);

        var drop = args.IndexOf("-map_metadata");
        Assert.True(drop >= 0);
        Assert.Equal("-1", args[drop + 1]);
        Assert.True(drop < args.IndexOf("title=Song"));
    }

    [Fact]
    public void Args_year_writes_the_date_key()
    {
        var tags = new AudioTags("", "", "", "2026", "", "");
        var args = FfArgs.TagAudio("in.m4a", "out.m4a", tags, clear: false);

        Assert.Contains("date=2026", args);
    }

    [Theory]
    [InlineData("out.mp3", "track=3")]
    [InlineData("out.m4b", "track=3")]
    [InlineData("out.flac", "tracknumber=3")]
    [InlineData("out.ogg", "tracknumber=3")]
    [InlineData("out.opus", "tracknumber=3")]
    public void Args_track_key_follows_the_format_family(string output, string expected)
    {
        var tags = new AudioTags("", "", "", "", "3", "");
        var args = FfArgs.TagAudio("in" + Path.GetExtension(output), output, tags, clear: false);

        Assert.Contains(expected, args);
    }

    [Fact]
    public async Task Handler_skips_when_nothing_is_set_and_clear_is_off()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("song.mp3", "ID3 fake audio"), d.Path);
        var settings = Make.Settings();
        var ctx = new JobContext
        {
            Items = [item], Params = Make.NoParams, Settings = settings, Tools = new Tools(null),
            Progress = new Recorder(), Planner = new OutputPlanner(settings),
        };

        await Handlers.SetTags(ctx, CancellationToken.None);

        Assert.True(ctx.Skipped);
        Assert.Equal("Set at least one tag.", ctx.Message);
        Assert.Empty(ctx.Targets);
    }

    static byte[] Head(string s) => Encoding.ASCII.GetBytes(s);

    static byte[] Ftyp(string brand) =>
        [0, 0, 0, 0x20, .. Encoding.ASCII.GetBytes(brand), 0, 0, 0, 0];

    [Theory]
    [InlineData("song.mp3", "ID3")]
    [InlineData("song.flac", "fLaC")]
    [InlineData("song.ogg", "OggS")]
    [InlineData("song.opus", "OggS")]
    public void Action_accepts_the_taggable_formats(string name, string magic)
    {
        using var d = new TestDir();
        var item = Make.Item(d.File(name, Head(magic + " fake audio")), d.Path);

        Assert.True(A("audio.tags").Accepts(item));
    }

    [Theory]
    [InlineData("book.m4a")]
    [InlineData("book.m4b")]
    public void Action_accepts_mp4_audio(string name)
    {
        using var d = new TestDir();
        var item = Make.Item(d.File(name, Ftyp("ftypM4A ")), d.Path);

        Assert.True(A("audio.tags").Accepts(item));
    }

    [Fact]
    public void Action_rejects_wav_and_non_audio()
    {
        using var d = new TestDir();
        var wav = Make.Item(d.File("song.wav",
            [.. Encoding.ASCII.GetBytes("RIFF"), 0, 0, 0, 0, .. Encoding.ASCII.GetBytes("WAVEfmt ")]), d.Path);
        var txt = Make.Item(d.File("notes.txt", "plain text"), d.Path);

        Assert.False(A("audio.tags").Accepts(wav));
        Assert.False(A("audio.tags").Accepts(txt));
    }

    [Fact]
    public void Action_surface_is_one_per_file_ffmpeg_action_with_tag_params()
    {
        var a = A("audio.tags");

        Assert.Equal(Sections.Audio, a.Section);
        Assert.Equal(ActionMode.PerFile, a.Mode);
        Assert.Equal(["title", "artist", "album", "year", "track", "genre", "clear"],
            a.Params.Select(p => p.Key).ToArray());
        Assert.All(a.Params.Take(6), p =>
        {
            Assert.Equal(ParamKind.Text, p.Kind);
            Assert.True(p.Optional);
        });
        Assert.Equal(ParamKind.Bool, a.Params[^1].Kind);
        Assert.Equal("false", a.Params[^1].Default);
    }
}
