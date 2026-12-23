<div align="center">

# CtxDrop

<img src="../images/ctxdrop-banner.png" alt="CtxDrop" width="720">

[English](../../README.md) · [Español](README.es.md) · [Français](README.fr.md) · [Deutsch](README.de.md) · [Italiano](README.it.md) · **Português (Brasil)** · [Polski](README.pl.md) · [日本語](README.ja.md) · [简体中文](README.zh-Hans.md)

</div>

**Solte um arquivo. Escolha uma ação. Conclua o trabalho.**

Converta imagens, trabalhe com PDFs, processe mídia, organize arquivos e extraia contexto com citações. CtxDrop é destinado ao Windows 11 x64.

> Visão geral e primeiros passos; o manual técnico completo permanece em inglês. Este guia foi traduzido automaticamente e aguarda revisão. O inglês é o idioma compatível da aplicação; português do Brasil e outras oito traduções da interface são prévias da comunidade cuja precisão ainda não foi revisada.

## Baixar

Use a versão estável mais recente para tarefas diárias. Este guia descreve a versão 1.11.0.

[Última estável](https://github.com/SeanShaffer88/CtxDrop/releases/latest)

- [MSI Windows](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDrop-v1.11.0-x64-Setup.msi)
- [PortableApps](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDropPortable_1.11.0.paf.exe)
- [ZIP independente](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/CtxDrop-1.11.0-win-x64.zip)
- [Hashes SHA-256](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.11.0/SHA256SUMS)

**Segurança:** baixe apenas da publicação oficial no GitHub. Compare o SHA-256 do arquivo com SHA256SUMS da mesma versão. O Windows SmartScreen pode alertar sobre um aplicativo desconhecido. Não ignore avisos automaticamente; se não puder verificar a origem ou o arquivo, pare. Um hash correspondente confirma a integridade do arquivo, não autentica de forma independente o editor.

## Instalar e começar

- MSI: instalação para sua conta com atalhos no menu Iniciar e na Área de Trabalho. Abra **CtxDrop (Installed)** pelo menu Iniciar.
- PortableApps: baixe o PAF e verifique o hash. Execute-o, escolha uma pasta e abra `CtxDropPortable.exe`. Configurações, registros e ferramentas baixadas ficam em `Data`; mova a pasta completa.
- ZIP independente: extraia o arquivo e execute `CtxDrop.exe`. Inclui CLI e runtime do .NET. Remova o marcador portátil antes da primeira execução se preferir os dados da conta.
- Solte um arquivo na caixa flutuante, escolha uma ação e confira o destino. FFmpeg é necessário para áudio/vídeo, LibreOffice para algumas ações de documentos. Downloads opcionais são separados.

## Migração e preservação de dados

**Versão [0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1):** não use Undo ou Restore depois de renomear. Renomeie pelo Explorador de Arquivos; se o nome antigo estiver em uso, mantenha ambos os arquivos.

**Atenção:** os desinstaladores antigos podem excluir arquivos que você adicionou à pasta de instalação. [Etapas completas de migração (inglês)](../../README.md#move-from-the-older-exe-installer).

Antes de migrar do instalador EXE antigo, faça backup de projetos, configurações e arquivos adicionados. Se tiver 0.22.0, instale primeiro [0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1) por cima; se tiver 0.23.0-beta.1, instale primeiro [0.23.0-beta.3](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.23.0-beta.3). Feche o CtxDrop, desinstale a versão antiga em Configurações > Aplicativos > Aplicativos instalados e responda **Não** à remoção de dados. Instale então o MSI. Mantenha a pasta antiga até verificar os backups. O MSI preserva dados ao desinstalar; feche o CtxDrop antes de atualizar ou remover.

Instalação e remoção sem confirmação (feche CtxDrop antes):

```powershell
msiexec /i "CtxDrop-v<version>-x64-Setup.msi" /qn /norestart
msiexec /x "CtxDrop-v<version>-x64-Setup.msi" /qn /norestart
```

## Recursos e limites

Menus contextuais, conversões, comparação de arquivos, relatórios, hashes e ferramentas de PDF/mídia. A seleção individual dentro de ZIP comum tem limites de tamanho, caminhos e formato e exige confirmação; é apenas para a interface desktop, não CLI, MCP, cadeias ou monitoramento. A nova janela está em inglês. Não há versões publicadas para Linux/macOS.

A versão 1.11.0 passou nos testes nativos Windows 11 de instalação, atualização e remoção, atualização e mudança de pasta PortableApps, e verificação de hashes publicados. Transições entre telas físicas com escalas diferentes e a fala do Narrator ainda precisam de verificação separada.

## Ajuda e documentação

- [Guia completo (inglês)](../../README.md#help-and-reference)
- [Problemas conhecidos](../KNOWN_ISSUES.md)
- [Solução de problemas](../TROUBLESHOOTING.md)
- [Seleção ZIP](../ZIP-SELECTION.md)
- [CLI e MCP](../AI.md)
- [Histórico de alterações](../../CHANGELOG.md)
- [Licença MIT](../../LICENSE)
- [Aviso 0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1#before-you-use-undo-on-a-rename)

![CtxDrop — PDF](../images/menu-context-pdf.jpg)

<!-- Translation source: CtxDrop main 16dfa6a075abed6ccebacaab476c0408b6f18b43 and README pilot; machine translated, review pending. -->
