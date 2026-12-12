# File Management

The native Windows menu has five icon-only footer buttons: Copy, Move, Rename, Properties and Delete. Tooltips and accessible names identify them. Keyboard hints are removed from the menu, running and result footers. Unavailable or busy controls are disabled.

Copy places the selected files on the Windows file clipboard. Copy Path remains a separate File action. Rename uses the existing reviewed job and backup pipeline. No clipboard access is used to discover a clicked file.

## Move Locations

Move offers available Desktop, Documents, Downloads, Pictures, Music and Videos locations through Windows known-folder APIs. Manage Locations can hide individual defaults and add or remove custom favorites. Removing a favorite never removes its folder. Choose Folder and Manage Locations remain available. Validated IDs, labels and absolute paths are saved in the normal or portable settings boundary, with at most 128 custom favorites.

The review shows the exact selected sources and destinations. The service preflights the whole plan, rejects aliases and existing destinations, and never overwrites. Windows renames and cleanup use verified file handles. Cross-volume work copies into an owned partial file, flushes and verifies its hash, commits the new destination, then removes the source. Partial failures report retained stage paths. Cancellation stops further work; a completed file stays completed. These actions do not recursively move directories.

## Properties and Delete

Properties pages through the selection and hashes only the current file. SHA-256, SHA-512, SHA-1, MD5 and CRC-32 share one bounded streaming pass. Page changes and closing cancel the work; observed source changes discard the result.

Delete requires an exact-file review with Cancel selected by default. It uses Windows Recycle Bin operations without a permanent-delete fallback or a staging rename that changes normal restore metadata. Shell recycling and restore are OS-managed path operations; they are not handle-atomic guarantees. An in-flight synchronous Shell call cannot be forcibly interrupted safely. Cancellation is checked at operation and callback boundaries.

The reusable `FileManagement` service and `IFileManagementPlatform` contract live in the canonical Runtime sources. Importing them starts no background work. The Windows UI owns confirmation, clipboard access, dialogs and scheduling. Repository MIT licensing applies; no third-party file-operation implementation is copied.
