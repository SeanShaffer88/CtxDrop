# Changelog

All notable changes to CtxDrop. Versions follow [Semantic Versioning](https://semver.org).
The release workflow copies the section matching the tag into the GitHub release notes.

## [Unreleased]

## [0.1.0] - 2026-12-04

First release.

- Drop files or folders on `CtxDrop.exe`, a shortcut, or **Send To** to get a menu of actions for that file type.
- Floating always-on-top drop target when started without files: drag to move, lock/unlock, position remembered, right-click for Exit and setup shortcuts.
- Video: GIF (palette-optimized), MP4, WebM, compress, remux, extract audio, mute, trim, frames.
- Images: convert (PNG/JPG/WebP/ICO), resize, compress, lossless metadata stripping, rotate/flip, thumbnails; animated GIF to MP4.
- Audio: convert, loudness normalization, trim.
- Files: SHA-256, zip, extract zip, copy path, show in Explorer; user-defined commands in `config.json`.
- Never overwrites files; failed or canceled jobs leave nothing behind.
