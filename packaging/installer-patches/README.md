# Installer Build Patch

CtxDrop builds its installer stub from [CrimsonInstall 0.17.0](https://github.com/SeanShaffer88/CrimsonInstall/releases/tag/v0.17.0), commit
`4528d418700153e959eda10ba49123bf7f8187c5` (MIT; see [LICENSE-CrimsonInstall](LICENSE-CrimsonInstall)).
This version uses the installed file list during removal instead of sweeping the app folder.
The checked-in manifest binds every copied original input; text inputs use UTF-8
without BOM and LF line endings. Additional files in an input checkout are not copied.

The original dot-separated version comparator considers `0.23.0-beta.1` newer
than `0.23.0`. The small source patch first uses standard-library
[SemVer 2.0.0 precedence](https://semver.org/spec/v2.0.0.html) when both inputs are
valid semantic versions. It retains the upstream comparator for historical
non-SemVer versions. Full version strings remain unchanged in the installer,
installed record, UI and artifact names. No force-install bypass is added.

The resource-build patch explicitly selects the verified GNU preprocessor and
fails on resource generation errors rather than quietly producing an installer
without its icon, manifest or version resources. The original Rust additions and
tests here are MIT under CtxDrop's root license. No extra Rust dependency is added.

The packaged uninstaller defaults to **No** when it asks whether to remove
settings and downloads. Enter with no other input keeps the data. Choosing
**Yes** still removes the app data. The patch does not change any other prompt
or the quiet uninstall default. The exact patched installer entry point is
checked before the tool can build and is bound to its provenance receipt.

Provision the pinned portable GNU tools, then use the shared builder from a
verified original source checkout and explicit Rust toolchain:

```powershell
$gnu = ./tools/provision-installer-toolchain.ps1 `
  -Destination ./artifacts/installer-toolchain `
  -SevenZip '<explicit trusted 7z.exe>'
./tools/build-installer-tool.ps1 `
  -SourceDirectory ./_crimsoninstall `
  -Destination ./artifacts/installer-tool `
  -RustBinDirectory '<Rust 1.99.1 bin directory>' `
  -GnuBinDirectory $gnu
```

The destination must be new. The builder copies and verifies original inputs,
applies the hash-bound patch, runs the comparison, upgrade-guard and upstream uninstall ownership
tests and the upstream install-scope tests. It builds the x64 GNU executable and checks direct and delay imports and required
resource types, and records compiler, source, patch and output hashes in
`bin/ctxdrop-installer-tool.json`. Environment overrides apply only to child build
operations and are restored afterward. It does not install software, change a
toolchain default, run a host installer or modify the supplied source checkout.

The provisioner verifies official w64devkit 2.12.0's archive size and SHA-256
before inspecting or extracting it. `-ArchivePath` accepts the same original
archive offline; the self-extracting executable is never run. Listing, paths,
links, entry count, expanded size, command output and deadlines are bounded.
The pinned archive has exactly one harmless case-colliding pair of empty NSIS
directories, `share/nsis/Bin` and `share/nsis/bin`. Only that pair, with its exact
empty-directory metadata and verified archive hash, can coalesce. Every other
duplicate remains an error. The provenance receipt records the exception.

This GCC distribution combines exception symbols in its real static `libgcc.a`.
When `gcc` reports no separate `libgcc_eh.a`, the builder copies that real archive
unchanged into its own staging directory under the expected name. It verifies
the unwind symbols, byte identity and size and records the exact source hash.
Only a scoped, encoded native-library search argument is added; no installed SDK
is changed and no runtime DLL is supplied. The test suite executes a real caught
panic as well as the upgrade guard. See [GCC GPLv3](LICENSE-GCC-GPLv3), its
[Runtime Library Exception 3.1](LICENSE-GCC-Runtime-Exception), and the distinct
[MinGW-w64 runtime notices](LICENSE-MinGW-w64-runtime). GCC texts are preserved
from the GCC 16.2.0 release; the concatenated MinGW notices come from the pinned
w64devkit archive. Complete notices also ship in the application notice file.

The test fixture disables shortcuts, autostart, associations and post-install
programs, injects an in-memory registry, and writes only its explicitly selected
private test directory. It checks beta-to-beta, beta-to-RC and RC-to-stable upgrade
ordering, downgrade rejection, cancellation before extraction and insufficient
space before extraction. These tests do not qualify host installation, mid-write
recovery, registry integration, upgrade UI or the packaged CtxDrop lifecycle.

`tools/package.ps1` checks the matching receipt before executing the packer;
`tools/prepare-release.ps1` requires that provenance for Setup. Both CI and the
explicit release workflow invoke this same builder. Tag creation alone does not
start a second release producer. Release asset byte matching remains strict.

The GNU toolchain is build-time only. The built stub must import only permitted
Windows OS DLLs/API sets. Private VC140 CRT, GCC/pthread sidecars, ONNX Runtime and
WinML are rejected. Static inspection is not a general Windows loader simulation;
the owned command-line smoke test separately proves loading on the tested host.

## PortableApps Version Ordering

The PAF display version and filename retain the full stable/beta/RC version.
The four-part numeric PackageVersion reserves the last component as follows:

| Channel | Fourth Component |
| --- | --- |
| Bare beta | 0 |
| beta.N | N, 1–32767 |
| Bare rc | 32768 |
| rc.N | 32768 + N, 1–32766 |
| Stable | 65535 |

The three core numbers must each be within 0–65535. Leading zeroes, explicit
prerelease ordinal zero, alpha, other channels and build metadata are refused.
Thus `0.23.0-beta.1` displays unchanged but orders as `0.23.0.1`; its later stable
release orders as `0.23.0.65535`. Older-core legacy packages ending in `.0` remain
older. Already published packages are not rewritten. This mapping is a format
contract, not proof of an actual PortableApps upgrade lifecycle.

Run `./scripts/Test-PackageVersions.ps1` for the pure mapping/refusal/ordering and
display/filename checks. The real PAF producer retains pinned upstream tool hashes,
release preflight and compiled-package readback verification.
