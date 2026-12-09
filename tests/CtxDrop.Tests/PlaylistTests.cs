namespace CtxDrop.Tests;

/// <summary>
/// Playlists: the pure writer (header, #EXTINF lines, the one-folder path rule), the pure
/// parser (comments, blanks, slashes), the copy plan (relative resolution, missing names,
/// web links counted and never fetched), the registry surface, and full runs.
/// </summary>
public class PlaylistTests
{
    static readonly List<DropAction> Actions = ActionRegistry.Create(Make.Settings());
    static DropAction A(string id) => Actions.Single(a => a.Id == id);

    static Task<JobResult> Run(string id, params InputItem[] items) =>
        new JobRunner(2).RunAsync(A(id), items, Make.NoParams, Make.Settings(), new Tools(null), new Recorder(), CancellationToken.None);

    static InputItem Item(string path, FileKind kind) => new()
    {
        Path = path, BaseDir = Path.GetDirectoryName(path) ?? "", Kind = kind, Readable = true, Size = 1,
    };

    // ── Writer ───────────────────────────────────────────────────────────────

    [Fact]
    public void Build_OneFolder_NamesOnlyWithHeaderAndExtinf()
    {
        var text = Playlist.Build(["/music/a.mp3", "/music/b.flac"]);
        Assert.Equal(
            "#EXTM3U\n#EXTINF:-1,a.mp3\na.mp3\n#EXTINF:-1,b.flac\nb.flac\n",
            text);
    }

    [Fact]
    public void Build_ManyFolders_FullPaths()
    {
        var text = Playlist.Build(["/music/a.mp3", "/clips/b.mp4"]);
        Assert.Equal(
            "#EXTM3U\n#EXTINF:-1,a.mp3\n/music/a.mp3\n#EXTINF:-1,b.mp4\n/clips/b.mp4\n",
            text);
    }

    [Fact]
    public void Build_KeepsDropOrder()
    {
        var lines = Playlist.Build(["/m/z.mp3", "/m/a.mp3", "/m/k.mp3"]).Split('\n');
        Assert.Equal(["#EXTINF:-1,z.mp3", "#EXTINF:-1,a.mp3", "#EXTINF:-1,k.mp3"],
            lines.Where(l => l.StartsWith("#EXTINF", StringComparison.Ordinal)).ToArray());
    }

    // ── Parser ───────────────────────────────────────────────────────────────

    [Fact]
    public void Parse_SkipsHeaderDirectivesAndBlanks()
    {
        var text = "#EXTM3U\r\n#EXTINF:-1,One\r\none.mp3\r\n\r\n#EXTGRP:Favorites\r\nsub\\two.mp3\nthree/four.mp3\n";
        Assert.Equal(["one.mp3", "sub\\two.mp3", "three/four.mp3"], Playlist.ParseEntries(text));
    }

    [Fact]
    public void Parse_NoEntries()
    {
        Assert.Empty(Playlist.ParseEntries("#EXTM3U\n\n#EXTINF:-1,Nothing\n"));
        Assert.Empty(Playlist.ParseEntries(""));
    }

    [Theory]
    [InlineData("http://example.com/a.mp3", true)]
    [InlineData("https://example.com/a.mp3", true)]
    [InlineData("song.mp3", false)]
    [InlineData("sub\\song.mp3", false)]
    [InlineData("C:\\music\\song.mp3", false)]
    public void IsUrl_OnlyWebSchemes(string entry, bool expected) =>
        Assert.Equal(expected, Playlist.IsUrl(entry));

    // ── Copy plan ────────────────────────────────────────────────────────────

    [Fact]
    public void Candidates_RelativeResolvesAgainstPlaylistFolderFirst()
    {
        using var d = new TestDir();
        var c = Playlist.Candidates(d.Path, "sub\\song.mp3");
        Assert.Equal(2, c.Count);
        Assert.Equal(Path.GetFullPath(Path.Combine(d.Path, "sub\\song.mp3")), c[0]);
        Assert.Equal("sub\\song.mp3", c[1]);
    }

    [Fact]
    public void Candidates_RootedTakenAsWritten()
    {
        using var d = new TestDir();
        var rooted = Path.Combine(d.Path, "song.mp3");
        Assert.Equal([rooted], Playlist.Candidates(d.Path, rooted));
    }

    [Fact]
    public void Plan_FoundMissingAndUrls()
    {
        using var d = new TestDir();
        var song = d.File("song.mp3", "x");
        var other = d.File(Path.Combine("sub", "other.mp3"), "x");
        var plan = Playlist.Plan(d.Path, [
            "song.mp3", "sub\\other.mp3", song, "gone.mp3", "https://example.com/x.mp3", "song.mp3",
        ]);
        // "song.mp3" resolves to the same file as the rooted entry and the repeat: once.
        Assert.Equal([song, other], plan.Found);
        Assert.Equal(["gone.mp3"], plan.Missing);
        Assert.Equal(1, plan.UrlCount);
    }

    [Fact]
    public void Plan_NothingFound()
    {
        using var d = new TestDir();
        var plan = Playlist.Plan(d.Path, ["nope.mp3", "http://example.com/a.mp3"]);
        Assert.Empty(plan.Found);
        Assert.Equal(["nope.mp3"], plan.Missing);
        Assert.Equal(1, plan.UrlCount);
    }

    // ── Registry surface ─────────────────────────────────────────────────────

    [Fact]
    public void Build_AcceptsAudioAndVideoOnly()
    {
        var a = A("playlist.build");
        Assert.Equal(ActionMode.Batch, a.Mode);
        Assert.True(a.Accepts(Item("/m/a.mp3", FileKind.Audio)));
        Assert.True(a.Accepts(Item("/m/a.mp4", FileKind.Video)));
        Assert.False(a.Accepts(Item("/m/a.png", FileKind.Image)));
        Assert.False(a.Accepts(Item("/m/a.txt", FileKind.Text)));
    }

    [Fact]
    public void Copy_AcceptsPlaylistsOnly()
    {
        var a = A("playlist.copy");
        Assert.Equal(ActionMode.PerFile, a.Mode);
        Assert.True(a.Accepts(Item("/m/a.m3u", FileKind.Other)));
        Assert.True(a.Accepts(Item("/m/a.m3u8", FileKind.Other)));
        Assert.False(a.Accepts(Item("/m/a.txt", FileKind.Text)));
        Assert.False(a.Accepts(Item("/m/a.mp3", FileKind.Audio)));
    }

    // ── Full runs ────────────────────────────────────────────────────────────

    static byte[] FakeMp3() => [.. "ID3"u8.ToArray(), .. new byte[64]];

    [Fact]
    public async Task BuildRun_WritesPlaylistBesideFiles()
    {
        using var d = new TestDir();
        var a = Make.Item(d.File("a.mp3", FakeMp3()), d.Path);
        var b = Make.Item(d.File("b.mp3", FakeMp3()), d.Path);
        var r = await Run("playlist.build", a, b);
        Assert.Equal(JobStatus.Done, r.Status);
        var outPath = r.Outputs.Single();
        Assert.EndsWith("_playlist.m3u8", outPath);
        Assert.Equal("#EXTM3U\n#EXTINF:-1,a.mp3\na.mp3\n#EXTINF:-1,b.mp3\nb.mp3\n",
            await File.ReadAllTextAsync(outPath));
    }

    [Fact]
    public async Task CopyRun_CopiesFoundAndNamesMissing()
    {
        using var d = new TestDir();
        d.File("song.mp3", FakeMp3());
        var list = Make.Item(d.File("mix.m3u", "#EXTM3U\n#EXTINF:-1,Song\nsong.mp3\ngone.mp3\nhttps://example.com/x.mp3\n"), d.Path);
        var r = await Run("playlist.copy", list);
        Assert.Equal(JobStatus.Done, r.Status);
        var folder = r.Outputs.Single();
        Assert.True(File.Exists(Path.Combine(folder, "song.mp3")));
        Assert.Contains("gone.mp3", r.Message);
        Assert.Contains("web link", r.Message);
    }

    [Fact]
    public async Task CopyRun_NoFileOnDisk_Skips()
    {
        using var d = new TestDir();
        var list = Make.Item(d.File("mix.m3u8", "#EXTM3U\ngone.mp3\n"), d.Path);
        var r = await Run("playlist.copy", list);
        Assert.Equal(JobStatus.Skipped, r.Status);
        Assert.Empty(r.Outputs);
    }
}
