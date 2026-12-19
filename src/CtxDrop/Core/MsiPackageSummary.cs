using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace CtxDrop.Core;

/// <summary>Metadata only. No Windows Installer session or package execution is created.</summary>
internal static class MsiPackageSummary
{
    internal const string ActionId = "file.msi.summary";
    internal const long MaxPackageBytes = 64L * 1024 * 1024;
    internal const int MaxSelection = 32;
    const uint Success = 0, NoMoreItems = 259;
    // Windows Installer package storage CLSID. A patch (C1086) and transform (C1082) are different.
    static readonly Guid InstallerPackage = new("000C1084-0000-0000-C000-000000000046");
    static readonly byte[] CompoundMagic = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];
    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
    };

    internal sealed record Report(string Schema, string ProductCode, string ProductVersion,
        string? UpgradeCode, ushort? ProductLanguage);

    internal static bool Accepts(InputItem item) => OperatingSystem.IsWindows() && item.Root is null &&
        item.Ext == ".msi" && item.Readable && !item.CloudOnly && item.HasMsiHeader;

    // Preflight direct CLI/MCP invocation before generic folder walking, probing, or tool discovery.
    internal static (List<InputItem>, List<string>, bool) PrepareInputs(IReadOnlyList<string> paths,
        CancellationToken ct)
    {
        if (paths.Count > MaxSelection)
            throw new ToolException("Select at most 32 individual MSI files.");
        var inputs = new List<InputItem>();
        var seen = new HashSet<string>(PathIdentity.Comparer);
        foreach (var input in paths)
        {
            ct.ThrowIfCancellationRequested();
            string path;
            try { path = Path.GetFullPath(input.Trim().Trim('"')); }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { continue; }
            if (!seen.Add(path)) continue;
            bool identified = TryProbe(path, out long size);
            inputs.Add(new InputItem { Path = path, BaseDir = Path.GetDirectoryName(path) ?? "", Size = size,
                Readable = identified, HasMsiHeader = identified, Format = identified ? "msi" : "" });
        }
        return (inputs, [], false);
    }

    internal static void RequireOutput(string directory)
    {
        try
        {
            if (LocalPath(directory) && MutationPathPolicy.System.Check(directory) is null &&
                new DriveInfo(Path.GetPathRoot(directory)!).DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase))
                return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        throw new ToolException("Choose a standard output folder on a local fixed NTFS drive.");
    }

    internal static bool TryProbe(string path, out long size) => TryProbe(path, out size, out _);

    internal static bool TryProbe(string path, out long size, out bool ordinary)
    {
        size = 0;
        ordinary = false;
        try
        {
            if (!Path.GetExtension(path).Equals(".msi", StringComparison.OrdinalIgnoreCase) || !LocalPath(path) ||
                MutationPathPolicy.System.Check(path) is not null) return false;
            using var pin = WindowsRestoreHandle.Open(path, forRemoval: false, requireLocalContent: true);
            size = pin.ReadableLength;
            ordinary = true;
            return size <= MaxPackageBytes && IsPackage(pin);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    static bool LocalPath(string path)
    {
        if (!OperatingSystem.IsWindows() || path.Length is < 3 or > 259 ||
            path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal) ||
            !Path.IsPathFullyQualified(path) || Path.GetPathRoot(path) is not { Length: 3 } root ||
            !char.IsAsciiLetter(root[0]) || root[1] != ':' || path.AsSpan(3).Contains(':')) return false;
        return new DriveInfo(root).DriveType == DriveType.Fixed;
    }

    // [MS-CFB] header and first directory entry only. There is no stream enumeration or
    // FAT-chain traversal here. The native database reader validates the storage afterward.
    static bool IsPackage(WindowsRestoreHandle pin)
    {
        if (pin.ReadableLength < 1024 || pin.ReadableLength > MaxPackageBytes) return false;
        Span<byte> header = stackalloc byte[512];
        pin.ReadAt(0, header);
        if (!header[..8].SequenceEqual(CompoundMagic) || U16(header[28..]) != 0xFFFE ||
            U16(header[32..]) != 6) return false;
        int version = U16(header[26..]), shift = U16(header[30..]);
        if ((version, shift) is not ((3, 9) or (4, 12))) return false;
        long sectorSize = 1L << shift;
        long offset = ((long)BinaryPrimitives.ReadUInt32LittleEndian(header[48..]) + 1) * sectorSize;
        if (pin.ReadableLength % sectorSize != 0 || offset > pin.ReadableLength - sectorSize) return false;
        Span<byte> root = stackalloc byte[128];
        pin.ReadAt(offset, root);
        return root[66] == 5 && U16(root[64..]) == 22 &&
            root[..22].SequenceEqual(Encoding.Unicode.GetBytes("Root Entry\0")) &&
            new Guid(root.Slice(80, 16)) == InstallerPackage;
    }

    static ushort U16(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);

    internal static Report Read(string path, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var token = deadline.Token;
        try
        {
            token.ThrowIfCancellationRequested();
            if (!Path.GetExtension(path).Equals(".msi", StringComparison.OrdinalIgnoreCase) || !LocalPath(path) ||
                MutationPathPolicy.System.Check(path) is not null) throw Invalid();
            // Hold the source and its ordinary parents until all database handles close.
            using var pin = WindowsRestoreHandle.Open(path, forRemoval: false, requireLocalContent: true);
            if (!IsPackage(pin)) throw Invalid();
            token.ThrowIfCancellationRequested();
            // MSIDBOPEN_READONLY == 0. Never use MsiOpenPackage or read records as streams.
            uint status = MsiOpenDatabase(path, 0, out uint raw);
            using var database = new Handle(raw);
            if (status != Success || raw == 0) throw Invalid();
            string code = GuidProperty(Query(raw, "SELECT `Value` FROM `Property` WHERE `Property` = 'ProductCode'", token))
                ?? throw Invalid();
            string version = VersionProperty(Query(raw, "SELECT `Value` FROM `Property` WHERE `Property` = 'ProductVersion'", token));
            string? upgrade = GuidProperty(Query(raw, "SELECT `Value` FROM `Property` WHERE `Property` = 'UpgradeCode'", token));
            string? languageValue = Query(raw, "SELECT `Value` FROM `Property` WHERE `Property` = 'ProductLanguage'", token);
            ushort? language = languageValue is null ? null :
                ushort.TryParse(languageValue, NumberStyles.None, CultureInfo.InvariantCulture, out ushort number) ? number : throw Invalid();
            token.ThrowIfCancellationRequested();
            return new("ctxdrop.msi-summary/1", code, version, upgrade, language);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ToolException("The MSI summary reached its time limit. No report was saved.");
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw Invalid();
        }
    }

    static string? Query(uint database, string statement, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        uint status = MsiDatabaseOpenView(database, statement, out uint v);
        using var view = new Handle(v);
        if (status != Success || v == 0 || MsiViewExecute(v, 0) != Success) throw Invalid();
        ct.ThrowIfCancellationRequested();
        status = MsiViewFetch(v, out uint r);
        using var record = new Handle(r);
        if (status == NoMoreItems) return null;
        if (status != Success || r == 0) throw Invalid();
        var value = new StringBuilder(65);
        uint length = 65;
        if (MsiRecordGetString(r, 1, value, ref length) != Success || length is < 1 or > 64)
            throw Invalid();
        status = MsiViewFetch(v, out uint extra);
        using var duplicate = new Handle(extra);
        if (status != NoMoreItems) throw Invalid();
        ct.ThrowIfCancellationRequested();
        return value.ToString();
    }

    static string? GuidProperty(string? value) => value is null ? null :
        Guid.TryParseExact(value, "B", out var guid) && guid != Guid.Empty
            ? guid.ToString("B").ToUpperInvariant() : throw Invalid();

    static string VersionProperty(string? value)
    {
        var parts = value?.Split('.');
        if (parts is not { Length: 3 } || !byte.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            || !byte.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minor)
            || !ushort.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var build)) throw Invalid();
        return FormattableString.Invariant($"{major}.{minor}.{build}");
    }

    internal static async Task Export(JobContext c, CancellationToken ct)
    {
        var report = Read(c.Item.Path, ct);
        RequireOutput(new OutputPlanner(c.Settings, allowFallback: false).ConfiguredDir(c.Item.Dir));
        var target = c.NewSuffixed("_msi-summary", ".json");
        await using var file = new FileStream(target.TempPath, FileMode.CreateNew, FileAccess.Write,
            FileShare.None, 4096, FileOptions.Asynchronous);
        await JsonSerializer.SerializeAsync(file, report, Json, ct).ConfigureAwait(false);
    }

    static ToolException Invalid() => new(
        "Use a readable local MSI package up to 64 MiB with valid product metadata. Patches and transforms are not supported.");

    readonly record struct Handle(uint Value) : IDisposable
    {
        public void Dispose() { if (Value != 0) MsiCloseHandle(Value); }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("msi.dll", EntryPoint = "MsiOpenDatabaseW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint MsiOpenDatabase(string path, nint mode, out uint database);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("msi.dll", EntryPoint = "MsiDatabaseOpenViewW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint MsiDatabaseOpenView(uint database, string query, out uint view);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("msi.dll", ExactSpelling = true)]
    static extern uint MsiViewExecute(uint view, uint record);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("msi.dll", ExactSpelling = true)]
    static extern uint MsiViewFetch(uint view, out uint record);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("msi.dll", EntryPoint = "MsiRecordGetStringW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint MsiRecordGetString(uint record, uint field, StringBuilder value, ref uint length);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("msi.dll", ExactSpelling = true)]
    static extern uint MsiCloseHandle(uint value);
}
