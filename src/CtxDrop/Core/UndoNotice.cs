namespace CtxDrop.Core;

/// <summary>
/// The rule behind the Undo button on the menu's done notice. The notice covers the last
/// run only: a job that ended Done and recorded a backup batch gives the user one click
/// back to how things were, through the same <see cref="BackupStore.Restore"/> the
/// Backups window and the CLI use. The rule is pure store reads, so it is tested without
/// a window.
/// </summary>
public static class UndoNotice
{
    /// <summary>
    /// A batch the notice may offer to undo: it exists, its journal is on disk, and the
    /// run completed — the same rule the Backups window uses to enable Restore. A failed
    /// or canceled run's batch never qualifies, and neither does a batch with no journal.
    /// Restore marks a batch "undone", so an undone batch fails this rule: the offer is
    /// gone after one undo, and the button cannot undo the same batch twice.
    /// </summary>
    public static bool CanUndo(BackupBatch? batch) =>
        batch is { Status: "completed" } && File.Exists(Path.Combine(batch.Dir, "batch.json"));

    /// <summary>
    /// The undoable batches of one finished run, in job order: each job that ended Done
    /// and named its saved batch, loaded back from the store and checked with
    /// <see cref="CanUndo"/>. A run that recorded no batch — it backed nothing up — gives
    /// an empty list, and the notice shows no Undo button.
    /// </summary>
    public static List<BackupBatch> BatchesForRun(Settings settings, IEnumerable<JobResult> results)
    {
        var batches = new List<BackupBatch>();
        foreach (var result in results)
            if (result.Status == JobStatus.Done && result.BackupBatchId is { } id
                && BackupStore.Find(settings, id) is { } batch && CanUndo(batch))
                batches.Add(batch);
        return batches;
    }
}
