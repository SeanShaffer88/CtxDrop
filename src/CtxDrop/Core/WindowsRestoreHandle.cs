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
    const uint DeleteAccess = 0x00010000;
    const uint ReadAttributes = 0x80;
    const uint ShareRead = 1;
    const uint OpenExisting = 3;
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
    internal static List<SafeFileHandle> PinParent(string path)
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
                opened.Add(Open(directory, ReadAttributes, directory: true));
            return opened;
        }
        catch
        {
            DisposeParents(opened);
            throw;
        }
    }

    internal static WindowsRestoreHandle Open(string path, bool directory = false, bool forRemoval = true)
    {
        var parents = PinParent(path);
        try
        {
            var handle = Open(path, (forRemoval ? DeleteAccess : 0) | (directory ? ReadAttributes : ReadData), directory);
            try { return new WindowsRestoreHandle(parents, handle, path, directory); }
            catch { handle.Dispose(); throw; }
        }
        catch
        {
            DisposeParents(parents);
            throw;
        }
    }

    static SafeFileHandle Open(string path, uint access, bool directory)
    {
        // Prefix only after the public path has been normalized and checked by PinParent.
        var opened = CreateFile(@"\\?\" + path, access, ShareRead, 0, OpenExisting,
            NoReparse | (directory ? DirectoryHandle : 0), 0);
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
            ((actual.Flags & FileAttributes.Directory) != 0) != directory)
        {
            opened.Dispose();
            throw new IOException("Restore does not modify links or an unexpected type of file.");
        }
        return opened;
    }

    internal FileIdentity Identity()
    {
        if (!GetIdentity(handle, FileIdInfo, out var id, 24))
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

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    static extern SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);
    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    static extern bool GetAttributes(SafeFileHandle file, int kind, out Attributes data, uint size);
    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    static extern bool GetIdentity(SafeFileHandle file, int kind, out NativeIdentity data, uint size);
    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    static extern bool GetBasicInfo(SafeFileHandle file, int kind, out BasicInfo data, uint size);
    [DllImport("kernel32.dll", EntryPoint = "SetFileInformationByHandle", SetLastError = true)]
    static extern bool SetDisposition(SafeFileHandle file, int kind, ref byte data, uint size);
    [DllImport("kernel32.dll", EntryPoint = "SetFileInformationByHandle", SetLastError = true)]
    static extern bool RenameByHandle(SafeFileHandle file, int kind, byte[] data, uint size);
}
