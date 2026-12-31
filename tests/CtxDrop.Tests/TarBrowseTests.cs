using System.Formats.Tar;

namespace CtxDrop.Tests;

public sealed class TarBrowseTests
{
    static byte[] Fixture(params TarEntry[] entries)
    {
        using var stream = new MemoryStream();
        using (var tar = new TarWriter(stream, TarEntryFormat.Ustar, leaveOpen: true))
            foreach (var entry in entries) tar.WriteEntry(entry);
        return stream.ToArray();
    }

    static UstarTarEntry FileEntry(string name, byte[]? bytes = null) =>
        new(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(bytes ?? [1, 2, 3]) };

    [Fact]
    public async Task Read_only_metadata_preserves_source_and_lists_folders_unicode_and_empty_files()
    {
        using var d = new TestDir();
        var original = Fixture(new UstarTarEntry(TarEntryType.Directory, "empty/"),
            FileEntry("folder/é.txt"), FileEntry("zero", []));
        var path = d.File("source.tar", original);
        var result = await TarBrowse.Inspect(Make.Item(path, d.Path), default);
        Assert.Equal(["empty", "folder/é.txt", "zero"], result.Members.Select(m => m.Name).ToArray());
        Assert.Equal([true, false, false], result.Members.Select(m => m.Directory).ToArray());
        Assert.Equal([0L, 3L, 0L], result.Members.Select(m => m.Length).ToArray());
        Assert.Equal(3L, result.PayloadBytes);
        Assert.Equal([path], Directory.GetFileSystemEntries(d.Path));
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("/absolute")]
    [InlineData("folder/CON.txt")]
    [InlineData("folder/ads:secret")]
    public async Task Unsafe_names_refused_without_partial_result_or_raw_path(string name)
    {
        using var d = new TestDir();
        var bytes = Fixture(FileEntry("safe"), FileEntry(name));
        var path = d.File("private-name.tar", bytes);
        var failure = await Assert.ThrowsAsync<ToolException>(() => TarBrowse.Inspect(Make.Item(path, d.Path), default));
        Assert.DoesNotContain(path, failure.Message);
        Assert.DoesNotContain(name, failure.Message);
        Assert.Equal([path], Directory.GetFileSystemEntries(d.Path));
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task Special_entries_collisions_truncation_and_trailing_data_do_not_preview()
    {
        var complete = Fixture(FileEntry("safe"));
        byte[] checksum = complete.ToArray(); checksum[0] ^= 1;
        byte[][] malformed = [
            Fixture(FileEntry("one"), FileEntry("ONE")),
            Fixture(new UstarTarEntry(TarEntryType.SymbolicLink, "link") { LinkName = "other" }),
            complete[..^512], checksum, [..complete, ..complete]
        ];
        foreach (var bytes in malformed)
        {
            using var d = new TestDir();
            var path = d.File("bad.tar", bytes);
            var item = new InputItem { Path = path, BaseDir = d.Path, Size = bytes.Length,
                Kind = FileKind.Archive, Format = "tar", Readable = true };
            await Assert.ThrowsAsync<ToolException>(() => TarBrowse.Inspect(item, default));
            Assert.Equal([path], Directory.GetFileSystemEntries(d.Path));
            Assert.Equal(bytes, File.ReadAllBytes(path));
        }
    }

    [Fact]
    public async Task Refuses_stale_length_online_only_wrong_format_and_cancel()
    {
        using var d = new TestDir();
        var bytes = Fixture(FileEntry("one"));
        var path = d.File("source.tar", bytes);
        var item = Make.Item(path, d.Path);
        File.WriteAllBytes(path, [..bytes, ..new byte[512]]);
        await Assert.ThrowsAsync<ToolException>(() => TarBrowse.Inspect(item, default));
        item.CloudOnly = true;
        Assert.False(TarBrowse.Accepts(item));
        await Assert.ThrowsAsync<ToolException>(() => TarBrowse.Inspect(item, default));
        item.CloudOnly = false; item.Format = "zip";
        Assert.False(TarBrowse.Accepts(item));
        await Assert.ThrowsAsync<ToolException>(() => TarBrowse.Inspect(item, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            TarBrowse.Inspect(Make.Item(path, d.Path), new CancellationToken(true)));
        Assert.Equal([path], Directory.GetFileSystemEntries(d.Path));
    }

    [Fact]
    public async Task Guarded_reader_refuses_conflicting_writer()
    {
        using var d = new TestDir();
        var bytes = Fixture(FileEntry("one"));
        var path = d.File("source.tar", bytes);
        using (var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            var item = new InputItem { Path = path, BaseDir = d.Path, Size = bytes.Length,
                Kind = FileKind.Archive, Format = "tar", Readable = true };
            var failure = await Assert.ThrowsAsync<ToolException>(() => TarBrowse.Inspect(item, default));
            Assert.DoesNotContain(path, failure.Message);
        }
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal([path], Directory.GetFileSystemEntries(d.Path));
    }

    [Fact]
    public async Task Action_is_desktop_only_and_never_saved_or_scheduled()
    {
        using var d = new TestDir();
        var path = d.File("source.tar", Fixture(FileEntry("one")));
        var item = Make.Item(path, d.Path);
        var settings = Make.Settings();
        var action = ActionRegistry.Create(settings).Single(a => a.Id == TarBrowse.ActionId);
        Assert.Null(action.Run); Assert.Null(action.Instant); Assert.Null(action.PlannedOutput);
        Assert.Empty(action.Params);
        Assert.Single(action.Targets([item]));
        Assert.Empty(action.Targets([item, item]));
        Assert.Equal([".tar"], ActionCatalog.Describe(action).InputExtensions);
        Assert.Contains(action.Id, SuggestedActions.LeadsFor(FileKind.Archive));
        Assert.Equal(Loc.T("effect.tarBrowse", "Shows TAR member names and sizes. Nothing is extracted or written."), EffectLine.For(action, 1, "beside"));
        Assert.DoesNotContain(Automation.RunnableActions(settings), a => a.Id == action.Id);
        var error = await Assert.ThrowsAsync<AutomationException>(() =>
            Automation.RunAsync(new(action.Id, [path], Make.NoParams, null), settings, null, default));
        Assert.Equal("ui_only_action", error.Code);
        var pending = Path.Combine(d.Path, "pending.json");
        Assert.False(PendingRuns.Save(new() { ActionId = action.Id, Paths = [path] }, pending));
        Assert.False(File.Exists(pending));
        Assert.Equal([path], Directory.GetFileSystemEntries(d.Path));
    }

    [Fact]
    public void Archive_pack_disables_the_new_action_without_changing_existing_ids()
    {
        var all = ActionRegistry.Create(Make.Settings());
        Assert.Contains(all, a => a.Id == "archive.extracttar");
        Assert.Contains(all, a => a.Id == "archive.tar.zip");
        Assert.Contains(all, a => a.Id == "archive.zip.browse");
        var settings = Make.Settings();
        settings.DisabledPacks.Add("archives");
        Assert.DoesNotContain(ActionRegistry.Create(settings), a => a.Id == TarBrowse.ActionId);
    }
}
