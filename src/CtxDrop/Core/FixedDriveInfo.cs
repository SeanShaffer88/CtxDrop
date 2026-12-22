using System.Runtime.InteropServices;

namespace CtxDrop.Core;

/// <summary>Reads metadata for one explicitly named fixed Windows volume; never enumerates directories or disks.</summary>
internal static class FixedDriveInfo
{
    internal sealed record Space(ulong Total, ulong Free, ulong Available);
    internal sealed record Report(string schema, string drive, string file_system, ulong capacity_bytes,
        ulong free_bytes, ulong available_bytes);

    internal interface IVolume
    {
        string? ResolveDosDevice(string name);
        DriveType TypeOf(string root);
        string? VolumePath(string root);
        string? FileSystem(string volume);
        Space? GetSpace(string volume);
    }

    internal static Report Read(string root, CancellationToken ct, IVolume? api = null)
    {
        ct.ThrowIfCancellationRequested();
        if (root.Length != 3 || !char.IsAsciiLetter(root[0]) || root[1] != ':' || root[2] != '\\')
            throw new ToolException("Specify one literal drive root such as C:\\.");
        root = char.ToUpperInvariant(root[0]) + root[1..];

        if (api is null && !OperatingSystem.IsWindows())
            throw new ToolException("Drive information is available only on Windows.");
        api ??= new WindowsVolume();
        string name = root[..2];
        // Resolve only the named DOS mapping. Reject redirectors and SUBST aliases before
        // calling filesystem APIs, even if such an alias reports DRIVE_FIXED.
        string? device = api.ResolveDosDevice(name);
        if (!IsDirectDisk(device) || api.TypeOf(root) != DriveType.Fixed)
            throw NotFixed();

        string? volume = api.VolumePath(root);
        if (!TryVolumeDeviceName(volume, out string volumeName)
            || !string.Equals(api.ResolveDosDevice(volumeName), device, StringComparison.OrdinalIgnoreCase))
            throw NotFixed();

        ct.ThrowIfCancellationRequested();
        string? fs = api.FileSystem(volume!);
        if (string.IsNullOrWhiteSpace(fs)) throw Unavailable();
        ct.ThrowIfCancellationRequested();
        var space = api.GetSpace(volume!);
        if (space is null) throw Unavailable();
        ct.ThrowIfCancellationRequested();
        if (!string.Equals(api.ResolveDosDevice(name), device, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(api.ResolveDosDevice(volumeName), device, StringComparison.OrdinalIgnoreCase))
            throw Unavailable();
        return new("ctxdrop.fixed-drive-info/1", name, fs, space.Total, space.Free, space.Available);
    }

    static bool IsDirectDisk(string? device)
    {
        const string prefix = @"\Device\HarddiskVolume";
        if (device is null || !device.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || device.Length <= prefix.Length)
            return false;
        return device[prefix.Length..].All(char.IsAsciiDigit);
    }

    static bool TryVolumeDeviceName(string? path, out string name)
    {
        name = "";
        const string prefix = @"\\?\Volume";
        if (path is null || path.Length != prefix.Length + 39 || !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || path[^1] != '\\' || !Guid.TryParseExact(path.AsSpan(prefix.Length, 38), "B", out _)) return false;
        name = path[4..^1];
        return true;
    }

    static ToolException NotFixed() => new("Select an available fixed local drive. Aliases and other drive types are not supported.");
    static ToolException Unavailable() => new("Windows could not read consistent metadata for this drive.");

    sealed class WindowsVolume : IVolume
    {
        public string? ResolveDosDevice(string name)
        {
            var buffer = new char[4096];
            return QueryDosDeviceW(name, buffer, (uint)buffer.Length) == 0 ? null : FirstString(buffer);
        }

        public DriveType TypeOf(string root) => (DriveType)GetDriveTypeW(root);

        public string? VolumePath(string root)
        {
            var buffer = new char[64];
            return GetVolumeNameForVolumeMountPointW(root, buffer, (uint)buffer.Length) ? FirstString(buffer) : null;
        }

        public string? FileSystem(string volume)
        {
            var buffer = new char[64];
            // In particular do not request a volume name, serial number, or filesystem flags.
            return GetVolumeInformationW(volume, IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                buffer, (uint)buffer.Length) ? FirstString(buffer) : null;
        }

        public Space? GetSpace(string volume) =>
            GetDiskFreeSpaceExW(volume, out ulong available, out ulong total, out ulong free)
                ? new(total, free, available) : null;

        static string? FirstString(char[] buffer)
        {
            int end = Array.IndexOf(buffer, '\0');
            return end > 0 ? new string(buffer, 0, end) : null;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern uint QueryDosDeviceW(string name, [Out] char[] target, uint capacity);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern uint GetDriveTypeW(string root);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetVolumeNameForVolumeMountPointW(string root, [Out] char[] volume, uint capacity);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetVolumeInformationW(string path, IntPtr volumeName, uint volumeNameSize, IntPtr serial,
            IntPtr maximumComponentLength, IntPtr flags, [Out] char[] fileSystem, uint fileSystemSize);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetDiskFreeSpaceExW(string path, out ulong available, out ulong total, out ulong free);
    }
}
