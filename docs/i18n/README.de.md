<div align="center">

# CtxDrop

<img src="../images/ctxdrop-banner.png" alt="CtxDrop" width="720">

[English](../../README.md) · [Español](README.es.md) · [Français](README.fr.md) · **Deutsch** · [Italiano](README.it.md) · [Português (Brasil)](README.pt-BR.md) · [Polski](README.pl.md) · [日本語](README.ja.md) · [简体中文](README.zh-Hans.md)

</div>

**Datei ablegen. Aktion wählen. Arbeit erledigen.**

Bilder konvertieren, PDFs bearbeiten, Medien verarbeiten, Dateien organisieren und Kontext mit Quellenangaben extrahieren. CtxDrop ist für Windows 11 x64.

> Überblick und Einstieg; die vollständige technische Anleitung bleibt auf Englisch. Diese Dokumentation ist maschinell übersetzt und noch nicht geprüft. Englisch ist die unterstützte Anwendungssprache; Deutsch und acht weitere Oberflächenübersetzungen sind Community-Vorschauen. Ihre sprachliche Richtigkeit ist noch nicht geprüft.

## Download

Nutzen Sie für die tägliche Arbeit die neueste stabile Version. Diese Anleitung bezieht sich auf Version 1.11.0.

[Neueste stabile Version](https://github.com/SeanShaffer88/CtxDrop/releases/latest)

- [Windows-MSI](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDrop-v1.11.0-x64-Setup.msi)
- [PortableApps](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDropPortable_1.11.0.paf.exe)
- [Eigenständiges ZIP](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDrop-1.11.0-win-x64.zip)
- [SHA-256-Prüfsummen](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/SHA256SUMS)

**Sicherheit:** Laden Sie nur von der offiziellen GitHub-Veröffentlichung herunter. Vergleichen Sie den SHA-256-Wert der Datei mit SHA256SUMS derselben Version. Windows SmartScreen kann vor einer unbekannten Anwendung warnen. Umgehen Sie Warnungen nicht automatisch; wenn Herkunft oder Datei nicht überprüfbar sind, brechen Sie ab. Eine Übereinstimmung bestätigt die Dateiintegrität, nicht unabhängig die Identität des Herausgebers.

## Installation und Einstieg

- MSI: Installation für Ihr Benutzerkonto mit Start- und Desktop-Verknüpfungen. Öffnen Sie **CtxDrop (Installed)** im Startmenü.
- PortableApps: PAF herunterladen und Hash prüfen. Starten, Ordner wählen und `CtxDropPortable.exe` öffnen. Einstellungen, Protokoll und heruntergeladene Tools bleiben in `Data`; verschieben Sie den gesamten Ordner.
- Eigenständiges ZIP: Archiv entpacken, `CtxDrop.exe` starten. CLI und .NET-Laufzeit sind enthalten. Entfernen Sie den Portable-Marker nur vor dem ersten Start, wenn Benutzerdaten statt portabler Daten gewünscht sind.
- Datei auf das schwebende Zielfeld ziehen, Aktion wählen und Ausgabeort prüfen. FFmpeg wird für Video/Audio benötigt, LibreOffice für einige Dokumentaktionen. Optionale Downloads sind separat.

## Migration und Datenerhalt

**Version [0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1):** Verwenden Sie nach einer Umbenennung weder Undo noch Restore. Benennen Sie im Explorer zurück; falls der alte Name bereits existiert, behalten Sie beide Dateien.

**Achtung:** Ältere Deinstallationsprogramme können Dateien entfernen, die Sie selbst zum Installationsordner hinzugefügt haben. [Vollständige Migrationsschritte (Englisch)](../../README.md#move-from-the-older-exe-installer).

Vor dem Wechsel vom alten EXE-Installer sichern Sie Projekte, Einstellungen und zusätzlich abgelegte Dateien. Bei 0.22.0 zunächst [0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1) darüber installieren; bei 0.23.0-beta.1 zunächst [0.23.0-beta.3](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.23.0-beta.3). CtxDrop schließen, alte Version unter Einstellungen > Apps > Installierte Apps deinstallieren und bei der Frage nach Datenlöschung **Nein** wählen. Anschließend MSI installieren. Alten Ordner erst nach Prüfung der Sicherungen beurteilen. Der MSI erhält Daten bei der Deinstallation; schließen Sie CtxDrop vor Update oder Entfernung.

Installation und Deinstallation ohne Rückfragen (CtxDrop vorher schließen):

```powershell
msiexec /i "CtxDrop-v<version>-x64-Setup.msi" /qn /norestart
msiexec /x "CtxDrop-v<version>-x64-Setup.msi" /qn /norestart
```

## Funktionen und Grenzen

Kontextmenüs, Konvertierung, Dateivergleich, Berichte, Hashes, PDF- und Medientools. Die Auswahl einzelner Dateien aus gewöhnlichen ZIP-Archiven unterliegt Größen-, Pfad- und Formatgrenzen und erfordert Bestätigung. Sie steht nur in der Desktop-Oberfläche zur Verfügung, nicht über CLI, MCP, Ketten oder Überwachung. Der neue Dialog ist englisch. Linux- und macOS-Versionen werden nicht veröffentlicht.

Version 1.11.0 bestand native Windows-11-Tests für Installation, Update und Entfernung, PortableApps-Update und Umzug sowie die Hashprüfung veröffentlichter Dateien. Übergänge zwischen physischen Bildschirmen mit unterschiedlichen Skalierungen und die Sprachausgabe des Narrators bleiben separat ungeprüft.

## Hilfe und Dokumentation

- [Vollständige Anleitung (Englisch)](../../README.md#help-and-reference)
- [Bekannte Probleme](../KNOWN_ISSUES.md)
- [Fehlerbehebung](../TROUBLESHOOTING.md)
- [ZIP-Auswahl](../ZIP-SELECTION.md)
- [CLI und MCP](../AI.md)
- [Änderungsverlauf](../../CHANGELOG.md)
- [MIT-Lizenz](../../LICENSE)
- [Warnung 0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1#before-you-use-undo-on-a-rename)

![CtxDrop — PDF](../images/menu-context-pdf.jpg)

<!-- Translation source: CtxDrop main 16dfa6a075abed6ccebacaab476c0408b6f18b43 and README pilot; machine translated, review pending. -->
