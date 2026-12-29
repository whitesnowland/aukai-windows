# Implementation Plan: Desktop Onboarding

- **Slug:** `desktop-onboarding`
- **Spec:** `docs/specs/desktop-onboarding.md`
- **Status:** `verified`
- **Date:** `2026-12-29`
- **Owner:** `whitesnowlandme@gmail.com`

---

## 1. Engineering Overview

Implementação do fluxo de onboarding de primeira abertura no aplicativo desktop **Aukai Windows** (`WinUI 3 + .NET 8 + AukaiCore`), mantendo desacoplamento total entre lógica testável (`AukaiCore`) e interface gráfica (`AukaiApp`):

1. **Entrada do Onboarding (`AppScreenState.Onboarding`):** ao iniciar, o app sonda apenas o ambiente local (`http://127.0.0.1:47821/health`) **sem conectar automaticamente**, apresentando o layout vertical definido:
   - **1ª opção:** **Conectar ao assistente local** (habilitada quando o container local responde; mostra status da verificação);
   - **2ª opção:** **Procurar na rede** (**desabilitada** — fora do escopo de implementação desta spec);
   - **3ª opção:** **Configurar um novo ambiente** (abre a tela de preparação das runtimes locais).
2. **Configuração de Novo Ambiente (`AppScreenState.NewEnvironmentSetup`):** identifica em sequência **WSL**, **Docker Desktop** e **`winget`** via `IDesktopEnvironmentService`, exibindo:
   - botão **Executar tudo** acima das etapas com `ContentDialog` de confirmação (*"Tem certeza que deseja executar tudo? Vários pacotes serão baixados."*), que se transforma em **Cancelar [nome da tarefa]** durante qualquer execução ativa e roda **WSL** → **Docker Desktop** na ordem correta somente após confirmação;
   - etapa **1. WSL** com status claro e botão individual de instalação;
   - etapa **2. Docker Desktop** com status claro e dois botões explícitos (**Baixar pelo site oficial** e **Instalar via `winget`**, desabilitando `winget` com aviso discreto caso ausente);
   - controles de **Voltar** (mantendo o estado concluído se o usuário retornar à tela), **Verificar novamente** (desabilitado quando tudo estiver pronto) e **Reiniciar computador** (com diálogo de confirmação antes de acionar `shutdown /r /t 0`).

## 2. Layer Stack

| Layer | Tasks | Responsibility | Depends On |
| :--- | :--- | :--- | :--- |
| `Model` | `TASK-01` | Estados de tela, enums de diagnóstico e relatórios de ambiente | `None` |
| `Service` | `TASK-02` | Detecção de WSL/Docker/`winget` e execução cancelável das instalações | `TASK-01` |
| `Controller` | `TASK-03` | Orquestração do onboarding, execução individual, executar tudo e revalidação | `TASK-02` |
| `UI/UX` | `TASK-04` | Telas WinUI 3 de Onboarding (3 opções verticais) e Nova Instalação + pop-up | `TASK-03` |
| `Tests` | `TASK-05` | Testes BDD em `AukaiCore.Tests` + verificação completa (`verify-windows-app.ps1`) | `TASK-04` |

## 3. Implementation Flow

```mermaid
flowchart LR
    T1["TASK-01 (Model)"] --> T2["TASK-02 (Service)"]
    T2 --> T3["TASK-03 (Controller)"]
    T3 --> T4["TASK-04 (UI/UX)"]
    T4 --> T5["TASK-05 (Tests)"]
```

## 4. Tasks

### TASK-01 — Onboarding & Environment Check Models

- **Task ID:** `TASK-01`
- **Layer:** `Model`
- **Status:** `verified`
- **Depends On:** `None`
- **Spec Reference:** `BR-01`, `BR-03`, `BR-04`, `BR-07` em `docs/specs/desktop-onboarding.md`

**Technical Design:**
Estender `src/AukaiCore/Models.cs` com:
- `AppScreenState.Onboarding` e `AppScreenState.NewEnvironmentSetup`;
- `RuntimeCheckStatus` (`Unknown`, `Checking`, `Ready`, `Stopped`, `Missing`, `Installing`, `Error`);
- `SetupStepKind` (`Wsl`, `Docker`);
- `DesktopEnvironmentReport` (`WslStatus`, `WslDetail`, `DockerStatus`, `DockerDetail`, `WingetAvailable`, `WingetDetail`, `TechnicalDetails`, `IsWslReady`, `IsDockerInstalled`, `IsReadyToAdvance`, `HasExecutablePendingSteps`);
- `SetupOperationResult` (`Success`, `Cancelled`, `HumanMessage`, `TechnicalDetails`).

**Definition of Done (DoD):**
- [x] Todos os modelos compilam em `AukaiCore` sem quebrar tipos existentes de `windows-interface`.
- [x] `DesktopEnvironmentReport` calcula corretamente `IsWslReady`, `IsDockerInstalled`, `IsReadyToAdvance` e `HasExecutablePendingSteps`.

**Review Notes:**
- *(Aguardando implementação)*

---

### TASK-02 — Desktop Environment Detection and Install Service

- **Task ID:** `TASK-02`
- **Layer:** `Service`
- **Status:** `verified`
- **Depends On:** `TASK-01`
- **Spec Reference:** `BR-03`, `BR-04`, `BR-06`, `BR-07` em `docs/specs/desktop-onboarding.md`

**Technical Design:**
Criar `src/AukaiCore/DesktopEnvironmentService.cs` (`IDesktopEnvironmentService` + `DesktopEnvironmentService`) usando `IProcessRunner` (100% testável com `FakeProcessRunner`):
- `CheckEnvironmentAsync(CancellationToken ct)`:
  - WSL: executa `wsl --status` (ExitCode 0 → `Ready`; falha → `Missing` com orientação clara).
  - Docker Desktop: executa `docker info --format "{{.ServerVersion}}"` (ExitCode 0 → `Ready`); se falhar, verifica executável do Docker Desktop via caminhos padrão ou `docker --version` (encontrado → `Stopped`; ausente → `Missing`).
  - `winget`: executa `winget --version` (ExitCode 0 → `WingetAvailable = true`).
- `InstallWslAsync(Action<string> onOutput, CancellationToken ct)`: executa `wsl --install --no-distribution` com streaming de saída e suporte a cancelamento.
- `InstallDockerViaWingetAsync(Action<string> onOutput, CancellationToken ct)`: executa `winget install --id Docker.DockerDesktop -e --source winget --accept-package-agreements --accept-source-agreements` com streaming e cancelamento.
- `OpenDockerOfficialSite()`: abre `https://www.docker.com/products/docker-desktop/` via `IProcessRunner.LaunchDetached`.
- `RebootComputerAsync(CancellationToken ct)`: executa `shutdown /r /t 0` via `IProcessRunner.RunAsync` com tratamento de erro legível em pt-BR.

**Definition of Done (DoD):**
- [x] Detecção identifica corretamente combinações de WSL (`Ready`/`Missing`), Docker (`Ready`/`Stopped`/`Missing`) e `winget` (`true`/`false`), preservando saídas CRLF do Windows.
- [x] Instalação WSL, Docker via `winget` e reinicialização respeitam `CancellationToken` e retornam mensagens legíveis em pt-BR em caso de falha ou cancelamento.

**Review Notes:**
- *(Aguardando implementação)*

---

### TASK-03 — Onboarding & Step-by-Step Setup Orchestration in AppController

- **Task ID:** `TASK-03`
- **Layer:** `Controller`
- **Status:** `verified`
- **Depends On:** `TASK-02`
- **Spec Reference:** `BR-01`, `BR-02`, `BR-03`, `BR-04`, `BR-05`, `BR-06`, `BR-07` em `docs/specs/desktop-onboarding.md`

**Technical Design:**
Estender `src/AukaiCore/AppController.cs` (mantendo compatibilidade total do construtor e métodos de `windows-interface`):
- `StartOnboardingAsync(CancellationToken ct)`: fecha qualquer sessão ACP ativa, exibe `AppScreenState.Onboarding`, sonda o container local (`_localEnv.LocalBaseUrl`) e expõe `LocalOnboardingEndpoint` **sem conectar automaticamente**, preservando `IsSetupCompleteAwaitingReboot` caso a configuração já tenha sido concluída.
- `ConnectToLocalOnboardingAsync(CancellationToken ct)`: conecta explicitamente ao `LocalOnboardingEndpoint` quando o usuário clica.
- `OpenNewEnvironmentSetupAsync(CancellationToken ct)` e `RefreshEnvironmentCheckAsync(CancellationToken ct, bool preserveMessages)`: exibem `AppScreenState.NewEnvironmentSetup`, preservam o estado pronto quando `IsSetupCompleteAwaitingReboot == true` e revalidam `DesktopEnvironmentReport` sem apagar erros pós-etapa e sem avançar automaticamente.
- `RunWslInstallAsync()` e `RunDockerWingetInstallAsync()`: executam apenas a etapa clicada pelo usuário, sem disparar a etapa seguinte automaticamente.
- `OpenDockerOfficialSite()`: abre o site oficial do Docker com proteção `try/catch` e registra instrução clara para clicar em **Verificar novamente**.
- `RunAllSetupConfirmedAsync()`: executa na ordem **WSL** → **Docker Desktop** (interrompendo em erro/cancelamento ou se `winget` estiver indisponível, sempre revalidando o ambiente ao final com `preserveMessages: true`).
- `CancelPendingSetupOperation()` e `RebootComputerAsync(CancellationToken ct)`.

**Definition of Done (DoD):**
- [x] `StartOnboardingAsync` nunca conecta automaticamente ao container local nem inicia downloads, e encerra sessões ACP anteriores.
- [x] Etapas individuais executam isoladamente; `RunAllSetupConfirmedAsync` executa estritamente na ordem WSL → Docker, interrompe em falha/cancelamento e atualiza o relatório parcial.
- [x] `RefreshEnvironmentCheckAsync` atualiza o diagnóstico sem reiniciar o app, preserva estado pronto ao voltar/retornar e torna-se no-op quando `IsSetupCompleteAwaitingReboot == true`.

**Review Notes:**
- *(Aguardando implementação)*

---

### TASK-04 — WinUI 3 Onboarding and New Environment Setup Screens

- **Task ID:** `TASK-04`
- **Layer:** `UI/UX`
- **Status:** `verified`
- **Depends On:** `TASK-03`
- **Spec Reference:** `BR-01`–`BR-07` em `docs/specs/desktop-onboarding.md`

**Technical Design:**
Atualizar `src/AukaiApp/MainWindow.xaml.cs` e `src/AukaiApp/App.xaml.cs`:
- Inicializar `DesktopEnvironmentService` em `App.xaml.cs` e iniciar `MainWindow` em `_controller.StartOnboardingAsync()`.
- Implementar `BuildOnboardingView()` com layout vertical exato:
  1. **Conectar ao assistente local** (com indicador de verificação, status do container local encontrado e botão de ação explícito — ou desabilitado se nenhum container local respondeu + botão para verificar novamente);
  2. **Procurar na rede** (**desabilitado**, com indicação discreta de recurso futuro);
  3. **Configurar um novo ambiente** (abre `NewEnvironmentSetup`).
- Implementar `BuildNewEnvironmentSetupView()`:
  - Ocultar o cabeçalho com logo (`a_`) e nome (`Aukai_`) nas telas iniciais (`Onboarding` e `NewEnvironmentSetup`), mantendo apenas a área superior de arraste e exibindo a marca após entrar no assistente;
  - Botão superior **Executar tudo** acima das etapas (abrindo `ContentDialog` com *"Tem certeza que deseja executar tudo? Vários pacotes serão baixados."* antes de acionar `RunAllSetupConfirmedAsync()`), que se transforma em **Cancelar [nome da tarefa]** durante qualquer execução ativa;
  - Card da etapa **1. WSL** com status, explicação curta e botão individual **Instalar WSL** (sem sugerir reinicialização no meio antes do Docker);
  - Card da etapa **2. Docker Desktop** com status, explicação curta e botões **Baixar pelo site oficial** e **Instalar via `winget`** (com aviso discreto se `winget` não estiver disponível);
  - Barra de progresso + status em linguagem simples durante a execução, `InfoBar` para avisos/erros (sem seção `"Ver detalhes técnicos"`), e rodapé com **Voltar** (preservando o estado concluído se o usuário retornar à tela), **Verificar novamente** (desabilitado quando tudo estiver pronto) e **Reiniciar computador** (com diálogo de confirmação antes de acionar o reboot).
- Incluir atalho **"Início / Onboarding"** no menu de configurações (`⚙`).

**Definition of Done (DoD):**
- [x] Build WinUI 3 Release compila com zero erros e zero warnings.
- [x] Layout da tela inicial respeita a ordem exata: Local → Procurar na rede (desabilitado) → Configurar um novo ambiente.
- [x] Pop-up de confirmação de **Executar tudo** bloqueia execução até confirmação explícita e reflete disponibilidade do `winget`.

**Review Notes:**
- *(Aguardando implementação)*

---

### TASK-05 — Automated BDD Tests and End-to-End Verification

- **Task ID:** `TASK-05`
- **Layer:** `Tests`
- **Status:** `verified`
- **Depends On:** `TASK-04`
- **Spec Reference:** `Scenario 1`–`Scenario 8` em `docs/specs/desktop-onboarding.md`

**Technical Design:**
Expandir `tests/AukaiCore.Tests/Program.cs` (estendendo `FakeProcessRunner` para simular `wsl --status`, `wsl --install`, `winget --version`, `winget install`, `LaunchDetached` de URL e falhas/cancelamentos) com cobertura direta de todos os 8 cenários BDD de `desktop-onboarding`, mantendo intactos os 30 testes existentes de `windows-interface`.

**Definition of Done (DoD):**
- [x] Todos os cenários BDD de `desktop-onboarding` (Scenarios 1–8, incluindo CRLF, falha parcial e revalidação manual) e todos os 30 testes existentes passam (`52/52` em `AukaiCore.Tests`).
- [x] Manifesto MSIX e build WinUI 3 Release aprovados com 0 erros e 0 warnings.

**Review Notes:**
- *(Aguardando implementação)*

---

## 5. Verification Plan

- **Prerequisites / Environment:** Windows 10 (1809+) ou Windows 11 com `.NET 8 SDK` e `Windows App Runtime 1.7`.

```powershell
powershell -ExecutionPolicy Bypass -File .\tests\verify-windows-app.ps1
```

## 6. Verification

> Auditoria independente inspecionando código, camadas, testes e cenários BDD. Tasks mudam para `verified` na aprovação; a spec transiciona para `done` na aprovação (ou `rejected` na falha).

- [x] Todos os cenários BDD em `docs/specs/desktop-onboarding.md` passaram.
- [x] Nenhum comportamento não intencional ou violação da spec foi introduzido.
- [x] Plano de verificação executado e aprovado.
- [x] `CHANGELOG.md` e documentação relevante atualizados.
- **Auditor Notes:** Auditoria independente da Etapa 4 (Stoat Framework v2.0.0) aprovada após resolução de `F-01` (CRLF em `CleanOutput`), `F-02` (refresh garantido em falha parcial do `Executar tudo`), `F-03` (diálogo coerente sem `winget`), `M-01`–`M-06` e `N-01` (guarda defensiva para `report == null`). Build WinUI 3 Release sem avisos/erros e `52/52` testes BDD aprovados.
