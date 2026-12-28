# Implementation Plan: Windows Assistant Interface

- **Slug:** `windows-interface`
- **Spec:** `docs/specs/windows-interface.md`
- **Status:** `verified`
- **Date:** `2026-12-28`
- **Owner:** `whitesnowlandme@gmail.com`

---

## 1. Engineering Overview

Construir o cliente nativo Windows **`Aukai`** em **C# (.NET 8) + WinUI 3 (Windows App SDK 1.7)**, compatível com **Windows 10 (1809+) e Windows 11**, com titlebar nativa customizada (`ExtendsContentIntoTitleBar` + `SetTitleBar` preservando automaticamente botões nativos, cantos arredondados e Snap Layouts), material **Mica** no Windows 11 com fallback nativo limpo no Windows 10, tema escuro Fluent e manifesto **`Package.appxmanifest`** pronto para empacotamento **MSIX / Microsoft Store** (`runFullTrust`).

A solução (`AukaiWindows.sln`) separa a lógica testável da camada visual:
1. **`src/AukaiCore` (`net8.0`):** modelos de domínio, parser de Markdown, persistência segura de preferências (`%LOCALAPPDATA%\Aukai\config.json` — apenas URL/nome/origem, nunca credenciais/tokens), cliente HTTP (`/health` + login guiado via `System.Text.Json`), descoberta silenciosa (`~2 s`, local + `aukai` + pares Tailscale), cliente WebSocket ACP JSON-RPC 2.0 (`ClientWebSocket` + `MemoryStream` UTF-8 + filtro `agent_message_chunk` + resposta segura a requests do servidor), gerenciador local de ambiente Windows (Docker Desktop auto-start cancelável + preparo em 3 etapas legíveis) e máquina de estados `AppController`.
2. **`src/AukaiApp` (`net8.0-windows10.0.19041.0`, `UseWinUI=true`):** aplicativo nativo WinUI 3 com:
   - Titlebar nativa integrada (`ExtendsContentIntoTitleBar = true`) combinando marca + seletor discreto `● <nome> ▾` (menu: **Trocar assistente / Re-escanear**, **Reiniciar sessão**, **Atualizar assistente**) à direita da área arrastável, respeitando automaticamente as guidelines do Windows 10 e Windows 11;
   - Telas Fluent para todos os 12 cenários BDD (`Discovering`, `WelcomeChoice`, `RemoteSuggested`, `MultipleAssistants`, `DefaultOffline`, `PreparingLocal` com etapas humanas + `Expander` recolhido de detalhes técnicos + **Cancelar** / **Tentar novamente**, `LoginRequired` abrindo navegador padrão + código de autorização, `Chat` com `RichTextBlock` Markdown + indicador de digitação + banner inline de reconexão e `Error`);
   - `Package.appxmanifest` configurado para MSIX/Microsoft Store (`runFullTrust`) + suporte a execução local *unpackaged* (`WindowsPackageType=None`) para build e testes locais sem exigir certificado.
3. **`tests/AukaiCore.Tests` (`net8.0`) + scripts (`build-windows-app.ps1`, `tests/verify-windows-app.ps1`):** suíte automatizada cobrindo todas as regras (`BR-01`–`BR-11`) e cenários BDD (`Scenario 1`–`12`), além da validação do build WinUI 3 e do manifesto MSIX.

## 2. Layer Stack

| Layer | Tasks | Responsibility | Depends On |
| :--- | :--- | :--- | :--- |
| `Infra` | `TASK-01` | Estrutura da solução .NET 8 (`AukaiWindows.sln`), projetos `.csproj` e `Package.appxmanifest` MSIX | `None` |
| `Model` | `TASK-02` | Modelos de domínio, `PreferencesStore` (`System.Text.Json`) e `MarkdownParser` em `AukaiCore` | `TASK-01` |
| `Service` | `TASK-03` | `RuntimeClient`, `DiscoveryService` (local + Tailscale) e `AcpSessionClient` WebSocket | `TASK-02` |
| `Infra` | `TASK-04` | `LocalEnvironmentManager` (Docker Desktop auto-start cancelável e preparo em 3 etapas) | `TASK-02` |
| `Controller` | `TASK-05` | `AppController` (máquina de estados dos 12 cenários BDD e retry fiel à última ação) | `TASK-03, TASK-04` |
| `UI/UX` | `TASK-06` | App WinUI 3 (`App.xaml`, `MainWindow.xaml/.cs`, `MarkdownRichTextRenderer`) com titlebar nativa e Mica | `TASK-01, TASK-05` |
| `Tests` | `TASK-07` | Suíte `AukaiCore.Tests`, `build-windows-app.ps1` e `tests/verify-windows-app.ps1` | `TASK-05, TASK-06` |
| `Docs` | `TASK-08` | Atualização de `README.md` e `CHANGELOG.md` para WinUI 3 + MSIX | `TASK-07` |

## 3. Implementation Flow

```mermaid
flowchart LR
    T1["TASK-01 (Infra)"] --> T2["TASK-02 (Model)"]
    T2 --> T3["TASK-03 (Service)"]
    T2 --> T4["TASK-04 (Infra)"]
    T3 --> T5["TASK-05 (Controller)"]
    T4 --> T5
    T1 --> T6["TASK-06 (UI/UX)"]
    T5 --> T6
    T5 --> T7["TASK-07 (Tests)"]
    T6 --> T7
    T7 --> T8["TASK-08 (Docs)"]
```

## 4. Tasks

### TASK-01 — .NET 8 Solution, WinUI 3 Project and MSIX Manifest

- **Task ID:** `TASK-01`
- **Layer:** `Infra`
- **Status:** `verified`
- **Depends On:** `None`
- **Spec Reference:** `BR-01`–`BR-11` em `docs/specs/windows-interface.md`

**Technical Design:**
- Criar `AukaiWindows.sln`, `src/AukaiCore/AukaiCore.csproj` (`net8.0`), `src/AukaiApp/AukaiApp.csproj` (`net8.0-windows10.0.19041.0`, `UseWinUI=true`, `Microsoft.WindowsAppSDK` 1.7, `WindowsPackageType=None` padrão com suporte a build MSIX via `-p:WindowsPackageType=MSIX`), `src/AukaiApp/Package.appxmanifest` (declarando `rescap:runFullTrust`, `internetClient`, `privateNetworkClientServer` e `TargetDeviceFamily` a partir de Windows 10 1809 `10.0.17763.0`) e `tests/AukaiCore.Tests/AukaiCore.Tests.csproj` (`net8.0`).
- Embutir assets básicos de ícone a partir de `aukai/icons/app-icon-ready/AppIcon.png` (quando presente) ou assets gerados para o manifesto MSIX.

**Definition of Done (DoD):**
- [x] `dotnet restore` e `dotnet build` resolvem todos os 3 projetos sem erros.
- [x] `Package.appxmanifest` é XML válido com `runFullTrust` e suporte Windows 10/11.

**Review Notes:**
- *(Vazio até ser revisado.)*

---

### TASK-02 — Domain Models, Preference Store and Markdown Parser (`net8.0`)

- **Task ID:** `TASK-02`
- **Layer:** `Model`
- **Status:** `verified`
- **Depends On:** `TASK-01`
- **Spec Reference:** `BR-01`, `BR-05`, `BR-07`, `BR-08` em `docs/specs/windows-interface.md`

**Technical Design:**
- Migrar `Models.cs`, `PreferencesStore.cs` (trocando `JavaScriptSerializer` por `System.Text.Json`, preservando política zero-tokens) e `MarkdownParser.cs` para `net8.0`.

**Definition of Done (DoD):**
- [x] `AukaiCore` compila limpo em `net8.0` sem `System.Web.Extensions`.
- [x] `PreferencesStore` persiste exclusivamente `DefaultBaseUrl`, `DefaultDisplayName` e `DefaultOrigin`.

**Review Notes:**
- *(Vazio até ser revisado.)*

---

### TASK-03 — Discovery Service, HTTP Runtime Client and ACP WebSocket Client (`net8.0`)

- **Task ID:** `TASK-03`
- **Layer:** `Service`
- **Status:** `verified`
- **Depends On:** `TASK-02`
- **Spec Reference:** `BR-01`, `BR-02`, `BR-05`, `BR-06`, `BR-07`, `BR-09`, `BR-10`, `Scenario 4`–`Scenario 12` em `docs/specs/windows-interface.md`

**Technical Design:**
- Migrar `RuntimeClient.cs`, `DiscoveryService.cs` (incluindo descoberta dinâmica de pares Tailscale via `tailscale status --json`) e `AcpSessionClient.cs` (decodificação UTF-8 em `MemoryStream`, filtro `agent_message_chunk`, resposta segura a requests ACP iniciados pelo servidor e lock de envio) para `System.Text.Json` em `net8.0`.

**Definition of Done (DoD):**
- [x] Varredura local + Tailscale respeita timeout ~2 s.
- [x] Cliente ACP trata UTF-8 multibyte, streaming sem thought chunks, múltiplas sessões e encerramento limpo.

**Review Notes:**
- *(Vazio até ser revisado.)*

---

### TASK-04 — Local Environment Manager (Docker Desktop Auto-Start & 3 Stages)

- **Task ID:** `TASK-04`
- **Layer:** `Infra`
- **Status:** `verified`
- **Depends On:** `TASK-02`
- **Spec Reference:** `BR-03`, `BR-04`, `BR-08`, `BR-11`, `Scenario 1`, `Scenario 2`, `Scenario 3`, `Scenario 10` em `docs/specs/windows-interface.md`

**Technical Design:**
- Manter `LocalEnvironmentManager.cs` em `net8.0` localizando `Docker Desktop.exe` (`%LOCALAPPDATA%\Programs\DockerDesktop\` e `%ProgramFiles%\Docker\Docker\`), iniciando automaticamente quando parado com cancelamento (`CancellationToken`), timeout acionável, preparo em 3 etapas humanas (`Verificando ambiente` → `Preparando assistente` → `Conectando`) e buffer separado de detalhes técnicos.

**Definition of Done (DoD):**
- [x] Auto-start, cancelamento, timeout e ausência do Docker Desktop funcionam e são cobertos por testes.

**Review Notes:**
- *(Vazio até ser revisado.)*

---

### TASK-05 — Journey State Machine (`AppController`)

- **Task ID:** `TASK-05`
- **Layer:** `Controller`
- **Status:** `verified`
- **Depends On:** `TASK-03, TASK-04`
- **Spec Reference:** `BR-01`–`BR-11`, `Scenario 1`–`Scenario 12` em `docs/specs/windows-interface.md`

**Technical Design:**
- Manter `AppController.cs` em `net8.0` cobrindo toda a jornada: conexão direta no uso diário, auto-start para padrão local parado, fallback offline para padrão remoto, prioridade à rede privada sem ligar Docker local, login guiado, múltiplos assistentes, retry fiel à última ação (`RetryLastActionAsync`), reinício de sessão, atualização preservando dados e shutdown gracioso.

**Definition of Done (DoD):**
- [x] Todos os 12 cenários BDD cobertos sem acoplamento à camada WinUI 3.

**Review Notes:**
- *(Vazio até ser revisado.)*

---

### TASK-06 — WinUI 3 Native App with Custom TitleBar, Mica Backdrop and Markdown Chat

- **Task ID:** `TASK-06`
- **Layer:** `UI/UX`
- **Status:** `verified`
- **Depends On:** `TASK-01, TASK-05`
- **Spec Reference:** `BR-01`–`BR-11`, `Scenario 1`–`Scenario 12` em `docs/specs/windows-interface.md`

**Technical Design:**
- Criar `src/AukaiApp/App.xaml` + `App.xaml.cs` (tema Fluent escuro, recursos visuais modernos), `src/AukaiApp/MainWindow.xaml` + `MainWindow.xaml.cs` e `src/AukaiApp/MarkdownRichTextRenderer.cs`:
  - **Titlebar nativa customizada:** `ExtendsContentIntoTitleBar = true` e `SetTitleBar(AppTitleBar)` com área arrastável + marca Aukai à esquerda + pílula interativa `● <nome> ▾` (`MenuFlyout` com **Trocar assistente / Re-escanear**, **Reiniciar sessão**, **Atualizar assistente**), mantendo botões minimizar/maximizar/fechar e Snap Layouts 100% nativos no Windows 10 e Windows 11.
  - **Material nativo:** `MicaBackdrop` quando suportado (`MicaController.IsSupported()` no Windows 11), com fallback limpo para superfície sólida Fluent no Windows 10.
  - **Telas Fluent em pt-BR:** `Discovering` (`ProgressRing`), `WelcomeChoice`, `RemoteSuggested` (com `Expander` `"Informar outro endereço"`), `MultipleAssistants` (com badges `Pronto` / `Login necessário` e `"Informar outro endereço"`), `DefaultOffline`, `PreparingLocal` (3 etapas legíveis, `ProgressBar`, **Cancelar** / **Tentar novamente** e `Expander` recolhido `"Ver detalhes técnicos"`), `LoginRequired` (abre navegador padrão + campo de código de autorização), `Chat` (`RichTextBlock` Markdown, preservação de `_isSending` + indicador de resposta, banner inline de reconexão quando offline, `Enter` envia / `Shift+Enter` quebra linha) e `Error` (ligado a `RetryLastActionAsync`).

**Definition of Done (DoD):**
- [x] `dotnet build src/AukaiApp/AukaiApp.csproj -c Release` compila sem erros e gera `Aukai.exe` nativo WinUI 3.
- [x] `ExtendsContentIntoTitleBar` + `SetTitleBar` e fallback Mica/Win10 implementados.

**Review Notes:**
- *(Vazio até ser revisado.)*

---

### TASK-07 — Build Script and Automated Verification Suite (`dotnet`)

- **Task ID:** `TASK-07`
- **Layer:** `Tests`
- **Status:** `verified`
- **Depends On:** `TASK-05, TASK-06`
- **Spec Reference:** `Scenario 1`–`Scenario 12` em `docs/specs/windows-interface.md`

**Technical Design:**
- Migrar `AukaiCoreTests` para `tests/AukaiCore.Tests/` (`net8.0`) cobrindo os 30+ checks dos 12 cenários BDD.
- Atualizar `build-windows-app.ps1` (compilando WinUI 3 `Aukai.exe` em `dist/` com opção `-Msix` para empacotamento Store) e `tests/verify-windows-app.ps1` (validando build WinUI 3, `Package.appxmanifest` e execução completa de `AukaiCore.Tests`).

**Definition of Done (DoD):**
- [x] `.\build-windows-app.ps1` gera o aplicativo WinUI 3 pronto para execução em `dist/`.
- [x] `.\tests\verify-windows-app.ps1` executa com `0` falhas e `0` warnings de compilação no projeto de testes.

**Review Notes:**
- *(Vazio até ser revisado.)*

---

### TASK-08 — Documentation and Changelog Update

- **Task ID:** `TASK-08`
- **Layer:** `Docs`
- **Status:** `verified`
- **Depends On:** `TASK-07`
- **Spec Reference:** `BR-01`–`BR-11` em `docs/specs/windows-interface.md`

**Technical Design:**
- Atualizar `README.md` e `CHANGELOG.md` refletindo a stack **WinUI 3 (.NET 8 + Windows App SDK)**, compatibilidade Windows 10/11 e preparo para MSIX/Microsoft Store.

**Definition of Done (DoD):**
- [x] `README.md` e `CHANGELOG.md` refletem exatamente build, execução e testes em WinUI 3.

**Review Notes:**
- *(Vazio até ser revisado.)*

---

## 5. Verification Plan

- **Prerequisites / Environment:** Windows 10 (1809+) ou Windows 11 com `.NET 8 SDK` (`dotnet`) e `Windows App Runtime 1.7`

```powershell
.\build-windows-app.ps1
.\tests\verify-windows-app.ps1
```

## 6. Verification

- [x] Todos os cenários BDD em `docs/specs/windows-interface.md` passaram.
- [x] Nenhum comportamento não intencional ou violação da spec foi introduzido.
- [x] Plano de verificação executado e aprovado.
- [x] `CHANGELOG.md` e documentação relevante atualizados.
- **Auditor Notes:** Aprovado em auditoria independente (Princípio dos Quatro Olhos) após evolução para WinUI 3 (.NET 8 + Windows App SDK 1.7 + manifesto MSIX). Corrigidos duplo parentesco no `InfoBar` offline, contraste dos botões nativos de `AppWindow.TitleBar` em tema claro do Windows e scroll vertical nos logs técnicos. `tests/verify-windows-app.ps1`: 0 erros, 0 warnings, 30/30 PASS + manifesto MSIX válido.
