using System.Windows.Forms;
using CtxDrop.Core;
using CtxDrop.UI;
using Xunit;

namespace CtxDrop.Tests;

public class CompletedOutputTransferTests
{
    static JobResult Job(JobStatus state, params string[] outputs) => new(state, outputs, null, null);

    [Fact]
    public void Transfer_only_selects_existing_local_files_from_completed_jobs()
    {
        using var files = new TestDir();
        var completed = files.File("✓ completed.txt", "completed result");
        var failed = files.File("failed.txt", "left by an unsuccessful run");
        var canceled = files.File("canceled.txt", "canceled");
        var skipped = files.File("skipped.txt", "skipped");

        var paths = CompletedOutputTransfer.PathsFor(
        [
            Job(JobStatus.Failed, failed),
            Job(JobStatus.Canceled, canceled),
            Job(JobStatus.Skipped, skipped),
            Job(JobStatus.Done, completed, completed, files.Path, Path.Combine(files.Path, "missing.txt"),
                @"\\server\share\skip.txt", @"relative\skip.txt"),
        ]);

        Assert.Equal([completed], paths);
        Assert.Equal("completed result", File.ReadAllText(completed));
        File.Delete(completed);
        Assert.Empty(CompletedOutputTransfer.PathsFor([Job(JobStatus.Done, completed)]));
    }

    [Fact]
    public void A_large_result_does_not_offer_silently_truncated_transfer()
    {
        using var files = new TestDir();
        var completed = files.File("would-have-been-copied.txt", "first");
        var outputs = new[] { completed }.Concat(Enumerable.Range(1, 100)
            .Select(n => Path.Combine(files.Path, $"result-{n}.txt"))).ToArray();

        Assert.Empty(CompletedOutputTransfer.PathsFor([Job(JobStatus.Done, outputs)]));
    }

    [Fact]
    public void The_transfer_data_contains_file_paths_and_a_copy_hint_without_using_clipboard()
    {
        using var files = new TestDir();
        var completed = files.File("output.txt", "output");
        using var copy = new MemoryStream([1, 0, 0, 0]);
        var data = CompletedOutputTransfer.CopyData([completed], copy);

        Assert.True(data.TryGetData<string[]>(DataFormats.FileDrop, autoConvert: false, out var paths));
        Assert.Equal([completed], paths);
        Assert.True(data.GetDataPresent("Preferred DropEffect", autoConvert: false));
        Assert.Equal("output", File.ReadAllText(completed));
    }

    [Fact]
    public void A_deleted_or_later_edited_output_is_no_longer_transferred()
    {
        using var files = new TestDir();
        var edited = files.File("edited.txt", "old");
        var intact = files.File("intact.txt", "original");
        var deleted = files.File("deleted.txt", "deleted");
        var offered = CompletedOutputTransfer.Capture([Job(JobStatus.Done, edited, intact, deleted)]);
        Assert.Equal(3, offered.Count);

        files.File("edited.txt", "new content");
        File.Delete(deleted);
        Assert.Equal([intact], CompletedOutputTransfer.Revalidate(offered));
        Assert.Equal("new content", File.ReadAllText(edited));
    }
}
