# Changelog

All notable changes to CtxDrop. Versions follow [Semantic Versioning](https://semver.org).
The release workflow copies the section matching the tag into the GitHub release notes.

## [Unreleased]

## [0.2.0] - 2026-12-04

- **Installer**: `CtxDrop-v<version>-x64-Setup.exe`, built with CrimsonInstall. Per-user install with shortcuts and an uninstaller. It asks for your language and applies it to CtxDrop, and offers to download FFmpeg only when it isn't already installed (CtxDrop's own tools folder, WinGet, Chocolatey, Scoop or PATH). The release workflow builds it alongside the archives.
- **10 languages**: English, Spanish, French, German, Italian, Portuguese (Brazil), Russian, Japanese, Korean and Simplified Chinese. CtxDrop follows Windows by default; pick another from the drop target's right-click menu → Language, or with `CtxDrop.exe language <code>`.
- **AI tools**: `CtxDrop.exe mcp` is an MCP server (list actions, detect files, run an action, FFmpeg status/install) for Claude Code, Claude Desktop, Codex, Cursor and others. A command line with `--json` output and stable exit codes (`actions`, `detect`, `run`, `ffmpeg`, `language`, `guide`) covers agents that run commands. The right-click menu → AI tools copies the setup snippets. See [docs/AI.md](docs/AI.md).
- One-click **Download FFmpeg** when an action needs it (or from the drop target's right-click menu). Fetches the FFmpeg 9.1 essentials build from Gyan's GitHub releases, verifies its SHA-256 and size, and keeps only `ffmpeg.exe` in `%LocalAppData%\CtxDrop\tools`. Shows progress and can be canceled.

## [0.1.0] - 2026-12-04

First release.

- Drop files or folders on `CtxDrop.exe`, a shortcut, or **Send To** to get a menu of actions for that file type.
- Floating always-on-top drop target when started without files: drag to move, lock/unlock, position remembered, right-click for Exit and setup shortcuts.
- Video: GIF (palette-optimized), MP4, WebM, compress, remux, extract audio, mute, trim, frames.
- Images: convert (PNG/JPG/WebP/ICO), resize, compress, lossless metadata stripping, rotate/flip, thumbnails; animated GIF to MP4.
- Audio: convert, loudness normalization, trim.
- Files: SHA-256, zip, extract zip, copy path, show in Explorer; user-defined commands in `config.json`.
- Never overwrites files; failed or canceled jobs leave nothing behind.
