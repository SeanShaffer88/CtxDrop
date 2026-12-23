<div align="center">

# CtxDrop

<img src="../images/ctxdrop-banner.png" alt="CtxDrop" width="720">

[English](../../README.md) · [Español](README.es.md) · [Français](README.fr.md) · [Deutsch](README.de.md) · **Italiano** · [Português (Brasil)](README.pt-BR.md) · [Polski](README.pl.md) · [日本語](README.ja.md) · [简体中文](README.zh-Hans.md)

</div>

**Trascina un file. Scegli un'azione. Completa il lavoro.**

Converti immagini, lavora con PDF, elabora media, organizza file ed estrai contesti con citazioni. CtxDrop è per Windows 11 x64.

> Panoramica e primi passi; il manuale tecnico completo rimane in inglese. Questa guida è tradotta automaticamente e in attesa di revisione. L’inglese è la lingua supportata dell’app; italiano e altre otto traduzioni dell’interfaccia sono anteprime della comunità, la cui accuratezza deve ancora essere verificata.

## Scarica

Usa l’ultima versione stabile per il lavoro quotidiano. Questa guida riguarda la versione 1.11.0.

[Ultima stabile](https://github.com/SeanShaffer88/CtxDrop/releases/latest)

- [MSI Windows](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDrop-v1.11.0-x64-Setup.msi)
- [PortableApps](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDropPortable_1.11.0.paf.exe)
- [ZIP autonomo](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDrop-1.11.0-win-x64.zip)
- [Hash SHA-256](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/SHA256SUMS)

**Sicurezza:** scarica solo dalla pubblicazione ufficiale di GitHub. Confronta lo SHA-256 del file con SHA256SUMS della stessa versione. Windows SmartScreen può segnalare un’applicazione sconosciuta. Non ignorare automaticamente gli avvisi; se non puoi verificare la fonte o il file, fermati. Un hash corrispondente verifica l’integrità del file, non autentica indipendentemente l’editore.

## Installa e inizia

- MSI: installazione per il tuo account con collegamenti in Start e sul Desktop. Apri **CtxDrop (Installed)** da Start.
- PortableApps: scarica il PAF e verifica l’hash. Eseguilo, scegli una cartella e apri `CtxDropPortable.exe`. Impostazioni, log e strumenti scaricati restano in `Data`; sposta l’intera cartella.
- ZIP autonomo: estrai l’archivio e avvia `CtxDrop.exe`. Include CLI e runtime .NET. Rimuovi il marcatore portatile prima del primo avvio se vuoi usare i dati dell’account.
- Trascina un file sulla casella flottante, scegli un’azione e controlla la destinazione. FFmpeg serve per audio/video, LibreOffice per alcune azioni sui documenti. I download opzionali sono separati.

## Migrazione e conservazione dei dati

**Versione [0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1):** non usare Undo o Restore dopo una rinomina. Rinonima il file tramite Esplora file; se il vecchio nome è in uso, conserva entrambi i file.

**Attenzione:** i vecchi programmi di disinstallazione possono rimuovere i file aggiunti personalmente alla cartella di installazione. [Procedura completa di migrazione (inglese)](../../README.md#move-from-the-older-exe-installer).

Prima di passare dal vecchio programma di installazione EXE, esegui il backup di progetti, impostazioni e file aggiunti. Se hai 0.22.0, installa prima [0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1) sopra di essa; se hai 0.23.0-beta.1, installa prima [0.23.0-beta.3](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.23.0-beta.3). Chiudi CtxDrop, disinstalla la vecchia versione in Impostazioni > App > App installate e rispondi **No** alla richiesta di cancellazione dati. Installa poi l’MSI. Conserva la vecchia cartella fino a verifica dei backup. L’MSI conserva i dati alla disinstallazione; chiudi CtxDrop prima di aggiornare o rimuovere.

Installazione e rimozione senza richieste (chiudi prima CtxDrop):

```powershell
msiexec /i "CtxDrop-v<version>-x64-Setup.msi" /qn /norestart
msiexec /x "CtxDrop-v<version>-x64-Setup.msi" /qn /norestart
```

## Funzioni e limiti

Menu contestuali, conversioni, confronto file, report, hash e strumenti per PDF/media. La selezione di singoli file in uno ZIP ordinario ha limiti di dimensioni, percorsi e formati e richiede conferma; è disponibile solo nell’interfaccia desktop, non via CLI, MCP, catene o monitoraggio. Il nuovo dialogo è in inglese. Non vengono prodotte versioni Linux o macOS.

La versione 1.11.0 ha superato test nativi Windows 11 di installazione, aggiornamento e rimozione, aggiornamento e spostamento PortableApps e verifica degli hash dei file pubblicati. Le transizioni tra schermi fisici con scale diverse e la voce di Narrator restano da verificare separatamente.

## Aiuto e documentazione

- [Guida completa (inglese)](../../README.md#help-and-reference)
- [Problemi noti](../KNOWN_ISSUES.md)
- [Risoluzione dei problemi](../TROUBLESHOOTING.md)
- [Selezione ZIP](../ZIP-SELECTION.md)
- [CLI e MCP](../AI.md)
- [Registro modifiche](../../CHANGELOG.md)
- [Licenza MIT](../../LICENSE)
- [Avviso 0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1#before-you-use-undo-on-a-rename)

![CtxDrop — PDF](../images/menu-context-pdf.jpg)

<!-- Translation source: CtxDrop main 16dfa6a075abed6ccebacaab476c0408b6f18b43 and README pilot; machine translated, review pending. -->
