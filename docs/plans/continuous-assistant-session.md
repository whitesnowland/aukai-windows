# Implementation Plan: Continuous Assistant Session & Connection Persistence

- **Slug:** `continuous-assistant-session`
- **Spec:** `docs/specs/continuous-assistant-session.md`
- **Status:** `verified`
- **Date:** `2026-12-29`
- **Owner:** `whitesnowlandme@gmail.com`

---

## 1. Engineering Overview

Implementação da persistência de conexão e da conversa única contínua no cliente Windows (**WinUI 3 + .NET 8 + AukaiCore**), mantendo total compatibilidade com o `aukai-runtime` (`v0.3.0`, ponte transparente WebSocket `/acp` sobre `agy acp --stdio`):

1. **Persistência da escolha de conexão (`PreferencesStore` + `AppController`):**
   - Na abertura (`StartOnboardingAsync`), o controlador verifica primeiro se já existe uma preferência salva em `%LOCALAPPDATA%\Aukai\config.json` (`DefaultBaseUrl`, `DefaultDisplayName`, `DefaultOrigin` — sem tokens ou credenciais).
   - Sem preferência salva (1ª abertura): segue o fluxo de onboarding (`AppScreenState.Onboarding`) sem conectar automaticamente.
   - Com preferência salva: pula o onboarding e reconecta diretamente ao assistente escolhido (levando direto ao `Chat` se autenticado, ao `LoginRequired` se sem login, ou ao `DefaultOffline` se inacessível).
2. **Retomada automática da última conversa via ACP (`session/list` + `session/load`):**
   - Em `AcpSessionClient.ConnectAndInitializeAsync(..., resumeLatestSession: true)`, após `initialize`, o cliente chama `session/list` (`cwd: "/home/aukai/assistant"`), seleciona a sessão mais recente por `updatedAt` e chama `session/load`.
   - Durante o replay de `session/load`, o cliente coleta **apenas** `user_message_chunk` e `agent_message_chunk` (descartando `tool_call`, `tool_call_update` e `agent_thought_chunk`), sem disparar eventos de digitação ao vivo.
   - Se não houver sessões anteriores, se `session/load` falhar ou se `resumeLatestSession == false` (em **Reiniciar sessão**, reutilizando a ação já existente na interface sem criar novo botão), chama `session/new`.
3. **Paginação sob demanda em lotes de 10 mensagens (`AppController` + `MainWindow`):**
   - `AppController` mantém o histórico completo filtrado da sessão em memória e expõe em `Messages` apenas a janela visível atual (inicialmente as **10 últimas mensagens**).
   - Quando o usuário rola o `ScrollViewer` do chat até o topo (`VerticalOffset <= 24`) e `HasMoreHistory == true`, `LoadOlderMessages()` libera mais **10 mensagens anteriores**, e `MainWindow` insere os blocos no topo preservando a posição vertical de leitura.

## 2. Layer Stack

| Layer | Tasks | Responsibility | Depends On |
| :--- | :--- | :--- | :--- |
| `Service` | `TASK-01` | `session/list` + `session/load` com replay filtrado em `AcpSessionClient` | `None` |
| `Controller` | `TASK-02` | Reconexão automática via `PreferencesStore`, paginação de 10 mensagens e reinício de sessão | `TASK-01` |
| `UI/UX` | `TASK-03` | Scroll infinito para o topo carregando +10 mensagens mantendo posição de leitura em `MainWindow` | `TASK-02` |
| `Tests` | `TASK-04` | Mock `session/list` + `session/load` e testes BDD para `Scenario 1`–`Scenario 8` | `TASK-03` |

## 3. Implementation Flow

```mermaid
flowchart LR
    T1["TASK-01 (Service: AcpSessionClient)"] --> T2["TASK-02 (Controller: AppController)"]
    T2 --> T3["TASK-03 (UI/UX: MainWindow)"]
    T3 --> T4["TASK-04 (Tests: AukaiCore.Tests)"]
```

## 4. Tasks

### TASK-01 — ACP Automatic Session Resume & Filtered Replay

- **Task ID:** `TASK-01`
- **Layer:** `Service`
- **Status:** `verified`
- **Depends On:** `None`
- **Spec Reference:** `BR-03`, `BR-04`, `BR-05`, `Scenario 2`, `Scenario 4`, `Scenario 5`, `Scenario 6`, `Scenario 8` em `docs/specs/continuous-assistant-session.md`

**Technical Design:**
Atualizar `src/AukaiCore/AcpSessionClient.cs`:
- Estender `IAcpSessionClient`:
  - `IReadOnlyList<ChatMessage> ReplayedHistory { get; }`
  - `Task ConnectAndInitializeAsync(Uri wsUri, CancellationToken ct, bool resumeLatestSession = true)` (mantendo compatibilidade com chamadas existentes de 2 parâmetros via default).
- Em `ConnectAndInitializeAsync`:
  - Após `initialize`, se `resumeLatestSession == true`:
    1. Enviar `session/list` com `{ "cwd": "/home/aukai/assistant" }`.
    2. Selecionar a sessão com maior `updatedAt` (ou a primeira da lista caso `updatedAt` esteja ausente).
    3. Se houver sessão, ativar `_isReplayingHistory = true`, limpar `_replayedHistory` e enviar `session/load` com `{ "sessionId": sid, "cwd": "/home/aukai/assistant", "mcpServers": [] }`.
    4. Ao receber notificações `session/update` durante `_isReplayingHistory == true`, aceitar somente `user_message_chunk` (`role = "user"`) e `agent_message_chunk` (`role = "assistant"`), descartando `tool_call`, `tool_call_update`, `agent_thought_chunk` e demais tipos internos. Agrupar chunks consecutivos pertencentes ao mesmo `messageId` (ou mesmo turno consecutivo sem troca de `messageId`) em uma única `ChatMessage` sem disparar `TextDeltaReceived`.
    5. Desativar `_isReplayingHistory = false` em bloco `finally`.
    6. Em caso de lista vazia ou erro no `session/list` / `session/load`, fazer fallback limpo para `session/new`.
  - Se `resumeLatestSession == false`, chamar diretamente `session/new` (usado ao reiniciar sessão).

**Definition of Done (DoD):**
- [x] `session/list` + `session/load` retoma automaticamente a sessão mais recente e popula `ReplayedHistory` apenas com mensagens reais de usuário e assistente.
- [x] Eventos `tool_call`, `tool_call_update` e `agent_thought_chunk` reenviados no replay nunca entram em `ReplayedHistory` nem disparam `TextDeltaReceived`.
- [x] Quando não existe sessão prévia, quando `session/load` falha ou quando `resumeLatestSession == false`, o cliente cria uma nova sessão via `session/new` sem travar.

**Review Notes:**
- *(Aguardando implementação)*

---

### TASK-02 — Saved Connection Auto-Reconnect & 10-Message History Pagination

- **Task ID:** `TASK-02`
- **Layer:** `Controller`
- **Status:** `verified`
- **Depends On:** `TASK-01`
- **Spec Reference:** `BR-01`, `BR-02`, `BR-03`, `BR-04`, `BR-05`, `BR-06`, `Scenario 1`–`Scenario 8` em `docs/specs/continuous-assistant-session.md`

**Technical Design:**
Atualizar `src/AukaiCore/AppController.cs`:
- Constante `public const int DefaultHistoryPageSize = 10;`.
- Em `StartOnboardingAsync(CancellationToken ct = default, bool forceOnboarding = false)`:
  - Quando `!forceOnboarding`, carregar `_prefsStore.Load()`.
  - Se existir `DefaultBaseUrl` salvo:
    - Sondar `CheckHealthAsync` no endpoint salvo.
    - Se responder: chamar `ConnectToEndpointAsync(savedEndpoint, ct)` (entra direto em `Chat` se autenticado ou `LoginRequired` se pendente).
    - Se não responder: definir `ActiveEndpoint = savedEndpoint`, `Status = ConnectionStatus.Offline`, `CurrentScreen = AppScreenState.DefaultOffline`, `_lastRetryAction = () => StartOnboardingAsync()` e notificar sem travar.
  - Se não houver `DefaultBaseUrl` salvo (ou `forceOnboarding == true`), manter o fluxo normal de `AppScreenState.Onboarding`.
- Paginação de histórico:
  - Manter `_allHistoryMessages` (histórico completo filtrado da sessão) e `Messages` (fatia atualmente visível na tela).
  - Expor `public bool HasMoreHistory => _allHistoryMessages.Count > Messages.Count;` e `public int TotalHistoryCount => _allHistoryMessages.Count;`.
  - Ao abrir uma sessão (`OpenAcpSessionAsync`), carregar `_allHistoryMessages` a partir de `session.ReplayedHistory` e preencher `Messages` apenas com as últimas `DefaultHistoryPageSize` (10) mensagens.
  - Implementar `public List<ChatMessage> LoadOlderMessages(int pageSize = DefaultHistoryPageSize)`: calcula o próximo lote de até 10 mensagens anteriores ainda não exibidas, insere no início de `Messages` e retorna a lista exata das mensagens recém-carregadas (lista vazia se já atingiu o início).
  - Ao enviar/receber novas mensagens em `SendChatMessageAsync`, adicioná-las tanto a `_allHistoryMessages` quanto a `Messages`.
- Em `RestartSessionAsync`: chamar `ConnectToEndpointAsync(ActiveEndpoint, ct, resumeLatestSession: false)` para forçar `session/new` limpo (que passa a ser a sessão mais recente no motor).

**Definition of Done (DoD):**
- [x] Primeira abertura sem `config.json` abre `Onboarding` sem conectar automaticamente; aberturas seguintes com preferência salva pulam o onboarding e reconectam direto ao assistente salvo.
- [x] `Messages` expõe inicialmente no máximo 10 mensagens; cada chamada a `LoadOlderMessages()` adiciona no máximo 10 mensagens mais antigas até o início da conversa com sincronização thread-safe.
- [x] `RestartSessionAsync()` limpa o histórico exibido e cria `session/new` no servidor sem criar novos controles na interface, mantendo reconexão com `resumeLatestSession: true` em quedas posteriores.

**Review Notes:**
- *(Aguardando implementação)*

---

### TASK-03 — On-Demand Scroll-Up History Loading in WinUI 3 Chat View

- **Task ID:** `TASK-03`
- **Layer:** `UI/UX`
- **Status:** `verified`
- **Depends On:** `TASK-02`
- **Spec Reference:** `BR-04`, `Scenario 2`, `Scenario 3`, `Scenario 7` em `docs/specs/continuous-assistant-session.md`

**Technical Design:**
Atualizar `src/AukaiApp/MainWindow.xaml.cs`:
- No `BuildChatView()`:
  - Manter um flag `_initialScrollPending` para que o auto-scroll inicial até o rodapé da conversa não dispare `LoadOlderMessages()` acidentalmente ao montar a tela.
  - Assinar `_chatScroll.ViewChanged`: quando `!_initialScrollPending && !_isLoadingOlderHistory && _controller.HasMoreHistory && _chatScroll.VerticalOffset <= 24`:
    1. Guardar `prevScrollableHeight = _chatScroll.ScrollableHeight` e `prevOffset = _chatScroll.VerticalOffset`.
    2. Chamar `_controller.LoadOlderMessages()`.
    3. Inserir os novos blocos visuais no início de `_chatStack` (em ordem cronológica) sem reconstruir o `ChatView` inteiro.
    4. Após o layout (`UpdateLayout()` / `DispatcherQueue.TryEnqueue`), ajustar `ChangeView(null, prevOffset + (_chatScroll.ScrollableHeight - prevScrollableHeight), null, disableAnimation: true)` para manter a posição de leitura estável.
- Garantir que o menu existente `"Início / Onboarding"` passe `forceOnboarding: true` ao chamar `_controller.StartOnboardingAsync(forceOnboarding: true)`.
- Em `BuildDefaultOfflineView()`, garantir que **Tentar novamente** chame `_controller.RetryLastActionAsync()`.

**Definition of Done (DoD):**
- [x] Conversas com mais de 10 mensagens abrem exibindo apenas as 10 últimas já posicionadas no final após `Loaded`.
- [x] Rolar até o topo carrega mais 10 mensagens por vez sem cascata prematura, mantendo a posição de leitura e sem novas requisições após atingir o início.
- [x] Build WinUI 3 Release compila com 0 erros e 0 warnings.

**Review Notes:**
- *(Aguardando implementação)*

---

### TASK-04 — Automated BDD Tests for Continuous Session & Pagination

- **Task ID:** `TASK-04`
- **Layer:** `Tests`
- **Status:** `verified`
- **Depends On:** `TASK-03`
- **Spec Reference:** `Scenario 1`–`Scenario 8` em `docs/specs/continuous-assistant-session.md`

**Technical Design:**
Atualizar `tests/AukaiCore.Tests/Program.cs`:
- Estender `InMemoryMockRuntimeServer` para armazenar sessões em memória com `updatedAt` e mensagens, respondendo a `session/list` (ordenado por `updatedAt` desc) e `session/load` (reenviando `user_message_chunk`, `agent_message_chunk`, `tool_call` e `agent_thought_chunk` antes da resposta JSON-RPC).
- Adicionar suíte `TestContinuousAssistantSessionScenariosAsync()` cobrindo:
  - `Scenario 1`: primeira abertura sem `config.json` fica em `Onboarding` sem conectar automaticamente e salva preferência após conexão explícita.
  - `Scenario 2` e `Scenario 3`: reabertura com preferência salva e conversa de 25 mensagens pula o onboarding, conecta direto em `Chat`, exibe inicialmente apenas 10 mensagens (`HasMoreHistory == true`), carrega +10 no primeiro scroll (20) e +5 no segundo scroll (25, `HasMoreHistory == false`).
  - `Scenario 4`: segunda instância/cliente conectado ao mesmo servidor recebe automaticamente a mesma conversa mais recente.
  - `Scenario 5`: servidor sem sessões anteriores cai limpo em `session/new`.
  - `Scenario 6`: `RestartSessionAsync()` cria uma nova sessão que passa a ser a mais recente carregada na reabertura seguinte.
  - `Scenario 7`: assistente salvo offline na reabertura vai para `DefaultOffline` sem travar e permite tentar novamente.
  - `Scenario 8`: eventos `tool_call` e `agent_thought_chunk` no replay de `session/load` são descartados e não entram na contagem de 10 mensagens.
- Garantir que todos os 54 testes existentes continuam passando.

**Definition of Done (DoD):**
- [x] Todos os 8 cenários BDD de `continuous-assistant-session` (incluindo agregação multi-chunk, `tool_call_update`, reconexão sem login, `forceOnboarding`, fallback e regressão pós-reinício) e todos os 54 testes anteriores passam via `.\tests\verify-windows-app.ps1`.
- [x] Manifesto MSIX e build WinUI 3 Release aprovados sem warnings ou erros.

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

- [x] Todos os cenários BDD em `docs/specs/continuous-assistant-session.md` passaram.
- [x] Nenhum comportamento não intencional ou violação da spec foi introduzido.
- [x] Plano de verificação executado e aprovado.
- [x] `CHANGELOG.md` e documentação relevante atualizados.
- **Auditor Notes:** Auditoria independente da Etapa 4 (Stoat Framework v2.0.0) aprovada após resolução de `MAJOR-01` (reset de `_lastRetryAction` para `resumeLatestSession: true` pós-reconexão), `MAJOR-02` (scroll inicial via `Loaded`, guardas `IsIntermediate`/`ScrollableHeight` e liberação em `DispatcherQueuePriority.Low`), `MINOR-01` (`_historyLock` + `GetMessagesSnapshot()`), `MINOR-02` (cobertura de todos os casos de borda BDD) e `MINOR-03` (propagação de cancelamento + `CultureInfo.InvariantCulture`). `verify-windows-app.ps1` aprovado com `0` warnings/erros e `76/76` testes BDD passando.
