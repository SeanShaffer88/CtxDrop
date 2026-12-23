<div align="center">

# CtxDrop

<img src="../images/ctxdrop-banner.png" alt="CtxDrop" width="720">

[English](../../README.md) · [Español](README.es.md) · **Français** · [Deutsch](README.de.md) · [Italiano](README.it.md) · [Português (Brasil)](README.pt-BR.md) · [Polski](README.pl.md) · [日本語](README.ja.md) · [简体中文](README.zh-Hans.md)

</div>

**Déposez un fichier. Choisissez une action. Passez à l’essentiel.**

Convertissez des images, travaillez avec des PDF, traitez des médias, organisez vos fichiers et extrayez du contexte avec des citations. CtxDrop est destiné à Windows 11 x64.

> Présentation et prise en main ; le manuel technique complet reste en anglais. Cette documentation est une traduction automatique en attente de révision. L’anglais est la langue prise en charge par l’application ; le français et huit autres traductions de l’interface sont des aperçus communautaires dont l’exactitude reste à vérifier.

## Télécharger

Utilisez la dernière version stable pour les tâches quotidiennes. Ce guide décrit la version 1.11.0.

[Dernière stable](https://github.com/SeanShaffer88/CtxDrop/releases/latest)

- [MSI Windows](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDrop-v1.11.0-x64-Setup.msi)
- [PortableApps](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDropPortable_1.11.0.paf.exe)
- [ZIP autonome](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDrop-1.11.0-win-x64.zip)
- [Sommes SHA-256](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/SHA256SUMS)

**Sécurité :** téléchargez uniquement depuis la publication officielle GitHub. Comparez le SHA-256 du fichier à celui de SHA256SUMS pour cette version. Windows SmartScreen peut avertir au sujet d’une application inconnue. Ne contournez pas automatiquement cet avertissement ; si la source ou le fichier ne peut être vérifié, arrêtez-vous. Un hash identique vérifie l’intégrité du fichier, pas l’identité indépendante de l’éditeur.

## Installer et commencer

- MSI : installation pour votre compte avec des raccourcis dans Démarrer et sur le Bureau. Ouvrez **CtxDrop (Installed)** depuis Démarrer.
- PortableApps : téléchargez le PAF et vérifiez son hash. Exécutez-le, choisissez un dossier et ouvrez `CtxDropPortable.exe`. Les réglages, journaux et outils téléchargés restent dans `Data` ; déplacez le dossier entier.
- ZIP autonome : extrayez l’archive et lancez `CtxDrop.exe`. L’interface en ligne de commande et le runtime .NET sont inclus. Pour utiliser les données de votre compte, retirez le marqueur portable avant le premier lancement.
- Déposez un fichier sur la cible flottante, choisissez une action et vérifiez la destination. FFmpeg est nécessaire pour audio/vidéo, LibreOffice pour certaines actions documentaires. Les téléchargements optionnels sont distincts.

## Migration et conservation des données

**Version [0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1) :** n’utilisez pas Undo ou Restore après un renommage. Renommez le fichier dans l’Explorateur, en conservant les deux fichiers si l’ancien nom est déjà utilisé.

**Attention :** les anciens programmes de désinstallation peuvent supprimer des fichiers que vous avez ajoutés au dossier d’installation. [Étapes de migration complètes (anglais)](../../README.md#move-from-the-older-exe-installer).

Avant de quitter l’ancien installateur EXE, sauvegardez vos projets, réglages et fichiers ajoutés. Pour 0.22.0, installez d’abord [0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1) par-dessus ; pour 0.23.0-beta.1, installez d’abord [0.23.0-beta.3](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.23.0-beta.3). Fermez CtxDrop, désinstallez l’ancienne version dans Paramètres > Applications > Applications installées, et répondez **Non** à la suppression des données. Installez ensuite le MSI. Gardez l’ancien dossier jusqu’à vérification des sauvegardes. Le MSI conserve les données en cas de désinstallation ; fermez CtxDrop avant une mise à jour ou une suppression.

Installation et suppression sans invite (fermez CtxDrop d’abord) :

```powershell
msiexec /i "CtxDrop-v<version>-x64-Setup.msi" /qn /norestart
msiexec /x "CtxDrop-v<version>-x64-Setup.msi" /qn /norestart
```

## Fonctions et limites

Menus contextuels, conversions, comparaison, rapports, hachages et outils PDF/médias. La sélection de fichiers dans un ZIP ordinaire est limitée en taille, chemins et formats, avec confirmation ; elle ne fonctionne que dans l’interface de bureau, pas par CLI, MCP, chaînes ou surveillance. Le nouveau dialogue est en anglais. Aucune version Linux ou macOS n’est publiée.

La version 1.11.0 a passé les tests natifs d’installation, mise à jour et suppression Windows 11, de mise à jour et déplacement PortableApps et la vérification des fichiers publiés. Les transitions entre écrans physiques avec différentes échelles et la voix de Narrator restent à vérifier séparément.

## Aide et documentation

- [Guide complet (anglais)](../../README.md#help-and-reference)
- [Problèmes connus](../KNOWN_ISSUES.md)
- [Dépannage](../TROUBLESHOOTING.md)
- [Sélection ZIP](../ZIP-SELECTION.md)
- [CLI et MCP](../AI.md)
- [Historique](../../CHANGELOG.md)
- [Licence MIT](../../LICENSE)
- [Avertissement 0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1#before-you-use-undo-on-a-rename)

![CtxDrop — PDF](../images/menu-context-pdf.jpg)

<!-- Translation source: CtxDrop main 16dfa6a075abed6ccebacaab476c0408b6f18b43 and README pilot; machine translated, review pending. -->
