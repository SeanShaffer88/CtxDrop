namespace CtxDrop.UI;

/// <summary>Offer exact completed output files as ordinary copy-only shell paths.
/// No clipboard or drag operation starts until the user chooses that action.</summary>
internal static class CompletedOutputTransfer
{
    // Keep synchronous metadata checks and the shell payload bounded. Large runs
    // still have Open outputs and Copy paths; never silently transfer just a prefix.
    const int MaxFiles = 100;

    public sealed record OutputFile(string Path, InputFingerprint Fingerprint);

    public static IReadOnlyList<OutputFile> Capture(IEnumerable<JobResult> results) =>
        PathsFor(results).Select(path => new OutputFile(path, InputFingerprint.Take(path)))
            .Where(file => file.Fingerprint.Size >= 0).ToArray();

    public static string[] Revalidate(IEnumerable<OutputFile> offered) => offered
        .Where(file => IsLocalOrdinaryFile(file.Path)
            && file.Fingerprint.Matches(InputFingerprint.Take(file.Path)))
        .Select(file => file.Path).ToArray();

    internal static string[] PathsFor(IEnumerable<JobResult> results)
    {
        var paths = results.Where(result => result.Status == JobStatus.Done)
            .SelectMany(result => result.Outputs).Distinct(PathIdentity.Comparer)
            .Take(MaxFiles + 1).ToArray();
        return paths.Length <= MaxFiles ? paths.Where(IsLocalOrdinaryFile).ToArray() : [];
    }

    static bool IsLocalOrdinaryFile(string path)
    {
        // The first experiment accepts drive-letter paths only, not UNC, device
        // names, relative names, alternate streams or shell/virtual items.
        if (string.IsNullOrEmpty(path) || path.Length < 4 || !char.IsAsciiLetter(path[0])
            || path[1] != ':' || path[2] != '\\' || path.IndexOf(':', 2) >= 0) return false;
        try
        {
            if (new DriveInfo(path[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram))
                return false;
            var attributes = File.GetAttributes(path);
            if (Detector.IsCloudOnly(attributes) ||
                (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.Device)) != 0)
                return false;
            // A directory junction can silently switch even a drive-letter path
            // to another volume or location. Don't offer such paths in this pilot.
            for (var folder = Path.GetDirectoryName(path); folder is not null; folder = Path.GetDirectoryName(folder))
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) return false;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    public static DataObject CopyData(string[] paths, Stream preferredEffect)
    {
        var data = new DataObject();
        data.SetData(DataFormats.FileDrop, autoConvert: false, paths);
        // The shell's clipboard convention. OLE drag also receives Copy as its
        // only allowed effect, independent of this hint.
        data.SetData("Preferred DropEffect", autoConvert: false, preferredEffect);
        return data;
    }
}
