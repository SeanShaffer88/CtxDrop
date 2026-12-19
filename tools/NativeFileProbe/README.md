# Native file-operation probe

Original MIT CtxDrop verification code. On Windows, explicitly run `dotnet run --project tools/NativeFileProbe -c Release -- <owned-work-directory>`. It creates one unique GUID fixture directory, recycles one fixture using forced recycle-only IFileOperation flags, retains the exact returned Recycle Bin shell item, restores that item through its canonical restore verb, and verifies its original filename/path/SHA-256. It never lists/clears the user's trash or reads/writes the host clipboard. Then it checks a native guarded move. Successful fixtures are removed; failures retain their known owned directory for recovery. Do not use this probe on user files.

## Cross-volume Move and Undo backups

On Windows, run:

    dotnet run --project tools/NativeFileProbe -c Release -- --cross-volume <owned-folder-on-a-second-fixed-drive>

The command requires the Windows temporary directory and the supplied existing work folder to have different native volume identities. It refuses linked parents, creates fresh GUID fixture directories, and accepts no existing files as inputs. On success it cleans up only those exact fixture directories. On failure it prints the paths and leaves the files for inspection.

It verifies native Move with a collision and a real cross-device rename, rolls back an injected pre-commit failure, and uses a new reverse Move to return the sample. It separately runs the Rename catalog action with an Undo backup on the second volume. Restore must keep a newer file, then restore the saved name and SHA-256 on retry once the occupied name is cleared. This mode does not touch or enumerate the Recycle Bin, does not launch the GUI, and does not test process termination, file system metadata or network drives.
