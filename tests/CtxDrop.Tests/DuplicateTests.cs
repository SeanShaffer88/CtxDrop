namespace CtxDrop.Tests;

/// <summary>Find duplicates reads only the start of same-size files unless those starts match.</summary>
public class DuplicateTests
{
    static byte[] Bytes(int size, byte fill, int changeAt = -1)
    {
        var b = new byte[size];
        Array.Fill(b, fill);
        if (changeAt >= 0) b[changeAt] ^= 0xFF;
        return b;
    }

    static async Task<(List<List<string>> Groups, List<string> FullReads)> Find(params string[] paths)
    {
        var full = new List<string>();
        var groups = await FileTools.DuplicateGroupsAsync(paths, p => p, p => new FileInfo(p).Length, null, CancellationToken.None, full.Add);
        static string Name(string p) => Path.GetFileName(p);
        return (groups.Select(g => g.Select(Name).Order().ToList()).OrderBy(g => g[0]).ToList(), full.Select(Name).Order().ToList());
    }

    [Fact]
    public async Task Finds_identical_files_and_reads_in_full_only_when_starts_match()
    {
        using var d = new TestDir();
        const int Big = 300_000; // larger than the 64 KB prefix
        var a = d.File("a.bin", Bytes(Big, 1));
        var b = d.File("b.bin", Bytes(Big, 1));                       // same as a
        var late = d.File("late.bin", Bytes(Big, 1, changeAt: Big - 1)); // same start as a, differs at the end
        var early = d.File("early.bin", Bytes(Big, 1, changeAt: 10));  // differs in the first 64 KB
        var other = d.File("other.bin", Bytes(Big + 1, 1));            // different size: never read

        var (groups, full) = await Find(a, b, late, early, other);
        Assert.Equal([["a.bin", "b.bin"]], groups);
        Assert.Equal(["a.bin", "b.bin", "late.bin"], full); // "early" was ruled out by its first 64 KB
    }

    [Fact]
    public async Task Small_files_are_settled_by_the_first_read()
    {
        using var d = new TestDir();
        var x = d.File("x.txt", "same");
        var y = d.File("y.txt", "same");
        var z = d.File("z.txt", "diff");
        var empty1 = d.File("e1.txt", "");
        var empty2 = d.File("e2.txt", "");

        var (groups, full) = await Find(x, y, z, empty1, empty2);
        Assert.Equal([["x.txt", "y.txt"]], groups); // empty files are never listed
        Assert.Empty(full);
    }
}
