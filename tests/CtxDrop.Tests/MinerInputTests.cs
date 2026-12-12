using System.Security.Cryptography;

namespace CtxDrop.Tests;

public sealed class MinerInputTests
{
    [Theory]
    [InlineData(".docx", "word", true)] [InlineData(".docm", "word", false)]
    [InlineData(".fodt", "word", false)] [InlineData(".odt", "word", true)]
    [InlineData(".xlsx", "sheet", true)] [InlineData(".xlsm", "sheet", false)]
    [InlineData(".pptx", "slides", true)] [InlineData(".fodp", "slides", false)]
    [InlineData(".txt", "pdf", true)] [InlineData(".bin", "unknown", false)]
    public void Registry_limits_native_formats_without_hiding_mime_detected_pdf(string extension, string format, bool accepted)
    {
        var input = new InputItem { Path = "C:/owned/input" + extension, BaseDir = "C:/owned", Kind = FileKind.Document, Format = format, Size = 10 };
        var action = ActionRegistry.Create(Make.Settings()).Single(action => action.Id == "doc.layout.local");
        Assert.Equal(accepted, action.Accepts(input));
    }
    [Fact]
    public async Task Renamed_pdf_is_frozen_with_pdf_extension_and_identical_bytes()
    {
        using var directory = new TestDir(); var path = directory.File("renamed.txt", "%PDF-1.7\nOwned PDF fixture\n");
        var input = Make.Item(path, directory.Path); var sourceHash = SHA256.HashData(await File.ReadAllBytesAsync(path));
        string work = Path.Combine(directory.Path, "layout-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(work);
        string frozen = await Handlers.MinerInputAsync(input, work, CancellationToken.None);
        Assert.Equal(".pdf", Path.GetExtension(frozen));
        Assert.Equal(work, Path.GetDirectoryName(frozen));
        Assert.True(WatchFiles.IsOperationTemporary(frozen));
        Assert.Equal(sourceHash, SHA256.HashData(await File.ReadAllBytesAsync(frozen)));
        Assert.Equal(sourceHash, SHA256.HashData(await File.ReadAllBytesAsync(path)));
        await Assert.ThrowsAsync<IOException>(() => Handlers.MinerInputAsync(input, work, CancellationToken.None));
        Assert.Equal(sourceHash, SHA256.HashData(await File.ReadAllBytesAsync(frozen)));
    }
    [Fact]
    public async Task Snapshot_refuses_changed_size_oversize_and_cancellation_before_copy()
    {
        using var directory = new TestDir(); var path = directory.File("source.txt", "%PDF-1.7\n"); var stale = Make.Item(path, directory.Path);
        string work = Path.Combine(directory.Path, "layout-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(work);
        await File.AppendAllTextAsync(path, "changed");
        await Assert.ThrowsAsync<ToolException>(() => Handlers.MinerInputAsync(stale, work, CancellationToken.None));
        using (var growing = new FileStream(path, FileMode.Open, FileAccess.Write)) growing.SetLength(64L * 1024 * 1024 + 1);
        await Assert.ThrowsAsync<ToolException>(() => Handlers.MinerInputAsync(Make.Item(path, directory.Path), work, CancellationToken.None));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Handlers.MinerInputAsync(stale, work, new CancellationToken(true)));
        Assert.Empty(Directory.GetFiles(work));
    }
    [Fact]
    public async Task Office_input_is_frozen_and_cannot_bypass_size_limit_after_classification()
    {
        using var directory = new TestDir(); var path = directory.File("source.docx", new byte[] { 0x50, 0x4B, 3, 4, 0x14, 0, 0, 0 });
        var input = Make.Item(path, directory.Path); string work = Path.Combine(directory.Path, "layout-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(work);
        string snapshot = await Handlers.MinerInputAsync(input, work, CancellationToken.None);
        Assert.NotEqual(path, snapshot); Assert.Equal(".docx", Path.GetExtension(snapshot)); Assert.True(WatchFiles.IsOperationTemporary(snapshot));
        Assert.Equal(await File.ReadAllBytesAsync(path), await File.ReadAllBytesAsync(snapshot));
        await File.AppendAllTextAsync(path, "changed");
        await Assert.ThrowsAsync<ToolException>(() => Handlers.MinerInputAsync(input, work, CancellationToken.None));
        using (var oversized = new FileStream(path, FileMode.Open, FileAccess.Write)) oversized.SetLength(64L * 1024 * 1024 + 1);
        await Assert.ThrowsAsync<ToolException>(() => Handlers.MinerInputAsync(Make.Item(path, directory.Path), work, CancellationToken.None));
    }
}
