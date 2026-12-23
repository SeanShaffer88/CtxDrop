<div align="center">

# CtxDrop

<img src="../images/ctxdrop-banner.png" alt="CtxDrop" width="720">

[English](../../README.md) · [Español](README.es.md) · [Français](README.fr.md) · [Deutsch](README.de.md) · [Italiano](README.it.md) · [Português (Brasil)](README.pt-BR.md) · [Polski](README.pl.md) · **日本語** · [简体中文](README.zh-Hans.md)

</div>

**ファイルをドロップ。操作を選択。作業を完了。**

画像の変換、PDF の処理、メディアの加工、ファイルの整理、引用付きコンテキストの抽出ができます。CtxDrop は Windows 11 x64 用です。

> 概要とクイックスタートです。詳細な技術ガイドは英語が正式版です。 この文書は機械翻訳によるもので、レビュー待ちです。アプリの正式サポート言語は英語です。日本語とその他 8 言語の UI 翻訳はコミュニティ向けプレビューであり、翻訳の正確性は未確認です。

## ダウンロード

日常の作業には最新の安定版をご使用ください。このガイドはバージョン 1.11.0 を対象にしています。

[最新安定版](https://github.com/SeanShaffer88/CtxDrop/releases/latest)

- [Windows MSI](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDrop-v1.11.0-x64-Setup.msi)
- [PortableApps](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDropPortable_1.11.0.paf.exe)
- [スタンドアロン ZIP](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDrop-1.11.0-win-x64.zip)
- [SHA-256 一覧](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/SHA256SUMS)

**安全性：** 公式 GitHub リリースからのみダウンロードしてください。ダウンロードしたファイルの SHA-256 を同じリリースの SHA256SUMS と比較します。Windows SmartScreen が未知のアプリについて警告する場合があります。警告を自動的に回避しないでください。配布元またはファイルを確認できない場合は中止してください。ハッシュの一致はファイルの整合性を確認するもので、発行者の身元を独立して認証するものではありません。

## インストールと使い方

- MSI：自分のアカウント向けにインストールし、スタートメニューとデスクトップにショートカットを追加します。スタートメニューの **CtxDrop (Installed)** を開きます。
- PortableApps：PAF をダウンロードし、ハッシュを確認してから実行します。フォルダーを選び、`CtxDropPortable.exe` を開きます。設定、ログ、ダウンロードしたツールは `Data` に保存されるため、フォルダー全体を移動してください。
- スタンドアロン ZIP：展開して `CtxDrop.exe` を実行します。CLI と .NET ランタイムを含みます。アカウントの通常のデータ領域を使用する場合は、初回起動前にポータブルマーカーを削除してください。
- フローティングボックスにファイルをドロップし、操作と出力先を確認します。音声/動画には FFmpeg、一部の文書操作には LibreOffice が必要です。任意の追加ダウンロードは別です。

## 移行とデータ保持

**バージョン [0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1)：** 名前を変更した後は Undo や Restore を使用しないでください。エクスプローラーで名前を戻し、以前の名前が使用中なら両方のファイルを保持してください。

**注意：** 古いアンインストーラーでは、ユーザーがインストール先のフォルダーに追加したファイルが削除される可能性があります。[移行手順の詳細（英語）](../../README.md#move-from-the-older-exe-installer)。

古い EXE インストーラーから移行する前に、プロジェクト、設定、追加したファイルをバックアップしてください。0.22.0 の場合は先に [0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1) を上書きインストール、0.23.0-beta.1 の場合は先に [0.23.0-beta.3](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.23.0-beta.3) を上書きインストールします。CtxDrop を終了し、設定 > アプリ > インストールされているアプリで旧版をアンインストールし、データの削除を尋ねられたら **No** を選択します。その後 MSI をインストールしてください。バックアップを確認するまで旧フォルダーを残してください。MSI はアンインストール時にデータを保持します。更新・削除前に CtxDrop を終了してください。

確認なしのインストールと削除（先に CtxDrop を終了）：

```powershell
msiexec /i "CtxDrop-v<version>-x64-Setup.msi" /qn /norestart
msiexec /x "CtxDrop-v<version>-x64-Setup.msi" /qn /norestart
```

## 機能と制限

コンテキストメニュー、変換、ファイル比較、レポート、ハッシュ、PDF・メディアのツールを提供します。通常の ZIP の個別ファイル選択には容量、パス、形式の制限があり、確認が必要です。デスクトップ UI 専用であり、CLI、MCP、チェーン、監視からは使用できません。新しい選択ダイアログは英語です。Linux/macOS 向けリリースはありません。

バージョン 1.11.0 は Windows 11 のネイティブインストール、更新、削除、PortableApps の更新と移動、公開ファイルのハッシュ検証を通過しました。物理ディスプレイ間の異なる拡大率への移行とナレーターの音声出力は別途確認が必要です。

## ヘルプと詳細ガイド

- [完全ガイド（英語）](../../README.md#help-and-reference)
- [既知の問題](../KNOWN_ISSUES.md)
- [トラブルシューティング](../TROUBLESHOOTING.md)
- [ZIP の選択](../ZIP-SELECTION.md)
- [CLI と MCP](../AI.md)
- [変更履歴](../../CHANGELOG.md)
- [MIT ライセンス](../../LICENSE)
- [0.22.1 の警告](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1#before-you-use-undo-on-a-rename)

![CtxDrop — PDF](../images/menu-context-pdf.jpg)

<!-- Translation source: CtxDrop main 16dfa6a075abed6ccebacaab476c0408b6f18b43 and README pilot; machine translated, review pending. -->
