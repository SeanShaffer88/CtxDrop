# Backups and undo

Each run that creates files records a **batch** in the backup folder. A batch tells
which files the run read and which files it made. For actions that give a file to an
external program, the batch also holds a copy of the original file from before the run.

Built-in actions never change your original files. They only write new files, and
the new files show only after CtxDrop checks the result. For these runs, undo
deletes the files that the run made.

## Where the backups are

The backup folder is a usual folder that contains one folder for each batch. You can
open it, look at the contents, copy it or delete it with a file manager. Nothing in
it is hidden.

- Default: a `Backups` folder in the local data folder of CtxDrop.
- To change it, use the `BackupDirectory` setting in `config.json`.
- Each batch is one folder. Its name has the date, the time and the action. It
  contains a `batch.json` journal, and the copies of original files are in `files`.

## Undo

```text
CtxDrop.exe undo            undo the most recent completed run
CtxDrop.exe undo <id>       undo one batch (`backups` lists the ids)
CtxDrop.exe backups         list the batches, newest first
CtxDrop.exe backups restore <id>
CtxDrop.exe backups delete <id>
```

In the app, the **Backups** button at the bottom of the menu opens the same list.
Select a batch. To undo the run, click **Restore**. To remove the batch, click
**Delete**. AI tools can use the same functions: `ctxdrop_list_backups`,
`ctxdrop_undo_backup` and `ctxdrop_delete_backup`.

Undo restores the copy of an original file only when nothing is at its path, or
when the file there is exactly as the run left it. If the file changed after the
run, undo changes nothing: it keeps your file, the backup and the output files,
and tells you where the backup is. The CLI returns `restore_blocked`, and so does
the MCP tool. To restore the original, move or rename your file and try again.
Backups made by older versions do not record what the run left, so undo keeps any
file that differs from the copy.

For each output, undo compares the content, not only the size and the time.

Retention does not delete a batch that kept a newer file. It stays until a restore
succeeds or you delete it. In the Avalonia preview, open the **Backups** tab and
select **Restore**.

Undo restores the copies of the original files. Then it deletes the files that the
run made, but only if those files did not change after the run. If you edited a file
after the run, undo does not delete it, and the undo report tells you. The same rule
applies in a folder that a run made (for example an extraction or a set of page
images). Undo deletes the files of the run one by one. It deletes the folder only
when none of your files are in it. If you added or changed files, the folder stays,
and the report tells you why.

## Retention

After each run, CtxDrop deletes old batches:

- It deletes batches that are older than `BackupRetentionDays` (default 30).
- If the backups are still larger than `BackupMaxSizeMb` (default 2048), it deletes
  the oldest batches until the backups are smaller than that size.

You can delete a batch by hand at any time to free the space. After that, you cannot undo its run.

## When a result fails its check

CtxDrop checks each output before it marks the job as done. The output must exist,
must not be empty, and must pass the check for its format. For example, CtxDrop must
be able to read a PDF as a PDF, open an archive, and find a stream in a media file.

- For a media file up to 256 MB, the decoder reads the full stream. A damaged
  stream fails the check.
- For a larger media file, CtxDrop does only the stream check.

When a result fails, CtxDrop **quarantines** it: it moves the result into the
`quarantine` folder of its batch and does not deliver it. The run report tells you
why. CtxDrop never changes your original file.
