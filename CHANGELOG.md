# Changelog

Todas as mudanças relevantes deste repositório serão documentadas neste arquivo.

O formato segue [Keep a Changelog](https://keepachangelog.com/pt-BR/1.1.0/) e este projeto adota [Semantic Versioning](https://semver.org/lang/pt-BR/).

## [Unreleased]

## [0.6.0] - 2026-12-30

### Added
- Visualizador integrado somente leitura para referências a arquivos internos citadas no chat (`internal-file-viewer`: `BR-01`–`BR-06`): referências `file://` e caminhos relativos (inclusive em tabelas, no histórico e dentro de documentos `.md` abertos) abrem em painel lateral responsivo ao lado da conversa, preservando histórico e rascunho digitado.
- Leitura segura via `GET /files?path=...` (`RuntimeClient.ReadFileAsync` + `AppController.ReadWorkspaceFileAsync`) funcionando igualmente para assistentes locais e remotos, com mensagens claras em pt-BR para arquivo ausente (`404`), acesso bloqueado (`403`), acima do limite (`413`), binário (`415`), runtime antiga ou assistente indisponível.
- Renderização somente leitura (selecionável e copiável em todos os tipos) com botão **Copiar**, fechamento por `×` / `Esc`, Markdown formatado, código em bandas O(1) com seleção multi-linha + destaque de sintaxe + destaque e rolagem para `#L10` / `#L10-L20`, e suporte completo a Claro/Escuro.
- 14 novos casos BDD em `tests/AukaiCore.Tests/Program.cs` cobrindo `Scenario 1`–`Scenario 8` e regressões de segurança/caminhos relativos (total de 115 verificações automatizadas).

## [0.5.0] - 2026-12-30

### Added
- Renderização completa de texto base (Markdown) no chat (`chat-text-rendering`: `BR-01`–`BR-07`): títulos H1–H6, negrito/itálico/negrito+itálico, tachado, listas ordenadas com numeração real, listas aninhadas, checklists (`☐`/`☑`), citações em bloco, linhas divisórias e tabelas estruturadas em largura total com formatação inline e scroll horizontal.
- Blocos de código com rótulo da linguagem, destaque de sintaxe (*syntax highlighting* leve em C# puro em `src/AukaiCore/SyntaxHighlighter.cs` com paletas Claro/Escuro), scroll horizontal e botão **Copiar** com confirmação visual *"Copiado"*.
- Classificação segura de links: URLs `http://`/`https://` clicáveis no navegador padrão, referências internas `file://` exibidas apenas pelo rótulo limpo neutro não clicável (sem expor caminhos do container) e esquemas inseguros inertes.
- 25 novos casos BDD em `tests/AukaiCore.Tests/Program.cs` cobrindo `Scenario 1`–`Scenario 7` de `chat-text-rendering` (total de 101 verificações automatizadas).

## [0.4.0] - 2026-12-29

### Added
- Persistência de conexão e conversa única contínua (`continuous-assistant-session`: `BR-01`–`BR-06`): após a primeira conexão no onboarding, o aplicativo lembra o assistente salvo em `%LOCALAPPDATA%\Aukai\config.json` (sem tokens/credenciais), reconecta automaticamente nas aberturas seguintes e retoma silenciosamente a última sessão no runtime via `session/list` + `session/load` com replay filtrado (excluindo `tool_call`, `tool_call_update` e `agent_thought_chunk`).
- Carregamento paginado sob demanda no chat: exibe inicialmente apenas as 10 últimas mensagens e carrega mais 10 mensagens anteriores a cada scroll até o topo mantendo a posição de leitura.
- Cobertura BDD expandida em `tests/AukaiCore.Tests/Program.cs` cobrindo os 8 cenários de `continuous-assistant-session` (total de 76 verificações automatizadas).

## [0.3.2] - 2026-12-29

### Fixed
- Renderização do avatar circular `a_` no cabeçalho WinUI 3 após sair do onboarding: substituído `Ellipse` + `ImageBrush` por `Border` circular com `Image` carregado via `BitmapImage.SetSource` e atualizado ao exibir o cabeçalho e alternar temas Claro/Escuro.

## [0.3.1] - 2026-12-29

### Fixed
- Condição do botão final em **Configurar um novo assistente**: **Reiniciar computador** agora aparece exclusivamente quando alguma dependência (WSL ou Docker Desktop) foi instalada na sessão atual; em máquinas que já possuem WSL e Docker prontos (inclusive após o reboot), exibe diretamente **Criar novo assistente** para preparar o container local (`desktop-onboarding`: `BR-07`).
- Nomenclatura do onboarding ajustada para **Configurar um novo assistente** e cobertura BDD ampliada para 54 verificações automatizadas.

## [0.3.0] - 2026-12-29

### Added
- Fluxo de **Desktop Onboarding** (`docs/specs/desktop-onboarding.md`, `docs/plans/desktop-onboarding.md`): verificação inicial do container local sem conexão automática e tela inicial vertical com **Conectar ao assistente local**, **Procurar na rede (Em breve — desabilitado)** e **Configurar um novo ambiente** (`desktop-onboarding`: `BR-01`, `BR-02`).
- Serviço `DesktopEnvironmentService` (`src/AukaiCore/DesktopEnvironmentService.cs`) para detecção de **WSL**, **Docker Desktop** e **`winget`**, instalação individual cancelável (`wsl --install --no-distribution` e `winget install Docker.DockerDesktop`), abertura do site oficial do Docker e reinicialização confirmada do Windows (`shutdown /r /t 0`) (`desktop-onboarding`: `BR-03`–`BR-07`).
- Tela **Configurar um novo ambiente** em WinUI 3 com botão superior **Executar tudo** (com pop-up de confirmação que se transforma em **Cancelar [tarefa]** durante a execução), cards ordenados (**1. WSL** → **2. Docker Desktop**), marca (`a_` / `Aukai_`) oculta durante o onboarding, preservação de estado ao voltar/retornar, desabilitação de **Verificar novamente** quando pronto e ação final **Reiniciar computador** (`desktop-onboarding`: `BR-02`–`BR-07`).
- 22 novos casos BDD em `tests/AukaiCore.Tests/Program.cs` cobrindo `Scenario 1`–`Scenario 8` de `desktop-onboarding` (total de 52 verificações automatizadas).

### Fixed
- Preservação de mensagens de erro/status nas revalidações pós-etapa, normalização CRLF em saídas de processos Windows, uso de diretório de trabalho local ao executar `wsl`/`winget` a partir de compartilhamentos UNC e encerramento limpo de sessões ACP ao retornar ao onboarding.

## [0.2.0] - 2026-12-28

### Changed
- Evolução da interface nativa Windows para **WinUI 3 (.NET 8 + Windows App SDK 1.7)** com titlebar nativa customizada (`ExtendsContentIntoTitleBar`), material **Mica** (com fallback Windows 10), temas Claro/Escuro com alternância em Configurações, contraste automático do ícone na barra de tarefas do Windows, renderização Markdown em `RichTextBlock` e solução `AukaiWindows.sln` (`AukaiCore`, `AukaiApp`, `AukaiCore.Tests`) usando `System.Text.Json`.

### Added
- Manifesto MSIX `src/AukaiApp/Package.appxmanifest` pronto para distribuição na Microsoft Store (`runFullTrust`, Windows 10 1809+ e Windows 11) mantendo modo local *unpackaged* para desenvolvimento (`build-windows-app.ps1` com flag opcional `-Msix`).
- Especificação comportamental `docs/specs/windows-interface.md` e plano de engenharia `docs/plans/windows-interface.md` cobrindo os 12 cenários BDD da jornada Windows.
- Biblioteca testável `AukaiCore` (`src/AukaiCore/`): descoberta silenciosa local/rede privada (incluindo pares Tailscale), verificação e inicialização automática do Docker Desktop com cancelamento/timeout, preparo local em 3 etapas legíveis, login oficial guiado sem armazenamento de tokens, cliente WebSocket ACP multi-sessão e parser Markdown (`windows-interface`: `BR-01`–`BR-11`).
- Suíte automatizada `tests/verify-windows-app.ps1` + `tests/AukaiCore.Tests/` (30 casos BDD).
