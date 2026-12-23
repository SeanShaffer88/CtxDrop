<div align="center">

# CtxDrop

<img src="../images/ctxdrop-banner.png" alt="CtxDrop" width="720">

[English](../../README.md) · [Español](README.es.md) · [Français](README.fr.md) · [Deutsch](README.de.md) · [Italiano](README.it.md) · [Português (Brasil)](README.pt-BR.md) · [Polski](README.pl.md) · [日本語](README.ja.md) · **简体中文**

</div>

**拖入文件。选择操作。完成工作。**

转换图片、处理 PDF 和媒体、整理文件、提取带引用的上下文。CtxDrop 适用于 Windows 11 x64。

> 本页为概览和快速入门，完整技术手册以英语为准。 本文档为机器翻译，尚待审校。应用正式支持的语言是英语；简体中文及其他八种界面翻译均为社区预览版，翻译准确性尚未审校。

## 下载

日常工作请使用最新稳定版。本指南介绍 1.11.0 版本。

[最新稳定版](https://github.com/SeanShaffer88/CtxDrop/releases/latest)

- [Windows MSI](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDrop-v1.11.0-x64-Setup.msi)
- [PortableApps](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDropPortable_1.11.0.paf.exe)
- [独立 ZIP](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDrop-1.11.0-win-x64.zip)
- [SHA-256 校验文件](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/SHA256SUMS)

**安全：** 仅从官方 GitHub 发布页面下载。将文件的 SHA-256 与同一版本发布的 SHA256SUMS 比较。Windows SmartScreen 可能对不熟悉的应用发出警告。请勿自动绕过警告；若无法核实来源或文件，请停止。哈希一致性验证文件完整性，而非独立验证发布者身份。

## 安装和入门

- MSI：为当前用户安装，并添加开始菜单和桌面快捷方式。从开始菜单打开 **CtxDrop (Installed)**。
- PortableApps：下载 PAF 并验证哈希。运行文件、选择目录，然后打开 `CtxDropPortable.exe`。设置、日志和已下载工具保存在 `Data` 中；移动时请移动整个目录。
- 独立 ZIP：解压后运行 `CtxDrop.exe`，包含 CLI 和 .NET 运行时。若要使用常规用户数据目录，请在首次启动前移除便携标记。
- 将文件拖到浮动方框中，选择适用的操作并检查结果保存位置。音视频操作需要 FFmpeg，部分文档操作需要 LibreOffice。可选下载是独立的。

## 迁移与数据保留

**[0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1) 版本：** 重命名后请勿使用 Undo 或 Restore。请在文件资源管理器中恢复文件名；若原名称已被占用，请保留两个文件。

**注意：** 旧版卸载程序可能会删除您自行添加到安装目录中的文件。[完整迁移步骤（英语）](../../README.md#move-from-the-older-exe-installer)。

从旧 EXE 安装程序迁移前，请备份项目、设置和自行添加的文件。若为 0.22.0，先覆盖安装 [0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1)；若为 0.23.0-beta.1，先覆盖安装 [0.23.0-beta.3](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.23.0-beta.3)。关闭 CtxDrop，在设置 > 应用 > 已安装的应用中卸载旧版本；询问是否删除数据时选择 **No**。再安装 MSI。确认备份前保留旧目录。MSI 卸载时保留数据；更新或卸载前请关闭 CtxDrop。

无提示安装和删除（先关闭 CtxDrop）：

```powershell
msiexec /i "CtxDrop-v<version>-x64-Setup.msi" /qn /norestart
msiexec /x "CtxDrop-v<version>-x64-Setup.msi" /qn /norestart
```

## 功能与限制

上下文菜单、文件转换、文件比较、报告、哈希、PDF 和媒体工具。普通 ZIP 的选择性提取受大小、路径和格式限制，且需要确认。仅支持桌面界面，不支持 CLI、MCP、自动链或监视工作流。新成员选择对话框使用英语。无 Linux/macOS 发布版本。

1.11.0 版本通过 Windows 11 原生安装、升级和删除测试、PortableApps 更新与迁移测试，以及已发布文件的哈希验证。不同实际显示器间的缩放切换与讲述人的语音仍需单独验证。

## 帮助和文档

- [完整指南（英语）](../../README.md#help-and-reference)
- [已知问题](../KNOWN_ISSUES.md)
- [故障排除](../TROUBLESHOOTING.md)
- [ZIP 选择](../ZIP-SELECTION.md)
- [CLI 与 MCP](../AI.md)
- [更新日志](../../CHANGELOG.md)
- [MIT 许可证](../../LICENSE)
- [0.22.1 警告](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1#before-you-use-undo-on-a-rename)

![CtxDrop — PDF](../images/menu-context-pdf.jpg)

<!-- Translation source: CtxDrop main 16dfa6a075abed6ccebacaab476c0408b6f18b43 and README pilot; machine translated, review pending. -->
