# CtxDrop 0.22.1 stable Setup qualification

Base: v0.22.0 at 28d360f265c52f018b7ae2f5053539ec26dea2d3. The application source, tests, original installer manifest, icon, PortableApps templates/launcher and embedded help file did not change. The executable has new version metadata; it is not byte-identical to 0.22.0. Setup, PortableApps and MCP must all contain the same exact x64 app executable. Only Setup includes the notices for its updated installer shell.

The old Setup's uninstaller can remove files that it did not install. The new package uses the receipt-based CrimsonInstall 0.16.1 build and makes **No** the default for removal of app data. The build uses the same pinned patches, source checks, toolchain and packaging checks as the beta safety fix. The portable version numbering and app icon stay on the stable line's existing rules. There is no native desktop ZIP or beta module in this backport.

## Stage, never publish

Run the existing Release workflow on release/0.22.1 with the exact version 0.22.1. The branch workflow uses read permissions. It has no tag listener or publication job. It requires a first-attempt dispatch, the exact checked-out official branch SHA, and a diff confined to the installer/package backport. The legacy producer is read back, and the handoff includes three packages, SHA256SUMS, reviewed notes and a stage receipt. Capture the artifact ID and archive digest from the successful run; reject foreign runs, revisions, IDs, hash changes, missing or extra files. The separate evidence artifact records the installer tool receipt and the actual candidate's registered quiet, untouched Enter and explicit Yes test. No old uninstaller runs.

## Remaining Windows 11 gate

Use a disposable Windows 11 guest without host shares. Verify the staged Setup hash and the old 0.22.0 Setup hash from the producer/test evidence. Install the old release, then add sentinels at the installation root, a nested folder, Local AppData and Roaming AppData. Set known preferences and record the hashes. Upgrade with the exact staged 0.22.1 Setup, with optional downloads off, and verify the installed version, per-user entry and app hash. Do not invoke the old uninstaller.

In Settings > Apps > Installed apps, select CtxDrop > Uninstall. The data prompt must start with **No** focused and selected. Press Enter without arrow keys or clicks. Confirm the installed entry, executable, uninstall receipt and owned files are gone, and that all marker files and the preferences have the same hashes. Optional second isolated case: choose **Yes** and confirm only the app data is removed, not the unrelated install-directory files.

Hosted registered-command tests do not qualify the Windows 11 Settings shell. The hardening publisher is copied for offline verification only; this branch never calls it outside the mock. The current main workflow must not accept a three-package stable stage. Any separately approved promotion needs a stable-specific trusted receiver, both exact digests, the Settings attestation, and verification that the stable branch still points to the staged SHA. No rebuild, new tag, published release or changes to older assets are part of this qualification.
