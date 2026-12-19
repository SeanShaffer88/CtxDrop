using System.Runtime.InteropServices;
using System.Text;

namespace CtxDrop.Core;

internal static class WindowsSqliteWriter
{
    private const string Library = "winsqlite3.dll";
    private const int MaxColumns = 256;
    private const int MaxHeaderBytes = 512;
    private const int Ok = 0, Row = 100, Done = 101;
    private const int ReadWrite = 2;
    private static readonly nint CopyTextOnBind = new(-1); // SQLITE_TRANSIENT
    private static readonly Lazy<bool> Availability = new(Probe);

    internal static bool IsAvailable => Availability.Value;

    private static bool Probe()
    {
        if (!OperatingSystem.IsWindows() || !NativeLibrary.TryLoad(
            Library, typeof(WindowsSqliteWriter).Assembly, DllImportSearchPath.System32, out nint module))
            return false;
        try
        {
            string[] exports = ["sqlite3_open_v2", "sqlite3_close", "sqlite3_prepare_v2", "sqlite3_step",
                "sqlite3_reset", "sqlite3_finalize", "sqlite3_bind_text", "sqlite3_errmsg", "sqlite3_column_text"];
            return exports.All(name => NativeLibrary.TryGetExport(module, name, out _));
        }
        finally { NativeLibrary.Free(module); }
    }

    internal static void ValidateRows(IReadOnlyList<string[]> rows, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (rows.Count == 0)
            throw new ToolException("CSV to SQLite needs a header row. No output was saved.");
        string[] header = rows[0];
        if (header.Length is < 1 or > MaxColumns)
            throw new ToolException("CSV to SQLite supports up to 256 columns. No output was saved.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in header)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(name) || !names.Add(name) || Encoding.UTF8.GetByteCount(name) > MaxHeaderBytes)
                throw new ToolException("CSV to SQLite needs nonempty, unique column names (ignoring case) of at most 512 UTF-8 bytes. No output was saved.");
        }
        for (int i = 1; i < rows.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (rows[i].Length != header.Length)
                throw new ToolException($"CSV record {i + 1} does not have the same field count as the header. No output was saved.");
        }
    }

    internal static void Write(string stagedPath, IReadOnlyList<string[]> rows, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsAvailable) throw new ToolException("Windows SQLite is not available on this PC.");
        // Work only on a newly reserved staging file; never open an existing database for writing.
        using (File.Open(stagedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        int opened = Open(stagedPath, out nint db, ReadWrite, 0);
        try
        {
            Require(db, opened);
            nint mode = Prepare(db, "PRAGMA journal_mode=MEMORY");
            try
            {
                int result = Step(mode);
                if (result != Row) throw Error(db);
                if (!string.Equals(Marshal.PtrToStringUTF8(ColumnText(mode, 0)), "memory", StringComparison.OrdinalIgnoreCase))
                    throw new ToolException("SQLite could not use an in-memory journal. No output was saved.");
                Require(db, Step(mode), Done);
            }
            finally { FinalizeStatement(mode); }

            Execute(db, "PRAGMA temp_store=MEMORY");
            Execute(db, "BEGIN");
            // Names are SQL identifiers, not commands. Escape double quotes; bind every cell as text.
            string columns = string.Join(", ", rows[0].Select(name => $"\"{name.Replace("\"", "\"\"", StringComparison.Ordinal)}\" TEXT NOT NULL"));
            Execute(db, $"CREATE TABLE \"data\" ({columns})");
            string values = string.Join(", ", Enumerable.Repeat("?", rows[0].Length));
            nint insert = Prepare(db, $"INSERT INTO \"data\" VALUES ({values})");
            try
            {
                for (int row = 1; row < rows.Count; row++)
                {
                    ct.ThrowIfCancellationRequested();
                    for (int column = 0; column < rows[row].Length; column++)
                    {
                        string value = rows[row][column];
                        // The terminating byte also makes empty strings non-null to SQLite.
                        byte[] utf8 = new byte[Encoding.UTF8.GetByteCount(value) + 1];
                        Encoding.UTF8.GetBytes(value.AsSpan(), utf8);
                        Require(db, BindText(insert, column + 1, utf8, utf8.Length - 1, CopyTextOnBind));
                    }
                    Require(db, Step(insert), Done);
                    Require(db, Reset(insert));
                }
            }
            finally { FinalizeStatement(insert); }

            ct.ThrowIfCancellationRequested();
            Execute(db, "COMMIT");
            Require(db, Close(db));
            db = 0;
            ct.ThrowIfCancellationRequested();
        }
        finally
        {
            // Closing rolls back any open transaction. The caller discards this staged file on failure.
            if (db != 0) Close(db);
        }
    }

    private static void Execute(nint db, string sql)
    {
        nint stmt = Prepare(db, sql);
        try { Require(db, Step(stmt), Done); }
        finally { FinalizeStatement(stmt); }
    }

    private static nint Prepare(nint db, string sql)
    {
        Require(db, PrepareStatement(db, sql, -1, out nint stmt, 0));
        return stmt;
    }

    private static void Require(nint db, int actual, int expected = Ok)
    {
        if (actual != expected) throw Error(db);
    }

    private static ToolException Error(nint db) =>
        new($"SQLite could not create the database: {(db == 0 ? "Cannot open the staging file." : Marshal.PtrToStringUTF8(ErrorMessage(db)) + ".")} No output was saved.");

    [DllImport(Library, EntryPoint = "sqlite3_open_v2", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint db, int flags, nint vfs);
    [DllImport(Library, EntryPoint = "sqlite3_close", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int Close(nint db);
    [DllImport(Library, EntryPoint = "sqlite3_prepare_v2", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int PrepareStatement(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out nint statement, nint tail);
    [DllImport(Library, EntryPoint = "sqlite3_step", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int Step(nint stmt);
    [DllImport(Library, EntryPoint = "sqlite3_reset", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int Reset(nint stmt);
    [DllImport(Library, EntryPoint = "sqlite3_finalize", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int FinalizeStatement(nint stmt);
    [DllImport(Library, EntryPoint = "sqlite3_bind_text", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int BindText(nint stmt, int bindIndex, byte[] text, int length, nint destroy);
    [DllImport(Library, EntryPoint = "sqlite3_errmsg", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint ErrorMessage(nint db);
    [DllImport(Library, EntryPoint = "sqlite3_column_text", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint ColumnText(nint stmt, int column);
}