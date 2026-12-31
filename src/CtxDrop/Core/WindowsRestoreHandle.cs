using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace CtxDrop.Core;

/// <summary>Holds Windows file identity across verification and mutation. No destructive path
/// fallback is allowed when a file cannot be opened without sharing writes or deletes.</summary>
internal sealed class WindowsRestoreHandle : IDisposable
{
    const uint ReadData = 0x80000000;
    const uint WriteData = 0x40000000;
    const uint DeleteAccess = 0x00010000;
    const uint ReadAttributes = 0x80;
    const uint ShareRead = 1;
    const uint CreateNew = 1;
    const uint OpenExisting = 3;
    const uint NoRecall = 0x00100000; // FILE_FLAG_OPEN_NO_RECALL (CreateFileW)
    const uint NoReparse = 0x00200000;
    const uint DirectoryHandle = 0x02000000;
    const int FileBasicInfo = 0;
    const int FileRenameInfo = 3;
    const int FileDispositionInfo = 4;
    const int FileAttributeTagInfo = 9;
    const int FileIdInfo = 18;

    readonly List<SafeFileHandle> parents;
    readonly SafeFileHandle handle;
    readonly FileStream? stream;
    readonly string parentPath;

    WindowsRestoreHandle(List<SafeFileHandle> parents, SafeFileHandle handle, string path, bool directory)
    {
        this.parents = parents;
        this.handle = handle;
        parentPath = Path.GetDirectoryName(path) ?? throw new IOException("A parent folder is required.");
        if (!directory) stream = new FileStream(handle, FileAccess.Read);
    }

    /// <summary>Pin every ordinary directory above this name so a directory move cannot redirect
    /// later pathname publication. File opens operate on the named object, not a reparse target.</summary>
    internal static List<SafeFileHandle> PinParent(string path, bool requireLocalContent = false)
    {
        if (!OperatingSystem.IsWindows()) throw new IOException("This file system cannot guard changes during Restore.");
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || !Path.IsPathFullyQualified(path) ||
            Path.GetPathRoot(path) is not { Length: 3 } root || path.AsSpan(root.Length).Contains(':'))
            throw new IOException("This path cannot be guarded during Restore.");
        var drive = new DriveInfo(root);
        if (drive.DriveType != DriveType.Fixed || !string.Equals(drive.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Replacing or removing a file during Restore requires a local NTFS drive.");
        var paths = new Stack<string>();
        string? parent = Path.GetDirectoryName(path);
        while (parent is not null)
        {
            paths.Push(parent);
            parent = Path.GetDirectoryName(parent);
        }
        var opened = new List<SafeFileHandle>(paths.Count);
        try
        {
            foreach (var directory in paths)
                opened.Add(Open(directory, ReadAttributes, directory: true, requireLocalContent));
            return opened;
        }
        catch
        {
            DisposeParents(opened);
            throw;
        }
    }

    internal static WindowsRestoreHandle Open(string path, bool directory = false, bool forRemoval = true,
        bool requireLocalContent = false)
    {
        var parents = PinParent(path, requireLocalContent);
        try
        {
            var handle = Open(path, (forRemoval ? DeleteAccess : 0) | (directory ? ReadAttributes : ReadData), directory, requireLocalContent);
            try { return new WindowsRestoreHandle(parents, handle, path, directory); }
            catch { handle.Dispose(); throw; }
        }
        catch
        {
            DisposeParents(parents);
            throw;
        }
    }

    static SafeFileHandle Open(string path, uint access, bool directory, bool requireLocalContent)
    {
        // Prefix only after the public path has been normalized and checked by PinParent.
        var opened = CreateFile(@"\\?\" + path, access, ShareRead, 0, OpenExisting,
            NoReparse | (directory ? DirectoryHandle : 0) | (requireLocalContent ? NoRecall : 0), 0);
        if (opened.IsInvalid)
        {
            var error = Win32Error("Cannot lock the file or folder for Restore.");
            opened.Dispose();
            throw error;
        }

        if (!GetAttributes(opened, FileAttributeTagInfo, out var actual, 8))
        {
            var error = Win32Error("Cannot check the opened file or folder for Restore.");
            opened.Dispose();
            throw error;
        }
        if ((actual.Flags & FileAttributes.ReparsePoint) != 0 ||
            (requireLocalContent && IsOfflinePlaceholder(actual.Flags)) ||
            ((actual.Flags & FileAttributes.Directory) != 0) != directory)
        {
            opened.Dispose();
            throw new IOException("Restore does not modify links or an unexpected type of file.");
        }
        return opened;
    }

    // Windows attributes: OFFLINE, RECALL_ON_OPEN, RECALL_ON_DATA_ACCESS.
    internal static bool IsOfflinePlaceholder(FileAttributes attributes) =>
        ((uint)attributes & 0x00441000u) != 0;

    internal long ReadableLength => stream?.Length ?? throw new IOException("A readable file is required.");

    internal uint LinkCount
    {
        get
        {
            if (!GetStandardInfo(handle, 1, out var info, (uint)Marshal.SizeOf<StandardInfo>()))
                throw Win32Error("Cannot check the opened file's links.");
            return info.Links;
        }
    }

    /// <summary>Read from the already guarded file; do not reopen its path.
    /// The caller must retain the guard and must not use the reader concurrently.</summary>
    internal Task<T> ReadLockedAsync<T>(Func<Stream, CancellationToken, Task<T>> reader, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (stream is null) throw new IOException("A readable file is required.");
        stream.Position = 0;
        return reader(stream, ct);
    }
    internal void ReadAt(long offset, Span<byte> bytes)
    {
        if (stream is null) throw new IOException("A readable file is required.");
        stream.Position = offset;
        stream.ReadExactly(bytes);
    }

    internal FileIdentity Identity() => Identity(handle);

    internal bool ContainsDirectory(FileIdentity ancestor) =>
        Identity() == ancestor || parents.Any(p => Identity(p) == ancestor);

    internal static FileIdentity Identity(SafeFileHandle file)
    {
        if (!GetIdentity(file, FileIdInfo, out var id, 24))
            throw Win32Error("Cannot identify the opened file or folder.");
        return new FileIdentity(id.Volume.ToString("X16"), id.High.ToString("X16") + id.Low.ToString("X16"));
    }

    internal FileFingerprint Fingerprint()
    {
        if (!GetBasicInfo(handle, FileBasicInfo, out var info, (uint)Marshal.SizeOf<BasicInfo>()))
            throw Win32Error("Cannot check the opened file's times.");
        return new(stream!.Length, DateTime.FromFileTimeUtc(info.LastWrite).Ticks, info.Change);
    }

    internal string ContentSha256()
    {
        stream!.Position = 0;
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>Rename this exact link within its pinned folder, not whatever a path resolves to
    /// after validation. The destination must be free.</summary>
    internal void Rename(string fullPath)
    {
        if (!PathIdentity.Comparer.Equals(parentPath, Path.GetDirectoryName(fullPath)))
            throw new IOException("This Restore rename must stay in the checked folder.");
        RenameExact(handle, fullPath);
    }

    static void RenameExact(SafeFileHandle handle, string fullPath)
    {
        var name = System.Text.Encoding.Unicode.GetBytes(@"\\?\" + fullPath);
        int rootOffset = IntPtr.Size == 8 ? 8 : 4;
        int lengthOffset = rootOffset + IntPtr.Size;
        int nameOffset = lengthOffset + 4;
        var data = new byte[checked(nameOffset + name.Length + 2)];
        BitConverter.GetBytes(name.Length).CopyTo(data, lengthOffset);
        name.CopyTo(data, nameOffset);
        if (!RenameByHandle(handle, FileRenameInfo, data, (uint)data.Length))
            throw Win32Error("Cannot rename the checked file without replacing another file.");
    }

    /// <summary>Publish a new sibling file by handle. The caller holds its checked
    /// destination directory (including all parents) until this returns.</summary>
    internal static void PublishNewFile(string fullPath, ReadOnlySpan<byte> bytes, CancellationToken ct)
    {
        var folder = Path.GetDirectoryName(fullPath) ?? throw new IOException("An output folder is required.");
        var tmpPath = Path.Combine(folder, ".ctxdrop-inventory-" + Guid.NewGuid().ToString("N") + ".tmp");
        using var temp = CreateFile(@"\\?\" + tmpPath, WriteData | DeleteAccess, 0, 0, CreateNew, NoReparse, 0);
        if (temp.IsInvalid) throw Win32Error("Cannot create the inventory staging file.");
        FileStream? stream = null;
        bool published = false;
        try
        {
            stream = new FileStream(temp, FileAccess.Write);
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
            ct.ThrowIfCancellationRequested();
            RenameExact(temp, fullPath);
            published = true;
        }
        finally
        {
            try
            {
                if (!published)
                {
                    byte deleteFile = 1;
                    if (!SetDisposition(temp, FileDispositionInfo, ref deleteFile, 1))
                        throw Win32Error("Cannot remove the inventory staging file.");
                }
            }
            finally { stream?.Dispose(); }
        }
    }

    internal void Remove()
    {
        // Windows checks folder emptiness when applying the disposition. Never remove recursively.
        byte deleteFile = 1;
        if (!SetDisposition(handle, FileDispositionInfo, ref deleteFile, 1))
            throw Win32Error("Cannot remove the checked file or empty folder.");
    }

    static IOException Win32Error(string message)
        => new(message, new Win32Exception(Marshal.GetLastWin32Error()));

    internal static void DisposeParents(List<SafeFileHandle> handles)
    {
        for (int i = handles.Count - 1; i >= 0; i--) handles[i].Dispose();
    }

    public void Dispose()
    {
        try
        {
            stream?.Dispose();
            handle.Dispose();
        }
        finally { DisposeParents(parents); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Attributes { public FileAttributes Flags; public uint Tag; }
    [StructLayout(LayoutKind.Sequential)]
    struct NativeIdentity { public ulong Volume, Low, High; }
    [StructLayout(LayoutKind.Sequential)]
    struct BasicInfo { public long Creation, LastAccess, LastWrite, Change; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)]
    struct StandardInfo { public long AllocationSize, EndOfFile; public uint Links; public byte DeletePending, Directory; }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    static extern SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);
    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    static extern bool GetAttributes(SafeFileHandle file, int kind, out Attributes data, uint size);
    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    static extern bool GetStandardInfo(SafeFileHandle file, int kind, out StandardInfo data, uint size);
    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    static extern bool GetIdentity(SafeFileHandle file, int kind, out NativeIdentity data, uint size);
    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    static extern bool GetBasicInfo(SafeFileHandle file, int kind, out BasicInfo data, uint size);
    [DllImport("kernel32.dll", EntryPoint = "SetFileInformationByHandle", SetLastError = true)]
    static extern bool SetDisposition(SafeFileHandle file, int kind, ref byte data, uint size);
    [DllImport("kernel32.dll", EntryPoint = "SetFileInformationByHandle", SetLastError = true)]
    static extern bool RenameByHandle(SafeFileHandle file, int kind, byte[] data, uint size);
}
