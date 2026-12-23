<div align="center">

# CtxDrop

<img src="../images/ctxdrop-banner.png" alt="CtxDrop" width="720">

[English](../../README.md) · **Español** · [Français](README.fr.md) · [Deutsch](README.de.md) · [Italiano](README.it.md) · [Português (Brasil)](README.pt-BR.md) · [Polski](README.pl.md) · [日本語](README.ja.md) · [简体中文](README.zh-Hans.md)

</div>

**Suelta un archivo. Elige una acción. Ponte a trabajar.**

Convierte imágenes, trabaja con PDF, procesa audio y vídeo, organiza archivos y extrae contexto con citas. CtxDrop es para Windows 11 x64.

> Resumen y primeros pasos; la guía técnica completa está en inglés. Esta guía es una traducción automática pendiente de revisión. El idioma compatible de la aplicación es el inglés; el español y otras ocho traducciones de interfaz son versiones comunitarias preliminares. No se ha verificado su precisión lingüística.

## Descargar

Usa la última versión estable para el trabajo cotidiano. Esta guía se basa en la versión 1.11.0.

[Última estable](https://github.com/SeanShaffer88/CtxDrop/releases/latest)

- [MSI de Windows](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDrop-v1.11.0-x64-Setup.msi)
- [PortableApps](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDropPortable_1.11.0.paf.exe)
- [ZIP independiente](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDrop-1.11.0-win-x64.zip)
- [Suma SHA-256](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/SHA256SUMS)

**Seguridad:** descarga solo desde la publicación oficial de GitHub. Compara el SHA-256 del archivo con SHA256SUMS de esa misma versión. Windows SmartScreen puede advertir sobre una aplicación desconocida. No omitas automáticamente la advertencia; si no puedes verificar el origen o el archivo, detente. Una coincidencia de hash verifica la integridad del archivo, no autentica de forma independiente al editor.

## Instalar y empezar

- MSI: instala para tu cuenta, con accesos directos en Inicio y Escritorio. Abre **CtxDrop (Installed)** desde Inicio.
- PortableApps: descarga el archivo PAF y verifica su hash. Ejecútalo, elige una carpeta y abre `CtxDropPortable.exe`. Los ajustes, el registro y las herramientas descargadas permanecen en `Data`; mueve la carpeta completa.
- ZIP independiente: extrae el archivo y ejecuta `CtxDrop.exe`. Incluye la CLI y el entorno .NET. Conserva el marcador portátil o quítalo antes del primer inicio para usar los datos de tu cuenta.
- Suelta un archivo en el cuadro flotante. Elige una acción compatible y revisa dónde se guardará el resultado. FFmpeg se necesita para vídeo/audio; algunas acciones de documentos necesitan LibreOffice. Las descargas opcionales son independientes.

## Migración y conservación de datos

**Versión [0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1):** no uses Undo ni Restore después de renombrar un archivo; usa el Explorador de archivos y conserva ambos archivos si el nombre anterior ya existe.

**Advertencia:** los desinstaladores antiguos pueden eliminar archivos que tú hayas añadido a la carpeta de instalación. [Pasos completos de migración (inglés)](../../README.md#move-from-the-older-exe-installer).

Antes de migrar desde el instalador EXE antiguo, guarda copias de tus proyectos, ajustes y cualquier archivo que hayas agregado. Si tienes 0.22.0, instala primero [0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1) sobre ella; si tienes 0.23.0-beta.1, instala primero [0.23.0-beta.3](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.23.0-beta.3). Cierra CtxDrop, desinstala la versión antigua en Configuración > Aplicaciones > Aplicaciones instaladas y responde **No** si se pregunta si quieres borrar los datos. Luego instala el MSI. Conserva la carpeta anterior hasta comprobar tus copias. El MSI conserva los datos al desinstalar; cierra CtxDrop antes de actualizar o quitarlo.

Instalación y eliminación sin preguntas (cierra CtxDrop primero):

```powershell
msiexec /i "CtxDrop-v<version>-x64-Setup.msi" /qn /norestart
msiexec /x "CtxDrop-v<version>-x64-Setup.msi" /qn /norestart
```

## Funciones y límites

Menús contextuales, conversiones, comparación de archivos, informes, hashes y herramientas PDF/multimedia. La selección de archivos dentro de un ZIP ordinario tiene límites de tamaño/rutas/formatos y exige una confirmación; solo se ejecuta en la interfaz de escritorio, no en CLI, MCP, cadenas ni vigilancia. El diálogo nuevo está en inglés. CtxDrop no admite Linux/macOS como plataformas de publicación.

La versión 1.11.0 superó pruebas nativas de instalación, actualización y eliminación en Windows 11, actualización y traslado de PortableApps, y verificación de hashes publicados. La transición entre pantallas físicas con distinta escala y la voz de Narrator siguen sin verificarse por separado.

## Ayuda y documentación

- [Guía completa (inglés)](../../README.md#help-and-reference)
- [Problemas conocidos](../KNOWN_ISSUES.md)
- [Solución de problemas](../TROUBLESHOOTING.md)
- [Selección ZIP](../ZIP-SELECTION.md)
- [CLI y MCP](../AI.md)
- [Historial de cambios](../../CHANGELOG.md)
- [Licencia MIT](../../LICENSE)
- [Advertencia 0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1#before-you-use-undo-on-a-rename)

![CtxDrop — PDF](../images/menu-context-pdf.jpg)

<!-- Translation source: CtxDrop main 16dfa6a075abed6ccebacaab476c0408b6f18b43 and README pilot; machine translated, review pending. -->
