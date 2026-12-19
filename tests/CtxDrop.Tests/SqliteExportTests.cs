using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CtxDrop.Tests;

public sealed class SqliteExportTests
{
    private const string Schema = """"
        CREATE TABLE "Quarterly ""notes""" ("item" TEXT, "qty" INTEGER, "ratio" REAL, "memo" TEXT);
        INSERT INTO "Quarterly ""notes""" VALUES ('001', 9007199254740993, 2.0, NULL);
        INSERT INTO "Quarterly ""notes""" VALUES ('=1+1', -9223372036854775808, -1.125,
            'café | <note>' || char(10) || 'second');
        """";

    [Theory]
    [InlineData(".json", ".db")]
    [InlineData(".jsonl", ".sqlite3")]
    [InlineData(".yaml", ".sqlite")]
    [InlineData(".csv", ".sqlite")]
    [InlineData(".tsv", ".sqlite")]
    [InlineData(".xlsx", ".sqlite")]
    [InlineData(".html", ".sqlite")]
    [InlineData(".md", ".sqlite")]
    public async Task Shared_action_exports_stored_values_and_never_mutates_the_database(string target, string source)
    {
        if (!WindowsSqliteReader.IsAvailable) return;
        using var dir = new TestDir();
        string input = Create(dir, "table" + source, Schema);
        byte[] sourceBytes = File.ReadAllBytes(input);
        string existing = dir.File("table" + target, "existing output");
        string odd = dir.File("not-a-database.db", new string('x', 150));
        string action = "data.sqlite." + target[1..];
        var settings = new Settings();
        var run = await Automation.RunAsync(new(action, [input, odd], new Dictionary<string, string>(), null),
            settings, null, default);
        Assert.True(run["ok"]!.GetValue<bool>(), run.ToJsonString());
        Assert.Equal(odd, Assert.Single(run["not_applicable"]!.AsArray())!.GetValue<string>());
        string converted = Assert.Single(run["outputs"]!.AsArray())!.GetValue<string>();
        Assert.EndsWith(target, converted, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(existing, converted);
        Assert.Equal("existing output", File.ReadAllText(existing));
        Assert.Equal(sourceBytes, File.ReadAllBytes(input));
        Assert.False(File.Exists(input + "-wal"));
        Assert.False(File.Exists(input + "-shm"));
        Assert.False(File.Exists(input + "-journal"));

        if (target is ".json" or ".jsonl" or ".yaml")
        {
            var text = File.ReadAllText(converted);
            if (target == ".jsonl") text = "[" + string.Join(",", File.ReadAllLines(converted)) + "]";
            if (target == ".yaml") text = StructuredDataConversions.YamlToJson(text, default);
            using var doc = JsonDocument.Parse(text);
            Assert.Equal(2, doc.RootElement.GetArrayLength());
            var first = doc.RootElement.EnumerateArray().Single(x => x.GetProperty("item").GetString() == "001");
            var last = doc.RootElement.EnumerateArray().Single(x => x.GetProperty("item").GetString() == "=1+1");
            Assert.Equal(9007199254740993L, first.GetProperty("qty").GetInt64());
            Assert.Equal(long.MinValue, last.GetProperty("qty").GetInt64());
            Assert.Equal(JsonValueKind.Null, first.GetProperty("memo").ValueKind);
            Assert.Equal(-1.125, last.GetProperty("ratio").GetDouble());
            Assert.Equal("café | <note>\nsecond", last.GetProperty("memo").GetString());
            if (target != ".yaml") Assert.Equal("2.0", first.GetProperty("ratio").GetRawText());
        }
        else if (target == ".xlsx")
        {
            var cells = SpreadsheetCsv.Read(converted, default);
            Assert.Equal(new[] { "item", "qty", "ratio", "memo" }, cells[0]);
            Assert.Contains(cells, row => row.SequenceEqual(new[] { "001", "9007199254740993", "2.0", "" }));
            Assert.Contains(cells, row => row[0] == "=1+1" && row[1] == "-9223372036854775808");
        }
        else
        {
            string text = File.ReadAllText(converted);
            Assert.Contains("001", text);
            Assert.Contains("9007199254740993", text);
            Assert.Contains("=1+1", text);
            Assert.Contains("café", WebUtility.HtmlDecode(text));
            if (target == ".html")
            {
                Assert.Contains("&lt;note&gt;", text);
                Assert.Contains("default-src 'none'", text);
            }
            else if (target == ".md") Assert.Contains("\\| &lt;note&gt;<br>second", text);
        }
    }

    [Theory]
    [InlineData("CREATE TABLE a (x); CREATE TABLE b (y);", "exactly one user table")]
    [InlineData("CREATE TABLE a (x); CREATE VIEW v AS SELECT x FROM a;", "no views")]
    [InlineData("CREATE TABLE a (x,y AS (x+1)); INSERT INTO a(x) VALUES(2);", "generated")]
    [InlineData("CREATE TABLE a (x); INSERT INTO a VALUES (x'010203');", "BLOB")]
    [InlineData("CREATE TABLE a (x); INSERT INTO a VALUES (char(0));", "NUL")]
    [InlineData("CREATE TABLE a (x); INSERT INTO a VALUES (9e999);", "not finite")]
    [InlineData("PRAGMA user_version=3;", "ordinary user table")]
    public async Task Unsupported_tables_fail_with_no_new_output(string sql, string expected)
    {
        if (!WindowsSqliteReader.IsAvailable) return;
        using var dir = new TestDir();
        string input = Create(dir, "bad.sqlite", sql);
        byte[] before = File.ReadAllBytes(input);
        string sentinel = dir.File("bad.json", "keep me");
        var run = await Automation.RunAsync(new("data.sqlite.json", [input], new Dictionary<string, string>(), null),
            new Settings(), null, default);
        Assert.False(run["ok"]!.GetValue<bool>(), run.ToJsonString());
        Assert.Contains(expected, run.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(run["outputs"]!.AsArray());
        Assert.Equal("keep me", File.ReadAllText(sentinel));
        Assert.Equal(before, File.ReadAllBytes(input));
        Assert.Equal(2, Directory.GetFiles(dir.Path).Length);
    }

    [Fact]
    public async Task Multi_table_listing_exposes_exact_names_and_selected_export_ignores_views()
    {
        if (!WindowsSqliteReader.IsAvailable) return;
        using var dir = new TestDir();
        string input = Create(dir, "inventory.db", Schema + """
            CREATE TABLE spare (x); INSERT INTO spare VALUES ('other table');
            CREATE VIEW label AS SELECT x FROM spare;
            """);
        var known = new InputItem { Path = input, BaseDir = dir.Path, Size = new FileInfo(input).Length };
        Detector.Classify(known);
        var other = new InputItem { Path = dir.File("fake.db", new string('x', 180)), BaseDir = dir.Path, Size = 180 };
        Detector.Classify(other);
        var settings = new Settings();
        var menu = ActionMenuTree.Build(ActionRegistry.Create(settings), [known, other], MenuContentEvidence.Inspect([known, other]));
        static IEnumerable<ActionMenuLeaf> Leaves(IEnumerable<ActionMenuNode> tree) =>
            tree.SelectMany(node => node is ActionMenuLeaf leaf ? [leaf] : node is ActionMenuBranch branch ? Leaves(branch.Children) : []);
        var sqliteActions = Leaves(menu).Where(item => item.Action.Id.StartsWith("data.sqlite.", StringComparison.Ordinal)).ToArray();
        Assert.Equal(9, sqliteActions.Length);
        Assert.All(sqliteActions, action => Assert.Same(known, Assert.Single(action.Targets)));

        var listed = await Automation.RunAsync(new("data.sqlite.tables", [input], new Dictionary<string, string>(), null), settings, null, default);
        Assert.True(listed["ok"]!.GetValue<bool>(), listed.ToJsonString());
        string output = Assert.Single(listed["outputs"]!.AsArray())!.GetValue<string>();
        Assert.EndsWith("inventory_tables.json", output);
        using var metadata = JsonDocument.Parse(File.ReadAllText(output));
        Assert.Equal(3, metadata.RootElement.GetArrayLength());
        Assert.Contains(metadata.RootElement.EnumerateArray(), row => row.GetProperty("name").GetString() == "Quarterly \"notes\"" &&
            row.GetProperty("kind").GetString() == "table");
        Assert.Contains(metadata.RootElement.EnumerateArray(), row => row.GetProperty("name").GetString() == "label" &&
            row.GetProperty("kind").GetString() == "view");

        var selected = await Automation.RunAsync(new("data.sqlite.json", [input],
            new Dictionary<string, string> { ["table"] = "Quarterly \"notes\"" }, null), settings, null, default);
        Assert.True(selected["ok"]!.GetValue<bool>(), selected.ToJsonString());
        string data = File.ReadAllText(Assert.Single(selected["outputs"]!.AsArray())!.GetValue<string>());
        Assert.Contains("9007199254740993", data);
        Assert.DoesNotContain("other table", data);

        var bad = await Automation.RunAsync(new("data.sqlite.json", [input],
            new Dictionary<string, string> { ["table"] = "label" }, null), settings, null, default);
        Assert.False(bad["ok"]!.GetValue<bool>(), bad.ToJsonString());
        Assert.Contains("Views and virtual tables cannot be exported", bad.ToJsonString());
        Assert.Empty(bad["outputs"]!.AsArray());
    }

    [Fact]
    public async Task Rollback_mode_only_and_copy_obeys_cancel()
    {
        if (!WindowsSqliteReader.IsAvailable) return;
        using var dir = new TestDir();
        string input = Create(dir, "test.sqlite", "PRAGMA journal_mode=WAL; CREATE TABLE test (value TEXT);");
        string output = Path.Combine(dir.Path, "snapshot.sqlite");
        byte[] before = File.ReadAllBytes(input);
        Assert.Equal(2, before[18]); // Header reports WAL even after SQLite removes a clean sidecar.
        var wal = await Assert.ThrowsAsync<ToolException>(() => WindowsSqliteReader.CopySnapshot(input, output, default));
        Assert.Contains("rollback-journal mode", wal.Message);
        Assert.False(File.Exists(output));
        Assert.Equal(before, File.ReadAllBytes(input));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WindowsSqliteReader.CopySnapshot(input, output, cancellation.Token));
        Assert.False(File.Exists(output));
    }

    [Fact]
    public async Task Without_rowid_tables_work_and_empty_jsonl_fails_clearly()
    {
        if (!WindowsSqliteReader.IsAvailable) return;
        using var dir = new TestDir();
        string input = Create(dir, "without.sqlite", "CREATE TABLE t (id TEXT PRIMARY KEY, n INTEGER) WITHOUT ROWID; INSERT INTO t VALUES ('a',17);");
        var result = await Automation.RunAsync(new("data.sqlite.json", [input], new Dictionary<string, string>(), null),
            new Settings(), null, default);
        Assert.True(result["ok"]!.GetValue<bool>(), result.ToJsonString());
        string empty = Create(dir, "empty.sqlite", "CREATE TABLE t (id TEXT);");
        var blank = await Automation.RunAsync(new("data.sqlite.jsonl", [empty], new Dictionary<string, string>(), null),
            new Settings(), null, default);
        Assert.False(blank["ok"]!.GetValue<bool>(), blank.ToJsonString());
        Assert.Contains("at least one row", blank.ToJsonString(), StringComparison.OrdinalIgnoreCase);
    }

    private static string Create(TestDir dir, string file, string sql)
    {
        string fullPath = Path.Combine(dir.Path, file);
        int rc = Open(fullPath, out nint db, 0x02 | 0x04, 0);
        try
        {
            Assert.Equal(0, rc);
            int statement = Execute(db, sql, 0, 0, out nint error);
            if (error != 0) Free(error);
            Assert.Equal(0, statement);
        }
        finally { if (db != 0) Assert.Equal(0, Close(db)); }
        return fullPath;
    }

    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_open_v2", CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint db, int flags, nint vfs);
    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_exec", CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int Execute(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, nint callback, nint arg, out nint error);
    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_free", CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void Free(nint ptr);
    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_close", CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int Close(nint db);
}
