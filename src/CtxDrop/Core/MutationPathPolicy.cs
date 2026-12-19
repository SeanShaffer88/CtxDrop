using System.Runtime.InteropServices;
using System.Text;

namespace CtxDrop.Core;

/// <summary>Windows mutation preflight, not a sandbox or an atomic path binding.</summary>
internal sealed class MutationPathPolicy
{
    internal static MutationPathPolicy System { get; } = new(null);
    readonly string[] roots;

    // Tests use private synthetic roots without changing process-wide policy.
    internal MutationPathPolicy(IEnumerable<string>? protectedRoots)
    {
        if (!OperatingSystem.IsWindows()) { roots = []; return; }
        roots = (protectedRoots ?? WindowsRoots()).Where(Path.IsPathFullyQualified)
            .Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    static IEnumerable<string> WindowsRoots()
    {
        foreach (var folder in new[] {
            Environment.SpecialFolder.Windows, Environment.SpecialFolder.System, Environment.SpecialFolder.SystemX86,
            Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.CommonApplicationData })
            yield return Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
        // A 32-bit process may resolve ProgramFiles to the x86 tree.
        if (Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess
            && Environment.GetEnvironmentVariable("ProgramW6432") is { } native)
            yield return native;
    }

    internal string? Check(string raw)
    {
        if (!OperatingSystem.IsWindows()) return null;
        const string uncertain = "CtxDrop could not check this path for protected folders or links. Choose a regular local folder.";
        try
        {
            string path = raw.Replace('/', '\\');
            if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\'
                || path[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries).Any(InvalidComponent))
                return "CtxDrop does not change files here. Use a regular absolute local path, not a network, device or alternate-stream path.";
            path = Path.GetFullPath(path);
            if (IsProtected(path)) return Protected;
            string drive = Path.GetPathRoot(path)!;
            var driveType = new DriveInfo(drive).DriveType;
            if (driveType is DriveType.NoRootDirectory) return MissingDrive;
            if (driveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram))
                return "CtxDrop only changes files on directly attached local drives.";
            // Refuse drive-letter substitutions rather than misidentifying a protected root.
            var target = new StringBuilder(1024);
            if (QueryDosDevice(drive[..2], target, target.Capacity) == 0) return uncertain;
            if (!target.ToString().StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase))
                return "CtxDrop does not change files through substituted drive letters.";

            // Walk from the volume to the leaf. Never open or examine a child of a link,
            // and use long names to compare paths that already exist on disk.
            string current = drive;
            foreach (var component in path[drive.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, component);
                FileAttributes attrs;
                try { attrs = File.GetAttributes(current); }
                catch (FileNotFoundException) { break; }
                catch (DirectoryNotFoundException) { break; }
                if ((attrs & FileAttributes.ReparsePoint) != 0 || Detector.IsCloudOnly(attrs))
                    return "CtxDrop does not change files through links, junctions or online-only paths.";
                var longPath = new StringBuilder(260);
                int required = GetLongPathName(current, longPath, longPath.Capacity);
                if (required >= longPath.Capacity && required <= 32768)
                {
                    longPath.EnsureCapacity(required);
                    required = GetLongPathName(current, longPath, longPath.Capacity);
                }
                if (required <= 0 || required >= longPath.Capacity) return uncertain;
                current = longPath.ToString();
                if (IsProtected(current)) return Protected;
            }
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return uncertain;
        }
    }

    internal const string MissingDrive = "The selected local output drive is not available.";
    const string Protected = "CtxDrop does not change files in protected Windows, Program Files or ProgramData folders.";

    bool IsProtected(string path) => roots.Any(root => path.Equals(root, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase));

    static bool InvalidComponent(string part)
    {
        if (part is "." or "..") return false; // Normalize before comparing parent/child segments.
        if (part.EndsWith(' ') || part.EndsWith('.') || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return true;
        string stem = part.Split('.', 2)[0].TrimEnd(' ').ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" or "CLOCK$"
            || stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal))
                && "0123456789¹²³".Contains(stem[3]);
    }

    internal void Demand(string path)
    {
        if (Check(path) is { } reason) throw new IOException(reason);
    }

    [DllImport("kernel32.dll", EntryPoint = "GetLongPathNameW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int GetLongPathName(string shortPath, StringBuilder longPath, int capacity);

    [DllImport("kernel32.dll", EntryPoint = "QueryDosDeviceW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int QueryDosDevice(string deviceName, StringBuilder targetPath, int capacity);
}
