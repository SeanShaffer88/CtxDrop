# Backups and undo

Each run that creates files records a **batch** in the backup folder. A batch tells
which files the run read and which files it made. For actions that give a file to an
external program, the batch also holds a copy of the original file from before the run.

Built-in actions never change your original files. They only write new files, and
the new files show only after CtxDrop checks the result. For these runs, Undo
can remove the files that the run made.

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

Restore does not replace a file that appeared where a file was missing. If an
original file is present, Restore checks it before it replaces it. If the file
changed or another program has it open for writing, CtxDrop keeps it. If any
original cannot be restored, CtxDrop does not remove output files. It can have
restored earlier files in the same batch. The CLI and MCP return `restore_blocked`.
To recover one original without changing the current file, use **Save a copy**
for a one-file backup. For other batches, open the `files` folder.

On a local NTFS drive in Windows, CtxDrop removes only files and empty folders
that it can show the run made. It keeps files that changed and folders that you
added. Older output records do not have all the necessary file information.
CtxDrop leaves those outputs for you to review. It also leaves outputs on other
drives and in the Linux and macOS previews. The previews can restore a missing
original, but do not replace an existing one.

If a replacement cannot finish, CtxDrop can keep the file it moved aside in the
same folder, under a name that starts with `CtxDrop recovery`. Check the path in
the report and keep the file until you confirm you have the correct version.
Retention keeps batches with a recovery copy or a blocked Restore.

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
