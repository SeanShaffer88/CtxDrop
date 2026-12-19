using System.Runtime.InteropServices;
using System.Text;

namespace CtxDrop.Tests;

public sealed class CsvSqliteTests
{
    [Fact]
    public async Task DatabaseHasHeaderNamesAndPreservesLiteralTextWithoutOverwriting()
    {
        Assert.True(WindowsSqliteWriter.IsAvailable);
        using var dir = new TestDir();
        const string original = "code,\"a\"\"b\",note,empty\r\n0012,\"with, comma\",\"first\r\nsecond\",\n=1+1,caf\u00E9,\"x\"\"y\",NULL\r\n";
        byte[] source = [0xef, 0xbb, 0xbf, .. Encoding.UTF8.GetBytes(original)];
        string csv = dir.File("table.csv", source);
        string occupied = dir.File("table.sqlite", "old"u8.ToArray());
        var result = await Run(csv);
        Assert.True(result["ok"]!.GetValue<bool>(), result.ToJsonString());
        string output = Assert.Single(result["outputs"]!.AsArray())!.GetValue<string>();
        Assert.Equal(Path.Combine(dir.Path, "table_2.sqlite"), output);
        Assert.Equal(new[] { "ok" }, Assert.Single(Query(output, "PRAGMA integrity_check")));
        var columns = Query(output, "PRAGMA table_info(data)");
        Assert.Equal(new[] { "code", "a\"b", "note", "empty" }, columns.Select(r => r[1]));
        Assert.All(columns, column => { Assert.Equal("TEXT", column[2]); Assert.Equal("1", column[3]); });
        var data = Query(output, "SELECT code, \"a\"\"b\", note, empty, typeof(code), typeof(empty) FROM data ORDER BY rowid");
        Assert.Collection(data,
            row => Assert.Equal(new[] { "0012", "with, comma", "first\r\nsecond", "", "text", "text" }, row),
            row => Assert.Equal(new[] { "=1+1", "caf\u00E9", "x\"y", "NULL", "text", "text" }, row));
        Assert.Equal("old", await File.ReadAllTextAsync(occupied));
        Assert.Equal(source, await File.ReadAllBytesAsync(csv));
        Assert.Equal(3, Directory.GetFiles(dir.Path).Length);
    }

    [Theory]
    [InlineData("", "header")]
    [InlineData("Same,sAME\r\n1,2", "unique")]
    [InlineData(",valid\r\n1,2", "unique")]
    [InlineData("a,b\r\n1,2\r\n3", "record 3")]
    [InlineData("a,b\r\n1,\"2", "quotation")]
    public async Task InvalidDataProducesNoOutput(string input, string error)
    {
        using var dir = new TestDir();
        byte[] source = Encoding.UTF8.GetBytes(input);
        string csv = dir.File("bad.csv", source);
        var result = await Run(csv);
        Assert.False(result["ok"]!.GetValue<bool>());
        Assert.Contains(error, result.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(result["outputs"]!.AsArray());
        Assert.Equal(source, await File.ReadAllBytesAsync(csv));
        Assert.Single(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public async Task HeaderOnlyStillCreatesAnEmptyDataTable()
    {
        using var dir = new TestDir();
        var result = await Run(dir.File("empty.csv", "name,version"u8.ToArray()));
        Assert.True(result["ok"]!.GetValue<bool>(), result.ToJsonString());
        string output = Assert.Single(result["outputs"]!.AsArray())!.GetValue<string>();
        Assert.Equal(new[] { "0" }, Assert.Single(Query(output, "SELECT count(*) FROM data")));
    }

    [Fact]
    public void CanceledWriteDoesNotCreateAStagingFile()
    {
        using var dir = new TestDir();
        string path = Path.Combine(dir.Path, "cancelled.sqlite");
        Assert.Throws<OperationCanceledException>(() => WindowsSqliteWriter.Write(path, [["name"], ["test"]], new CancellationToken(true)));
        Assert.Empty(Directory.GetFiles(dir.Path));
    }

    private static Task<System.Text.Json.Nodes.JsonObject> Run(string path) =>
        Automation.RunAsync(new("text.csv.sqlite", [path], new Dictionary<string, string>(), null), new Settings(), null, default);

    internal static List<string?[]> Query(string path, string sql)
    {
        int status = OpenReadOnly(path, out nint db, 1, 0);
        try
        {
            Assert.Equal(0, status);
            var rows = new List<string?[]>();
            int result = Exec(db, sql, (_, count, values, _) =>
            {
                rows.Add(Enumerable.Range(0, count)
                    .Select(i => Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(values, i * IntPtr.Size))).ToArray());
                return 0;
            }, 0, 0);
            Assert.Equal(0, result);
            return rows;
        }
        finally { if (db != 0) Close(db); }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ResultRow(nint state, int count, nint values, nint names);

    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_open_v2", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int OpenReadOnly([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint db, int flags, nint vfs);
    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_close", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int Close(nint db);
    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_exec", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int Exec(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, ResultRow callback, nint state, nint error);
}