namespace CtxDrop.Core;

/// <summary>
/// The rule behind the Open outputs button on the menu's done notice. The notice
/// covers the last run only: a job that ended Done and left at least one output on
/// disk gives the user one click to those files. The rule is plain file-system
/// reads, so it is tested without a window.
/// </summary>
public static class OpenOutputsNotice
{
    public enum TargetKind { RevealFile, OpenFolder }

    /// <summary>What one click opens: a file to select in its folder, or a folder to open.</summary>
    public sealed record Target(TargetKind Kind, string Path);

    /// <summary>
    /// The outputs the notice may offer to open, in job order: the outputs of jobs
    /// that ended Done, and only the ones still on disk. A failed, canceled, or
    /// skipped job's outputs never qualify, and neither does an output the user
    /// has since deleted. No qualifying output means no button.
    /// </summary>
    public static List<string> OutputsForRun(IEnumerable<JobResult> results)
    {
        var outputs = new List<string>();
        foreach (var result in results)
            if (result.Status == JobStatus.Done)
                foreach (var output in result.Outputs)
                    if (File.Exists(output) || Directory.Exists(output))
                        outputs.Add(output);
        return outputs;
    }

    /// <summary>
    /// Where one click goes. A single file output opens its folder with the file
    /// selected. Anything else opens a folder: the folder output itself when the
    /// output is a folder, else the folder that holds the first output.
    /// </summary>
    public static Target? TargetFor(IReadOnlyList<string> outputs)
    {
        if (outputs.Count == 0) return null;
        var first = outputs[0];
        if (outputs.Count == 1 && File.Exists(first))
            return new Target(TargetKind.RevealFile, first);
        var folder = Directory.Exists(first) ? first : Path.GetDirectoryName(first);
        return folder is null ? null : new Target(TargetKind.OpenFolder, folder);
    }

    /// <summary>
    /// The one file the Open With item may act on: the run's only output, when it
    /// is a file still on disk. A folder output and a many-output run give null —
    /// Open With is a one-file shell action, so the button's split section is not
    /// offered for them.
    /// </summary>
    public static string? OpenWithTarget(IReadOnlyList<string> outputs) =>
        outputs.Count == 1 && File.Exists(outputs[0]) ? outputs[0] : null;
}
