# Changelog

Todas as mudanças relevantes deste repositório serão documentadas neste arquivo.

O formato segue [Keep a Changelog](https://keepachangelog.com/pt-BR/1.1.0/) e este projeto adota [Semantic Versioning](https://semver.org/lang/pt-BR/).

## [Unreleased]

## [0.2.0] - 2026-12-28

### Changed
- Evolução da interface nativa Windows para **WinUI 3 (.NET 8 + Windows App SDK 1.7)** com titlebar nativa customizada (`ExtendsContentIntoTitleBar`), material **Mica** (com fallback Windows 10), temas Claro/Escuro com alternância em Configurações, contraste automático do ícone na barra de tarefas do Windows, renderização Markdown em `RichTextBlock` e solução `AukaiWindows.sln` (`AukaiCore`, `AukaiApp`, `AukaiCore.Tests`) usando `System.Text.Json`.

### Added
- Manifesto MSIX `src/AukaiApp/Package.appxmanifest` pronto para distribuição na Microsoft Store (`runFullTrust`, Windows 10 1809+ e Windows 11) mantendo modo local *unpackaged* para desenvolvimento (`build-windows-app.ps1` com flag opcional `-Msix`).
- Especificação comportamental `docs/specs/windows-interface.md` e plano de engenharia `docs/plans/windows-interface.md` cobrindo os 12 cenários BDD da jornada Windows.
- Biblioteca testável `AukaiCore` (`src/AukaiCore/`): descoberta silenciosa local/rede privada (incluindo pares Tailscale), verificação e inicialização automática do Docker Desktop com cancelamento/timeout, preparo local em 3 etapas legíveis, login oficial guiado sem armazenamento de tokens, cliente WebSocket ACP multi-sessão e parser Markdown (`windows-interface`: `BR-01`–`BR-11`).
- Suíte automatizada `tests/verify-windows-app.ps1` + `tests/AukaiCore.Tests/` (30 casos BDD).
