<div align="center">

# CtxDrop

<img src="../images/ctxdrop-banner.png" alt="CtxDrop" width="720">

[English](../../README.md) · [Español](README.es.md) · [Français](README.fr.md) · [Deutsch](README.de.md) · [Italiano](README.it.md) · [Português (Brasil)](README.pt-BR.md) · **Polski** · [日本語](README.ja.md) · [简体中文](README.zh-Hans.md)

</div>

**Upuść plik. Wybierz akcję. Wykonaj zadanie.**

Konwertuj obrazy, pracuj z PDF, przetwarzaj multimedia, organizuj pliki i wyodrębniaj kontekst z cytowaniami. CtxDrop jest przeznaczony dla Windows 11 x64.

> Przegląd i pierwsze kroki; pełna instrukcja techniczna pozostaje po angielsku. Ten przewodnik jest tłumaczeniem maszynowym oczekującym na weryfikację. Obsługiwanym językiem aplikacji jest angielski; dziewięć innych tłumaczeń interfejsu pozostaje w wersji próbnej społeczności. Polski dotyczy wyłącznie dokumentacji, nie interfejsu aplikacji.

## Pobieranie

Do codziennej pracy wybierz najnowsze wydanie stabilne. Ten przewodnik opisuje wersję 1.11.0.

[Najnowsze stabilne](https://github.com/SeanShaffer88/CtxDrop/releases/latest)

- [Windows MSI](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDrop-v1.11.0-x64-Setup.msi)
- [PortableApps](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDropPortable_1.11.0.paf.exe)
- [Samodzielny ZIP](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDrop-1.11.0-win-x64.zip)
- [Sumy SHA-256](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/SHA256SUMS)

**Bezpieczeństwo:** pobieraj tylko z oficjalnego wydania GitHub. Porównaj SHA-256 pobranego pliku z SHA256SUMS tej samej wersji. Windows SmartScreen może ostrzec o nieznanej aplikacji. Nie omijaj automatycznie ostrzeżeń; przerwij, jeśli nie można zweryfikować źródła lub pliku. Zgodność sumy kontrolnej potwierdza integralność pliku, a nie niezależnie tożsamość wydawcy.

## Instalacja i pierwsze kroki

- MSI: instalacja dla konta użytkownika ze skrótami w menu Start i na pulpicie. W menu Start wybierz **CtxDrop (Installed)**.
- PortableApps: pobierz PAF i sprawdź sumę. Uruchom, wybierz katalog i otwórz `CtxDropPortable.exe`. Ustawienia, dziennik i pobrane narzędzia pozostają w `Data`; przenoś cały katalog.
- Samodzielny ZIP: rozpakuj i uruchom `CtxDrop.exe`. Zawiera CLI i środowisko .NET. Przed pierwszym uruchomieniem usuń znacznik portable tylko wtedy, gdy chcesz używać danych konta.
- Upuść plik na pływające pole, wybierz akcję i sprawdź ścieżkę wyniku. FFmpeg jest potrzebny do audio/wideo, a LibreOffice do niektórych działań z dokumentami. Opcjonalne pobieranie jest oddzielne.

## Migracja i zachowanie danych

**Wersja [0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1):** po zmianie nazwy nie używaj Undo ani Restore. Zmień nazwę w Eksploratorze plików; jeśli stara nazwa jest już używana, zachowaj oba pliki.

**Uwaga:** starsze programy dezinstalacyjne mogą usunąć pliki dodane przez użytkownika do folderu instalacji. [Pełne kroki migracji (angielski)](../../README.md#move-from-the-older-exe-installer).

Przed migracją ze starego instalatora EXE zrób kopię projektów, ustawień i dodanych plików. W przypadku 0.22.0 najpierw zainstaluj [0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1); przy 0.23.0-beta.1 najpierw [0.23.0-beta.3](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.23.0-beta.3). Zamknij CtxDrop, odinstaluj starą wersję w Ustawienia > Aplikacje > Zainstalowane aplikacje i wybierz **Nie** przy pytaniu o usunięcie danych. Następnie zainstaluj MSI. Zachowaj stary katalog do sprawdzenia kopii. MSI zachowuje dane przy odinstalowaniu; zamknij CtxDrop przed aktualizacją lub usunięciem.

Instalacja i usuwanie bez monitów (najpierw zamknij CtxDrop):

```powershell
msiexec /i "CtxDrop-v<version>-x64-Setup.msi" /qn /norestart
msiexec /x "CtxDrop-v<version>-x64-Setup.msi" /qn /norestart
```

## Funkcje i ograniczenia

Menu kontekstowe, konwersje, porównywanie plików, raporty, sumy kontrolne oraz narzędzia PDF/multimediów. Wybór pojedynczych plików z typowego ZIP ma ograniczenia rozmiaru, ścieżek i formatów, a także wymaga potwierdzenia. Działa tylko w interfejsie desktopowym, bez CLI, MCP, łańcuchów i monitorowania. Nowe okno dialogowe jest po angielsku. Nie są wydawane wersje Linux ani macOS.

Wersja 1.11.0 przeszła natywne testy instalacji, aktualizacji i usuwania w Windows 11, aktualizacji i przenoszenia PortableApps oraz weryfikację sum opublikowanych plików. Przejścia między fizycznymi ekranami o różnym skalowaniu i głos Narratora pozostają do osobnej weryfikacji.

## Pomoc i dokumentacja

- [Pełny przewodnik (angielski)](../../README.md#help-and-reference)
- [Znane problemy](../KNOWN_ISSUES.md)
- [Rozwiązywanie problemów](../TROUBLESHOOTING.md)
- [Wybór ZIP](../ZIP-SELECTION.md)
- [CLI i MCP](../AI.md)
- [Historia zmian](../../CHANGELOG.md)
- [Licencja MIT](../../LICENSE)
- [Ostrzeżenie 0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1#before-you-use-undo-on-a-rename)

![CtxDrop — PDF](../images/menu-context-pdf.jpg)

<!-- Translation source: CtxDrop main 16dfa6a075abed6ccebacaab476c0408b6f18b43 and README pilot; machine translated, review pending. -->
