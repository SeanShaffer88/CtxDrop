# Windows release packages

The supported release target is Windows 11 x64. Linux/macOS and Avalonia host source remain development-only; they are not release artifacts or completion gates.

`tools/package-desktop.ps1` publishes the native WinForms `CtxDrop.exe` and a separate `cli/ctxdrop-cli.exe` with the reusable Runtime. Keeping the CLI in a subfolder prevents the two mutually exclusive `CtxDrop` assembly identities from replacing one another. The destination must be new; the helper never recursively deletes a supplied destination.

```powershell
./tools/package-desktop.ps1 -Runtime win-x64 -Version 1.0.0 -Destination artifacts/review-windows -IncludeBackgroundRemoval
```

Each ZIP includes LICENSE, third-party notices, a source/version/RID manifest and a per-file SHA-256 inventory. `package-artifacts.json` records archive hashes. Dirty source is refused unless `-AllowDirty` explicitly marks a test artifact. Release preparation rejects dirty producer records.

The default `-StateMode Portable` adds markers to both the native root and CLI subfolder. They keep separate Data directories; configuration is not silently shared. Extract to a writable directory. `-StateMode User` omits these markers and uses the canonical per-user AppPaths. Self-contained .NET native extraction and external engine/OS behavior can still create host-managed state; zero host footprint is not claimed. Ordinary portable startup does not install shell integration.

BackgroundRemoval is a separate optional Windows archive, never a dependency of the main application. It uses an original bounded managed CPU evaluator for the documented U2netp-compatible ONNX profile. Models and FFmpeg are not bundled. The self-contained Windows archive includes the standard .NET runtime; framework-dependent builds and NuGet consumers require .NET 10. No ONNX Runtime, WinML or VC140 redistributable is shipped. An original tiny channel-average ONNX fixture checks the packed module's tensor contract; it does not establish segmentation quality.

`tools/package.ps1` produces the per-user WiX MSI, PortableApps installer and MCP bundle. Each payload is read back without installing it on the build host and checked for the same native executable, notices and requested version. Its `windows-artifacts.json` binds these proofs to source revision, version and archive hash. Release preparation requires these records and embedded desktop manifests, and reads version and notes from the exact committed revision.

Static read-back does not qualify installation or upgrades. The hosted Release workflow first stages all five Windows packages. Promotion requires successful qualification of those exact bytes, including uninstalling the staged MSI through Windows 11 Settings while preserving user data. A moved main revision or different hash requires a new stage and qualification; promotion does not rebuild packages.

Publication starts as a draft after every Windows gate passes. `tools/publish-release.ps1` checks the actual remote tag target and release metadata, downloads existing assets to compare hashes, and uploads only missing assets of a matching draft. It never overwrites assets, deletes a release or retags. An exact existing publication is a no-op; a differing or incomplete published release stops for review.
