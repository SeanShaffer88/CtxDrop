# Backups and undo

Every run that creates files records a **batch** in the backup folder. A batch says
what the run read, what it made, and — for actions that hand a file to an outside
program — holds a copy of the original taken before the run started.

Built-in actions never change your original files. They only write new files, and
the new files appear only after the result has been checked. Undo for those runs
means removing the files the run made.

## Where the backups live

The backup folder is a plain folder of batch folders. You can open it, look inside,
copy it, or delete it with any file manager. Nothing about it is hidden.

- Default: a `Backups` folder inside CtxDrop's local data folder.
- Change it with the `BackupDirectory` setting in `config.json`.
- Each batch is one folder named by date, time, and action, with a `batch.json`
  journal inside and any original copies under `files`.

## Undo

```text
CtxDrop.exe undo            undo the most recent completed run
CtxDrop.exe undo <id>       undo one batch (ids are listed by `backups`)
CtxDrop.exe backups         list the batches, newest first
CtxDrop.exe backups restore <id>
CtxDrop.exe backups delete <id>
```

In the app, the **Backups** button at the bottom of the menu opens the same list.
Select a batch. Click **Restore** to undo the run. Click **Delete** to remove the
batch. AI tools can use the same functions: `ctxdrop_list_backups`,
`ctxdrop_undo_backup`, and `ctxdrop_delete_backup`.

Undo restores any backed-up originals, then removes the files the run made — but
only while those files are still exactly as the run left them. A file you edited
after the run is left in place, and the undo report says so. The same rule holds
inside a folder a run made (an extraction, a set of page images): undo removes
the run's own files one by one, and the folder itself only once nothing of yours
is in it — files you added or changed keep the folder, and the report says why.

## Retention

Old batches clean themselves up after each run:

- Batches older than `BackupRetentionDays` (default 30) are deleted.
- If the store still holds more than `BackupMaxSizeMb` (default 2048), the oldest
  batches are deleted until it fits.

You can delete a batch by hand at any time to free the space. After that, you cannot undo its run.

## When a result fails its check

Every output is proven before it counts as done: it must exist, not be empty, and
pass the check its format has (a PDF must read as a PDF, an archive must open, a
media file must have a stream). A media file up to 256 MB gets a full check: the
decoder reads the whole stream. A damaged stream fails the check. A larger media
file gets the stream check only. A result that fails is **quarantined** — moved into
its batch's `quarantine` folder instead of being delivered — and the run reports
why. Your original file is never touched either way.
