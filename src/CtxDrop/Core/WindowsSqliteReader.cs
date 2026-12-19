using System.Runtime.InteropServices;
using System.Text;

namespace CtxDrop.Core;

internal sealed record SqliteTable(string[] Columns, IReadOnlyList<object?[]> Rows);

/// <summary>Read one ordinary stored table from a private, standalone SQLite snapshot.</summary>
internal static class WindowsSqliteReader
{
    private const string Library = "winsqlite3.dll";
    internal const int MaxDatabaseBytes = 32 * 1024 * 1024;
    private const int MaxExportBytes = 16 * 1024 * 1024;
    private const int MaxValueBytes = 1024 * 1024;
    private const int MaxColumns = 256;
    private const int ReadOnly = 1, Ok = 0, Row = 100, Done = 101;
    private const int Integer = 1, Real = 2, Text = 3, Blob = 4, Null = 5;
    private const int LimitLength = 0, LimitColumn = 2;
    private const int AuthorizerDeny = 1, AuthorizerRead = 20, AuthorizerSelect = 21;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly Lazy<bool> Availability = new(Probe);
    internal static bool IsAvailable => Availability.Value;

    private static bool Probe()
    {
        if (!OperatingSystem.IsWindows() || !NativeLibrary.TryLoad(
            Library, typeof(WindowsSqliteReader).Assembly, DllImportSearchPath.System32, out nint module))
            return false;
        try
        {
            string[] exports = ["sqlite3_libversion_number", "sqlite3_open_v2", "sqlite3_close", "sqlite3_db_readonly",
                "sqlite3_prepare_v2", "sqlite3_step", "sqlite3_finalize", "sqlite3_column_count", "sqlite3_column_type",
                "sqlite3_column_int64", "sqlite3_column_double", "sqlite3_column_text", "sqlite3_column_bytes",
                "sqlite3_limit", "sqlite3_progress_handler", "sqlite3_set_authorizer", "sqlite3_stmt_readonly"];
            // PRAGMA table_list is needed to distinguish real tables from virtual-table shadow data.
            return exports.All(name => NativeLibrary.TryGetExport(module, name, out _)) && Version() >= 3037000;
        }
        finally { NativeLibrary.Free(module); }
    }

    internal static async Task CopySnapshot(string inputPath, string snapshotPath, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // On Windows the read share denies concurrent write/delete handles for the copy's lifetime.
        using var input = new FileStream(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        long length = input.Length;
        if (length is < 100 or > MaxDatabaseBytes)
            throw Problem("Use a standalone SQLite database between 100 bytes and 32 MiB.");
        byte[] header = new byte[100];
        await input.ReadExactlyAsync(header.AsMemory(), ct).ConfigureAwait(false);
        if (!header.AsSpan(0, 16).SequenceEqual("SQLite format 3\0"u8))
            throw Problem("This file does not have a SQLite database header.");
        if (header[18] != 1 || header[19] != 1 ||
            File.Exists(inputPath + "-wal") || File.Exists(inputPath + "-shm") || File.Exists(inputPath + "-journal"))
            throw Problem("Use a closed, standalone SQLite copy in rollback-journal mode, without WAL or journal sidecar files.");

        input.Position = 0;
        await using var output = new FileStream(snapshotPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await input.CopyToAsync(output, ct).ConfigureAwait(false);
        if (output.Length != length) throw Problem("The source size changed during the copy.");
    }

    internal static SqliteTable ReadSnapshot(string snapshotPath, CancellationToken ct, string tableName = "", bool listOnly = false)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsAvailable) throw Problem("This action needs Windows SQLite 3.37 or newer.");
        int rc = Open(snapshotPath, out nint db, ReadOnly, 0);
        try
        {
            if (rc != Ok || db == 0 || DbReadOnly(db, "main") != 1)
                throw Problem("Windows could not open a read-only SQLite snapshot.");

            using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
            budget.CancelAfter(TimeSpan.FromSeconds(20));
            var progress = new ProgressCallback(_ => budget.IsCancellationRequested ? 1 : 0);
            ProgressHandler(db, 1000, progress, 0);
            AuthorizerCallback? authorizer = null;
            try
            {
                _ = Limit(db, LimitLength, MaxValueBytes);
                _ = Limit(db, LimitColumn, MaxColumns);
                Execute(db, "PRAGMA query_only=ON");
                Execute(db, "PRAGMA trusted_schema=OFF");
                Execute(db, "PRAGMA temp_store=MEMORY");
                using (var trusted = Prepare(db, "PRAGMA trusted_schema", budget.Token))
                    if (!trusted.Next() || ColumnInt64(trusted.Handle, 0) != 0)
                        throw Problem("Windows SQLite could not disable trusted schema operations.");

                var tables = ListTables(db, budget.Token);
                if (listOnly)
                    return new(["name", "kind", "columns"], tables.Select(item =>
                        new object?[] { item.Name, item.Kind, item.Columns }).ToArray());
                string table = FindTable(tables, tableName);
                string quoted = QuoteIdentifier(table);
                var columns = new List<string>();
                using (var schema = Prepare(db, $"PRAGMA main.table_xinfo({quoted})", budget.Token))
                    while (schema.Next())
                    {
                        if (ColumnInt64(schema.Handle, 6) != 0)
                            throw Problem("Use a table without generated or hidden columns.");
                        string label = ReadText(schema.Handle, 1, 512);
                        if (string.IsNullOrWhiteSpace(label) || label.IndexOf('\0') >= 0 || columns.Count >= MaxColumns)
                            throw Problem("Use between 1 and 256 named columns, each up to 512 UTF-8 bytes.");
                        columns.Add(label);
                    }
                if (columns.Count == 0 || columns.Distinct(StringComparer.Ordinal).Count() != columns.Count)
                    throw Problem("The database table needs unique, nonempty column names.");

                // Only SELECT and reads of the one named main table are allowed after inspecting metadata.
                // SQLite never receives an expression or file path from a SQL cell.
                authorizer = (_, action, name, _, database, _) => action switch
                {
                    AuthorizerSelect => Ok,
                    AuthorizerRead when string.Equals(Marshal.PtrToStringUTF8(name), table, StringComparison.Ordinal) &&
                        string.Equals(Marshal.PtrToStringUTF8(database), "main", StringComparison.Ordinal) => Ok,
                    _ => AuthorizerDeny,
                };
                if (SetAuthorizer(db, authorizer, 0) != Ok)
                    throw Problem("Windows SQLite could not restrict the export query.");

                string columnSql = string.Join(", ", columns.Select(QuoteIdentifier));
                using var query = Prepare(db, $"SELECT {columnSql} FROM main.{quoted}", budget.Token);
                if (StmtReadOnly(query.Handle) != 1 || ColumnCount(query.Handle) != columns.Count)
                    throw Problem("The database changed or does not contain a supported stored table.");

                var rows = new List<object?[]>();
                long bytes = columns.Sum(column => StrictUtf8.GetByteCount(column));
                while (query.Next())
                {
                    if (rows.Count + 2 > Handlers.DelimitedMaxRows ||
                        (long)(rows.Count + 2) * columns.Count > Handlers.DelimitedMaxCells)
                        throw Problem("The SQLite table exceeds the export row or cell limit.");
                    var cells = new object?[columns.Count];
                    for (int i = 0; i < cells.Length; i++)
                    {
                        budget.Token.ThrowIfCancellationRequested();
                        object? value = ColumnType(query.Handle, i) switch
                        {
                            Null => null,
                            Integer => ColumnInt64(query.Handle, i),
                            Real => ReadReal(query.Handle, i),
                            Text => ReadText(query.Handle, i, MaxValueBytes),
                            Blob => throw Problem("This export does not support binary BLOB cells."),
                            _ => throw Problem("A SQLite cell has an unsupported storage type."),
                        };
                        bytes += value is string text ? StrictUtf8.GetByteCount(text) : 32;
                        if (bytes > MaxExportBytes) throw Problem("The stored table exceeds the 16 MiB export data limit.");
                        cells[i] = value;
                    }
                    rows.Add(cells);
                }
                ct.ThrowIfCancellationRequested();
                return new(columns.ToArray(), rows);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw Problem("Reading the SQLite table exceeded 20 seconds.");
            }
            finally
            {
                if (authorizer is not null) _ = SetAuthorizer(db, null, 0);
                ProgressHandler(db, 0, null, 0);
                GC.KeepAlive(progress);
                GC.KeepAlive(authorizer);
            }
        }
        finally { if (db != 0) _ = Close(db); }
    }

    private sealed record TableInfo(string Name, string Kind, long Columns);

    private static IReadOnlyList<TableInfo> ListTables(nint db, CancellationToken ct)
    {
        using var list = Prepare(db, "PRAGMA main.table_list", ct);
        var result = new List<TableInfo>();
        while (list.Next())
        {
            string name = ReadText(list.Handle, 1, 512);
            if (name.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase)) continue;
            if (result.Count >= 1000) throw Problem("The database has more than 1,000 schema entries.");
            result.Add(new(name, ReadText(list.Handle, 2, 32), ColumnInt64(list.Handle, 3)));
        }
        return result.OrderBy(item => item.Name, StringComparer.Ordinal).ToArray();
    }

    private static string FindTable(IReadOnlyList<TableInfo> choices, string requested)
    {
        if (requested.Length > 512 || requested.Contains('\0') || StrictUtf8.GetByteCount(requested) > 512)
            throw Problem("Use a valid table name of at most 512 UTF-8 bytes.");
        if (choices.Count == 0) throw Problem("No ordinary user table was found.");
        TableInfo? selected;
        if (requested.Length == 0)
        {
            if (choices.Count != 1 || choices[0].Kind != "table")
                throw Problem("Enter a table name when the database does not have exactly one user table and no views or virtual tables. List SQLite tables to see the names.");
            selected = choices[0];
        }
        else selected = choices.FirstOrDefault(item => item.Name.Equals(requested, StringComparison.Ordinal));
        if (selected is null || selected.Kind != "table" || string.IsNullOrWhiteSpace(selected.Name))
            throw Problem("Enter the exact name of an ordinary stored table. Views and virtual tables cannot be exported.");
        if (selected.Columns is < 1 or > MaxColumns)
            throw Problem("Use a SQLite table with at most 256 columns.");
        return selected.Name;
    }

    private static double ReadReal(nint statement, int column)
    {
        double value = ColumnDouble(statement, column);
        return double.IsFinite(value) ? value : throw Problem("A SQLite REAL value is not finite.");
    }

    private static string ReadText(nint statement, int column, int limit)
    {
        nint text = ColumnText(statement, column);
        int length = ColumnBytes(statement, column);
        if (length < 0 || length > limit) throw Problem("A SQLite value or identifier exceeds the export length limit.");
        if (text == 0) throw Problem("A SQLite text value could not be read.");
        if (length == 0) return "";
        byte[] buffer = new byte[length];
        Marshal.Copy(text, buffer, 0, length);
        if (Array.IndexOf(buffer, (byte)0) >= 0) throw Problem("SQLite text with embedded NUL characters is not supported.");
        try { return StrictUtf8.GetString(buffer); }
        catch (DecoderFallbackException) { throw Problem("A SQLite text value is not valid UTF-8."); }
    }

    private static string QuoteIdentifier(string value) => "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    private static ToolException Problem(string message) => new(message + " No output was saved.");

    private static void Execute(nint db, string sql)
    {
        using var stmt = Prepare(db, sql, default);
        while (stmt.Next()) { }
    }

    private static Statement Prepare(nint db, string sql, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        int rc = PrepareStatement(db, sql, -1, out nint stmt, 0);
        if (rc == Ok && stmt != 0) return new(stmt, ct);
        if (stmt != 0) _ = FinalizeStatement(stmt);
        ct.ThrowIfCancellationRequested();
        throw Problem("The SQLite schema is invalid or not supported by the read-only exporter.");
    }

    private sealed class Statement(nint statement, CancellationToken ct) : IDisposable
    {
        internal nint Handle { get; private set; } = statement;
        internal bool Next()
        {
            ct.ThrowIfCancellationRequested();
            int next = Step(Handle);
            ct.ThrowIfCancellationRequested();
            return next switch { Row => true, Done => false, _ => throw Problem("Windows SQLite could not read the stored table.") };
        }
        public void Dispose()
        {
            if (Handle != 0) _ = FinalizeStatement(Handle);
            Handle = 0;
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ProgressCallback(nint context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int AuthorizerCallback(nint context, int operation, nint parameter1, nint parameter2, nint database, nint trigger);

    [DllImport(Library, EntryPoint = "sqlite3_libversion_number", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int Version();
    [DllImport(Library, EntryPoint = "sqlite3_open_v2", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint db, int flags, nint vfs);
    [DllImport(Library, EntryPoint = "sqlite3_close", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int Close(nint db);
    [DllImport(Library, EntryPoint = "sqlite3_db_readonly", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DbReadOnly(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string database);
    [DllImport(Library, EntryPoint = "sqlite3_prepare_v2", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int PrepareStatement(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out nint statement, nint tail);
    [DllImport(Library, EntryPoint = "sqlite3_step", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int Step(nint stmt);
    [DllImport(Library, EntryPoint = "sqlite3_finalize", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int FinalizeStatement(nint stmt);
    [DllImport(Library, EntryPoint = "sqlite3_column_count", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int ColumnCount(nint stmt);
    [DllImport(Library, EntryPoint = "sqlite3_column_type", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int ColumnType(nint stmt, int i);
    [DllImport(Library, EntryPoint = "sqlite3_column_int64", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern long ColumnInt64(nint stmt, int i);
    [DllImport(Library, EntryPoint = "sqlite3_column_double", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern double ColumnDouble(nint stmt, int i);
    [DllImport(Library, EntryPoint = "sqlite3_column_text", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint ColumnText(nint stmt, int i);
    [DllImport(Library, EntryPoint = "sqlite3_column_bytes", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int ColumnBytes(nint stmt, int i);
    [DllImport(Library, EntryPoint = "sqlite3_limit", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int Limit(nint db, int id, int value);
    [DllImport(Library, EntryPoint = "sqlite3_progress_handler", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void ProgressHandler(nint db, int instructions, ProgressCallback? callback, nint context);
    [DllImport(Library, EntryPoint = "sqlite3_set_authorizer", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SetAuthorizer(nint db, AuthorizerCallback? callback, nint context);
    [DllImport(Library, EntryPoint = "sqlite3_stmt_readonly", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int StmtReadOnly(nint stmt);
}
