using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

internal sealed record OwnedEntry(string Path, string Kind, string? Sha256, long Length, uint Volume, ulong FileId);
internal sealed record ProbeReceipt(string Schema, string Id, string Root, string ExplorerRoot, string? DesktopRoot, List<OwnedEntry> Entries);

internal static class Fixtures
{
    internal const string Schema = "ctxdrop.live-file-click-fixtures/1";
    internal static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    internal static string Hash(string path)
    {
        using var handle = OpenOwnedPath(path, false, delete: false);
        return Hash(handle, Information(handle).Length, 1024 * 1024);
    }

    internal static SafeFileHandle HoldFile(string path, string expectedHash, int bound)
    {
        var handle = OpenOwnedPath(path, false, delete: false);
        try
        {
            Require(Hash(handle, Information(handle).Length, bound).Equals(expectedHash, StringComparison.OrdinalIgnoreCase), "Pinned application file hash changed.");
            return handle;
        }
        catch { handle.Dispose(); throw; }
    }

    internal static byte[] ReadBounded(string path, int bound)
    {
        using var handle = OpenOwnedPath(path, false, delete: false);
        long length = Information(handle).Length; Require(length > 0 && length <= bound, "Owned read exceeds its bound.");
        byte[] bytes = new byte[(int)length]; int offset = 0;
        while (offset < bytes.Length)
        {
            int count = RandomAccess.Read(handle, bytes.AsSpan(offset), offset); Require(count > 0, "Owned read ended early."); offset += count;
        }
        return bytes;
    }

    internal static ProbeReceipt Prepare(string parent, bool desktop)
    {
        Require(OperatingSystem.IsWindows(), "Windows is required.");
        parent = FullExistingDirectory(parent);
        string id = Guid.NewGuid().ToString("N");
        string root = System.IO.Path.Combine(parent, "followup-fileclick-" + id);
        NewDirectory(root);
        string explorer = System.IO.Path.Combine(root, "fixtures");
        NewDirectory(explorer);
        string? desktopRoot = desktop ? DesktopPath() : null;
        var receipt = new ProbeReceipt(Schema, id, root, explorer, desktopRoot, []);
        Save(receipt);
        AddDirectory(receipt, System.IO.Path.Combine(explorer, "CtxDrop-directory-" + id));
        AddFile(receipt, System.IO.Path.Combine(explorer, "CtxDrop-held-" + id + ".txt"), Encoding.UTF8.GetBytes("Original owned CtxDrop hold-and-click fixture.\n"));
        AddFile(receipt, System.IO.Path.Combine(explorer, "CtxDrop-held-" + id + ".pdf"), MinimalPdf());
        AddFile(receipt, System.IO.Path.Combine(explorer, "CtxDrop-other-" + id + ".txt"), Encoding.UTF8.GetBytes("Original owned stale-selection fixture.\n"));
        if (desktopRoot is not null)
        {
            AddFile(receipt, System.IO.Path.Combine(desktopRoot, "CtxDrop-held-" + id + "-desktop.txt"), Encoding.UTF8.GetBytes("Original owned direct Desktop fixture.\n"));
            AddFile(receipt, System.IO.Path.Combine(desktopRoot, "CtxDrop-held-" + id + "-desktop.pdf"), MinimalPdf());
            AddDirectory(receipt, System.IO.Path.Combine(desktopRoot, "CtxDrop-directory-" + id + "-desktop"));
        }
        return receipt;
    }

    static void AddDirectory(ProbeReceipt receipt, string path)
    {
        NewDirectory(path);
        var identity = Identity(path, true);
        receipt.Entries.Add(new(path, "directory", null, 0, identity.Volume, identity.FileId));
        Save(receipt);
    }

    static void AddFile(ProbeReceipt receipt, string path, byte[] bytes)
    {
        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
        {
            file.Write(bytes); file.Flush(flushToDisk: true);
            var info = Information(file.SafeFileHandle);
            receipt.Entries.Add(new(path, "file", Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), bytes.Length, info.Volume, info.FileId));
            Save(receipt);
        }
    }

    static void Save(ProbeReceipt receipt)
    {
        string temporary = System.IO.Path.Combine(receipt.Root, "receipt-" + Guid.NewGuid().ToString("N") + ".tmp");
        using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(file, receipt, Json); file.Flush(flushToDisk: true);
        }
        File.Move(temporary, System.IO.Path.Combine(receipt.Root, "receipt.json"), overwrite: true);
    }

    internal static ProbeReceipt Load(string path, string expectedHash)
    {
        Require(System.IO.Path.IsPathFullyQualified(path), "Receipt path must be absolute.");
        path = System.IO.Path.GetFullPath(path);
        Require(System.IO.Path.GetFileName(path) == "receipt.json", "Use the exact owned receipt.");
        NoReparseAncestors(System.IO.Path.GetDirectoryName(path)!);
        byte[] bytes;
        using (var handle = OpenOwnedPath(path, false, delete: false))
        {
            long length = Information(handle).Length;
            Require(length is > 0 and <= 32768, "Receipt exceeds its bound.");
            bytes = new byte[(int)length];
            int count = RandomAccess.Read(handle, bytes, 0);
            Require(count == bytes.Length, "Receipt read was incomplete.");
        }
        Require(Convert.ToHexString(SHA256.HashData(bytes)).Equals(expectedHash, StringComparison.OrdinalIgnoreCase), "Receipt hash changed.");
        var receipt = JsonSerializer.Deserialize<ProbeReceipt>(bytes, Json) ?? throw new InvalidDataException("Missing receipt.");
        Require(receipt.Schema == Schema && Regex.IsMatch(receipt.Id, "\\A[0-9a-f]{32}\\z"), "Unknown fixture identity.");
        Require(receipt.Root == System.IO.Path.GetDirectoryName(path) && System.IO.Path.GetFileName(receipt.Root) == "followup-fileclick-" + receipt.Id, "Receipt root mismatch.");
        Require(receipt.ExplorerRoot == System.IO.Path.Combine(receipt.Root, "fixtures"), "Explorer fixture root mismatch.");
        Require(receipt.Entries.Count is 4 or 7 && receipt.Entries.Select(entry => entry.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() == receipt.Entries.Count, "Fixture count/identity mismatch.");
        if (receipt.DesktopRoot is not null) Require(receipt.DesktopRoot.Equals(DesktopPath(), StringComparison.OrdinalIgnoreCase), "Desktop known-folder mapping changed.");
        foreach (var entry in receipt.Entries)
        {
            Require(System.IO.Path.IsPathFullyQualified(entry.Path), "Fixture path must be absolute.");
            string? parent = System.IO.Path.GetDirectoryName(entry.Path);
            bool onDesktop = receipt.DesktopRoot is not null && parent!.Equals(receipt.DesktopRoot, StringComparison.OrdinalIgnoreCase);
            Require(parent == receipt.ExplorerRoot || onDesktop, "Fixture escaped its exact parent.");
            string name = System.IO.Path.GetFileName(entry.Path);
            Require(name.StartsWith("CtxDrop-", StringComparison.Ordinal) && name.Contains(receipt.Id, StringComparison.Ordinal), "Fixture name lost its GUID ownership.");
            Require(entry.Kind is "file" or "directory", "Unknown fixture kind.");
            if (entry.Kind == "file") Require(name.EndsWith(".txt", StringComparison.Ordinal) || name.EndsWith(".pdf", StringComparison.Ordinal), "Unexpected fixture extension.");
        }
        return receipt;
    }

    internal static void Verify(ProbeReceipt receipt)
    {
        foreach (var entry in receipt.Entries) Verify(entry);
    }

    internal static void Verify(OwnedEntry entry)
    {
        using var handle = OpenVerified(entry, delete: false);
    }

    internal static object CleanupDesktop(ProbeReceipt receipt)
    {
        var removed = new List<string>(); var preserved = new List<object>();
        foreach (var entry in receipt.Entries.Where(entry => receipt.DesktopRoot is not null && System.IO.Path.GetDirectoryName(entry.Path)!.Equals(receipt.DesktopRoot, StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                DeleteVerified(entry);
                if (File.Exists(entry.Path) || Directory.Exists(entry.Path))
                    preserved.Add(new { entry.Path, error = "Disposition accepted but path still exists; no path deletion fallback was attempted." });
                else removed.Add(entry.Path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            { preserved.Add(new { entry.Path, error = error.Message }); }
        }
        var evidence = new { schema = "ctxdrop.live-file-click-cleanup/1", removed, preserved, workFixturesRetainedAsEvidence = true };
        File.WriteAllText(System.IO.Path.Combine(receipt.Root, "desktop-cleanup.json"), JsonSerializer.Serialize(evidence, Json));
        return evidence;
    }

    internal static void DeleteVerified(OwnedEntry entry)
    {
        // The same non-share-delete handle spans identity, hash and disposition.
        using var handle = OpenVerified(entry, delete: true);
        if (entry.Kind == "directory") Require(!Directory.EnumerateFileSystemEntries(entry.Path).Any(), "Owned directory is no longer empty; preserve it.");
        Disposition(handle);
    }

    static void Disposition(SafeFileHandle handle)
    {
        Require(Marshal.SizeOf<FileDisposition>() == 1, "FILE_DISPOSITION_INFO ABI mismatch.");
        var disposition = new FileDisposition { Delete = 1 };
        if (!SetFileInformationByHandle(handle, 4, ref disposition, 1))
            throw new IOException("Native owned-entry disposition refused; preserve it.", Marshal.GetLastPInvokeError());
    }

    internal static OwnedEntry NewTestFile(string path, byte[] bytes)
    {
        NoReparseAncestors(System.IO.Path.GetDirectoryName(path)!);
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        file.Write(bytes); file.Flush(true); var info = Information(file.SafeFileHandle);
        return new(path, "file", Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), bytes.Length, info.Volume, info.FileId);
    }

    internal static void AssertHeldRenameDeniedAndDelete(OwnedEntry entry, string destination)
    {
        Require(System.IO.Path.GetDirectoryName(destination) == System.IO.Path.GetDirectoryName(entry.Path) && !File.Exists(destination), "Owned rename target mismatch.");
        using var handle = OpenVerified(entry, delete: true);
        bool denied = false;
        try { File.Move(entry.Path, destination); }
        catch (IOException error) when ((error.HResult & 0xffff) == 32) { denied = true; }
        Require(denied && File.Exists(entry.Path) && !File.Exists(destination), "Verified held handle did not deny replacement/rename.");
        Disposition(handle);
    }

    internal static OwnedEntry NewTestReparse(ProbeReceipt receipt)
    {
        Require(receipt.DesktopRoot is null, "Reparse selftest must not include Desktop fixtures.");
        string link = System.IO.Path.Combine(receipt.ExplorerRoot, "CtxDrop-junction-" + receipt.Id);
        string target = System.IO.Path.Combine(receipt.ExplorerRoot, "CtxDrop-junction-target-" + receipt.Id);
        NewDirectory(target); NewDirectory(link);
        byte[] substitute = Encoding.Unicode.GetBytes(@"\??\" + target), print = Encoding.Unicode.GetBytes(target);
        int dataLength = checked(8 + substitute.Length + 2 + print.Length + 2);
        Require(dataLength + 8 <= 16384, "Owned reparse buffer exceeds its bound.");
        byte[] buffer = new byte[dataLength + 8];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(buffer, 0xA0000003);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(4), (ushort)dataLength);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(10), (ushort)substitute.Length);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(12), (ushort)(substitute.Length + 2));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(14), (ushort)print.Length);
        substitute.CopyTo(buffer, 16); print.CopyTo(buffer, 18 + substitute.Length);
        using var handle = OpenOwnedPath(link, true, delete: false, write: true);
        Require(DeviceIoControl(handle, 0x000900A4, buffer, (uint)buffer.Length, 0, 0, out _, 0), "Owned junction selftest creation unsupported; preserve evidence and report incomplete.");
        return new(link, "directory", null, 0, 0, 0);
    }

    internal static (OwnedEntry Alias, string Original) NewTestHardlink(ProbeReceipt receipt)
    {
        Require(receipt.DesktopRoot is null, "Hardlink selftest must not include Desktop fixtures.");
        string original = System.IO.Path.Combine(receipt.ExplorerRoot, "CtxDrop-hardlink-original-" + receipt.Id + ".txt");
        var source = NewTestFile(original, [7, 8, 9]);
        string alias = System.IO.Path.Combine(receipt.ExplorerRoot, "CtxDrop-hardlink-alias-" + receipt.Id + ".txt");
        Require(CreateHardLink(alias, original, 0), "Owned hardlink fixture creation failed.");
        return (source with { Path = alias }, original);
    }

    internal static string FullExistingDirectory(string path)
    {
        Require(System.IO.Path.IsPathFullyQualified(path), "Directory must be absolute.");
        path = System.IO.Path.GetFullPath(path).TrimEnd(System.IO.Path.DirectorySeparatorChar);
        Require(Directory.Exists(path), "Directory does not exist."); NoReparseAncestors(path); return path;
    }

    internal static void NoReparseAncestors(string path)
    {
        for (var current = new DirectoryInfo(System.IO.Path.GetFullPath(path)); current is not null; current = current.Parent)
            Require(current.Exists && (current.Attributes & FileAttributes.ReparsePoint) == 0, "Reparse or missing directory ancestor refused.");
    }

    internal static void NewDirectory(string path)
    {
        NoReparseAncestors(System.IO.Path.GetDirectoryName(path)!);
        if (!CreateDirectory(path, 0)) throw new IOException("New owned directory could not be created.", Marshal.GetLastPInvokeError());
    }

    internal static (uint Volume, ulong FileId) Identity(string path, bool directory)
    {
        using var handle = OpenOwnedPath(path, directory, delete: false);
        var info = Information(handle); return (info.Volume, info.FileId);
    }

    static SafeFileHandle OpenVerified(OwnedEntry entry, bool delete)
    {
        var handle = OpenOwnedPath(entry.Path, entry.Kind == "directory", delete);
        try
        {
            var before = Information(handle);
            Require(before.Volume == entry.Volume && before.FileId == entry.FileId, "Fixture native identity changed; preserve it.");
            if (entry.Kind == "file")
            {
                Require(before.Links == 1, "Hardlinked fixture refused; preserve every link.");
                Require(before.Length == entry.Length && Hash(handle, entry.Length, 1024 * 1024) == entry.Sha256, "Fixture bytes changed; preserve it.");
            }
            var after = Information(handle);
            Require(before.Volume == after.Volume && before.FileId == after.FileId && before.Length == after.Length && before.Attributes == after.Attributes &&
                before.CreationLow == after.CreationLow && before.CreationHigh == after.CreationHigh && before.WriteLow == after.WriteLow && before.WriteHigh == after.WriteHigh &&
                before.Links == after.Links, "Fixture metadata changed during verification; preserve it.");
            return handle;
        }
        catch { handle.Dispose(); throw; }
    }

    static SafeFileHandle OpenOwnedPath(string path, bool directory, bool delete, bool write = false)
    {
        Require(System.IO.Path.IsPathFullyQualified(path), "Owned path must be absolute.");
        // OPEN_REPARSE_POINT validates the opened entry, not a prior path attribute query.
        // FILE_SHARE_READ denies replacement, rename, deletion and concurrent writers.
        var handle = CreateFile(path, 0x80000000u | (delete ? 0x10000u : 0) | (write ? 0x40000000u : 0), 1, 0, 3,
            0x00200000u | (directory ? 0x02000000u : 0), 0);
        try
        {
            Require(!handle.IsInvalid, "Cannot open an unchanged owned entry; preserve it.");
            var info = Information(handle);
            Require((info.Attributes & ((uint)FileAttributes.ReparsePoint | 0x1000u | 0x40000u | 0x400000u)) == 0 && ((info.Attributes & (uint)FileAttributes.Directory) != 0) == directory,
                "Opened fixture type/reparse/offline/recall identity is unsupported; preserve it.");
            var final = new StringBuilder(32768);
            uint count = GetFinalPathNameByHandle(handle, final, (uint)final.Capacity, 0);
            Require(count > 0 && count < final.Capacity, "Owned final path exceeds its bound.");
            string resolved = final.ToString();
            if (resolved.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) resolved = @"\\" + resolved[8..];
            else if (resolved.StartsWith(@"\\?\", StringComparison.Ordinal)) resolved = resolved[4..];
            Require(System.IO.Path.GetFullPath(resolved).Equals(System.IO.Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase), "Owned final path changed; preserve it.");
            return handle;
        }
        catch { handle.Dispose(); throw; }
    }

    static string Hash(SafeFileHandle handle, long length, int bound)
    {
        Require(length >= 0 && length <= bound, "Owned hash input exceeds its bound.");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[65536]; long offset = 0;
        while (offset < length)
        {
            int count = RandomAccess.Read(handle, buffer.AsSpan(0, (int)Math.Min(buffer.Length, length - offset)), offset);
            Require(count > 0, "Owned file ended during hashing."); hash.AppendData(buffer, 0, count); offset += count;
        }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    static FileInfoNative Information(SafeFileHandle handle)
    {
        Require(GetFileInformationByHandle(handle, out var info), "Cannot inspect opened fixture identity."); return info;
    }

    internal static string DesktopPath()
    {
        Guid id = new("B4BFCC3A-DB2C-424C-B029-7FE99A87C641");
        Marshal.ThrowExceptionForHR(SHGetKnownFolderPath(ref id, 0, 0, out var pointer));
        try { return FullExistingDirectory(Marshal.PtrToStringUni(pointer) ?? throw new IOException("Desktop known folder missing.")); }
        finally { Marshal.FreeCoTaskMem(pointer); }
    }

    static byte[] MinimalPdf()
    {
        string[] objects = ["<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>", "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>", "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"];
        const string content = "BT /F1 12 Tf 20 100 Td (Owned CtxDrop click fixture) Tj ET\n";
        var pdf = new StringBuilder("%PDF-1.4\n"); var offsets = new List<int>();
        foreach (var body in objects.Append("<< /Length " + content.Length + " >>\nstream\n" + content + "endstream"))
        { offsets.Add(pdf.Length); pdf.Append(offsets.Count).Append(" 0 obj\n").Append(body).Append("\nendobj\n"); }
        int xref = pdf.Length; pdf.Append("xref\n0 6\n0000000000 65535 f \n");
        foreach (int offset in offsets) pdf.Append(offset.ToString("D10", System.Globalization.CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        pdf.Append("trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    internal static void Require(bool condition, string message) { if (!condition) throw new InvalidDataException(message); }
    [StructLayout(LayoutKind.Sequential)] struct FileInfoNative
    {
        public uint Attributes, CreationLow, CreationHigh, AccessLow, AccessHigh, WriteLow, WriteHigh, Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        public readonly ulong FileId => ((ulong)IndexHigh << 32) | IndexLow;
        public readonly long Length => checked((long)(((ulong)SizeHigh << 32) | SizeLow));
    }
    [StructLayout(LayoutKind.Sequential)] struct FileDisposition { public byte Delete; }
    [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateDirectory(string path, nint security);
    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInfoNative information);
    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)] static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder path, uint size, uint flags);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetFileInformationByHandle(SafeFileHandle handle, int informationClass, ref FileDisposition information, uint size);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] input, uint inputSize, nint output, uint outputSize, out uint returned, nint overlapped);
    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateHardLink(string path, string existing, nint security);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHGetKnownFolderPath(ref Guid id, uint flags, nint token, out nint path);
}
