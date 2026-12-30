# Implementation Plan: Internal File Reference Viewer

- **Slug:** `internal-file-viewer`
- **Spec:** `docs/specs/internal-file-viewer.md`
- **Status:** `verified`
- **Date:** `2026-12-30`
- **Owner:** `whitesnowlandme@gmail.com`

---

## 1. Engineering Overview

Permitir que o usuário clique em referências a arquivos internos citadas pelo assistente no chat (ex.: `soul.md`, `memory/notas.md`, `script.py#L10-L20`) e visualize seu conteúdo diretamente dentro do aplicativo Windows (**WinUI 3 + .NET 8 + AukaiCore**), em modo somente leitura, preservando a conversa ativa e o rascunho digitado.

Arquitetura adotada (reaproveitando os componentes da `v0.5.0` sem dependências externas):
1. **Parser de Referências Internas (`src/AukaiCore/MarkdownParser.cs`):**
   - Preservar `FileTarget` (caminho normalizado sem o fragmento `#L...`) e `StartLine` / `EndLine` (`int?`) nos spans `MarkdownInlineKind.FileReference`, mantendo `Url == null` e mantendo o bloqueio de esquemas inseguros (`javascript:`, `cmd:`, `data:`, etc.) como `Plain`.
2. **Cliente HTTP de Leitura e Controle (`src/AukaiCore/Models.cs`, `RuntimeClient.cs`, `AppController.cs`):**
   - Novo método `IRuntimeClient.ReadFileAsync(string baseUrl, string path, CancellationToken ct)` consultando `GET /files?path=<escaped>` no `aukai-runtime` (local ou remoto) e mapeando os códigos `200`, `400`, `403`, `404`, `413`, `415` e falhas de rede em resultados tipados com mensagens claras em pt-BR.
   - Método `AppController.ReadWorkspaceFileAsync(string targetPath, CancellationToken ct)` usando o `ActiveEndpoint.BaseUrl` atual sem afetar a sessão ACP, o histórico nem o estado da conversa.
3. **Visualizador Integrado em Painel Lateral (`src/AukaiApp/MarkdownRichTextRenderer.cs`, `MainWindow.xaml.cs`):**
   - `MarkdownRichTextRenderer.Render(markdown, isDark, onFileReferenceClick)` transforma `FileReference` em link clicável com visual distinto dos links web externos (sem abrir navegador), funcionando em parágrafos, listas, citações, tabelas e também dentro de arquivos `.md` abertos no próprio visualizador.
   - Painel lateral direito integrado à tela de chat (Split View — oculto até o primeiro clique, preservando a conversa à esquerda e o campo de rascunho intacto):
     - Cabeçalho com nome do arquivo, botão **Copiar** (com confirmação *"Copiado"*) e botão **Fechar** (além de tecla `Esc`);
     - Carregamento assíncrono com cancelamento automático ao trocar rapidamente de arquivo;
     - Renderização por tipo (sempre somente leitura, selecionável e copiável): `.md` via `MarkdownRichTextRenderer`, código/estruturados via `SyntaxHighlighter` com numeração de linhas e destaque/rolagem no intervalo `StartLine..EndLine`, e texto comum em `RichTextBlock` legível;
     - Estados claros de erro (não encontrado, acesso não permitido, arquivo muito grande, binário não suportado, assistente indisponível) com ação de tentar novamente/fechar, adaptados aos temas Claro e Escuro.
4. **Testes BDD (`tests/AukaiCore.Tests/Program.cs`):**
   - Cobertura automatizada para `Scenario 1`–`Scenario 8` (parsing de referências + `#L10-L20`, preservação de links web e bloqueio de esquemas inseguros, `RuntimeClient.ReadFileAsync` contra servidor HTTP real em loopback e `AppController.ReadWorkspaceFileAsync`).

## 2. Layer Stack

| Layer | Tasks | Responsibility | Depends On |
| :--- | :--- | :--- | :--- |
| `Model` / `Service` | `TASK-01` | Preservar `FileTarget`, `StartLine` e `EndLine` em `MarkdownParser` (`FileReference`) | `None` |
| `Service` / `Controller` | `TASK-02` | Modelos de leitura, `RuntimeClient.ReadFileAsync` e `AppController.ReadWorkspaceFileAsync` | `None` |
| `UI/UX` | `TASK-03` | Links `FileReference` clicáveis em `MarkdownRichTextRenderer` + painel lateral somente leitura em `MainWindow` | `TASK-01, TASK-02` |
| `Tests` | `TASK-04` | Suíte BDD em `AukaiCore.Tests` cobrindo `Scenario 1`–`Scenario 8` e regressões | `TASK-03` |

## 3. Implementation Flow

```mermaid
flowchart LR
    T1["TASK-01 (MarkdownParser)"] --> T3["TASK-03 (UI/UX: Side Panel Viewer)"]
    T2["TASK-02 (RuntimeClient + AppController)"] --> T3
    T3 --> T4["TASK-04 (Tests: AukaiCore.Tests)"]
```

## 4. Tasks

### TASK-01 — Parse Internal File Reference Target and Line Range

- **Task ID:** `TASK-01`
- **Layer:** `Model` / `Service`
- **Status:** `verified`
- **Depends On:** `None`
- **Spec Reference:** `BR-01`, `BR-03`, `Scenario 1`, `Scenario 2`, `Scenario 8` em `docs/specs/internal-file-viewer.md`

**Technical Design:**
Estender `src/AukaiCore/MarkdownParser.cs` preservando 100% de compatibilidade com todos os testes existentes:
- Em `MarkdownInlineSpan`, adicionar:
  - `FileTarget` (`string`, caminho preservado para `FileReference`, `null` nos demais kinds);
  - `StartLine` (`int?`) e `EndLine` (`int?`) extraídos de fragmentos `#L10` ou `#L10-L20` (ou `#L10-20`).
- Manter `Url == null` para `FileReference` (garantindo que nunca seja confundido com `WebLink` externo).
- Criar helper `ParseInternalFileTarget(string rawTarget, out string cleanTarget, out int? startLine, out int? endLine)`:
  - extrai e remove `#L<n>` ou `#L<n>-L<m>` (validando `n >= 1`, `m >= n`);
  - preserva o destino limpo (`file:///home/aukai/assistant/soul.md` ou `memory/notas.md`) para envio seguro ao `aukai-runtime`, onde o confinamento real acontece;
  - esquemas inseguros (`javascript:`, `data:`, `vbscript:`, `cmd:`, `ms-settings:`) continuam sendo classificados como `Plain` inerte com `Url == null` e `FileTarget == null`.

**Definition of Done (DoD):**
- [x] `[soul.md](file:///home/aukai/assistant/soul.md)` gera `FileReference` com `Text == "soul.md"`, `Url == null` e `FileTarget` preenchido.
- [x] `[script.py](file:///home/aukai/assistant/script.py#L10-L20)` extrai `StartLine == 10` e `EndLine == 20`.
- [x] Esquemas inseguros continuam `Plain` inerte e links `http://`/`https://` continuam `WebLink`.

**Review Notes:**
- *(Auditado e aprovado em Stage 4 com unwrap de `<>`, rejeição de âncoras `#intro`, remoção de fragmentos `#heading` e `ResolveRelativeFileTarget`.)*

---

### TASK-02 — Runtime File Reader Client & AppController Integration

- **Task ID:** `TASK-02`
- **Layer:** `Service` / `Controller`
- **Status:** `verified`
- **Depends On:** `None`
- **Spec Reference:** `BR-01`, `BR-04`, `BR-05`, `BR-06`, `Scenario 4`–`Scenario 7` em `docs/specs/internal-file-viewer.md`

**Technical Design:**
1. Em `src/AukaiCore/Models.cs`:
   - Adicionar `FilesPath` (`string`) em `RuntimeHealth` (preenchido a partir de `files_path` em `/health`, opcional para compatibilidade com runtimes antigos).
   - Adicionar `WorkspaceFileErrorKind` (`None`, `NotFound`, `Forbidden`, `TooLarge`, `BinaryNotSupported`, `InvalidPath`, `Unavailable`, `UnsupportedRuntime`).
   - Adicionar `WorkspaceFileResult` (`Success`, `Path`, `Name`, `Extension`, `SizeBytes`, `Content`, `ErrorKind`, `HumanError`).
2. Em `src/AukaiCore/RuntimeClient.cs`:
   - Adicionar `Task<WorkspaceFileResult> ReadFileAsync(string baseUrl, string path, CancellationToken ct)` em `IRuntimeClient` e `RuntimeClient`.
   - Requisitar `GET {baseUrl}/files?path={Uri.EscapeDataString(path)}`.
   - Mapear respostas HTTP:
     - `200`: popular `Path`, `Name`, `Extension`, `SizeBytes`, `Content`;
     - `404` com `error == "not_found"` → `NotFound` (*"Arquivo não encontrado. Ele pode ter sido movido ou removido."*), ou `404` genérico de endpoint ausente → `UnsupportedRuntime` (*"A versão atual da runtime do assistente ainda não suporta abrir arquivos internos."* — dica clara para atualizar a runtime);
     - `403` → `Forbidden` (*"Este arquivo está fora da área autorizada do assistente e não pode ser exibido."*);
     - `413` → `TooLarge` (*"Este arquivo excede o limite seguro de visualização direta."*);
     - `415` → `BinaryNotSupported` (*"Este tipo de arquivo não é textual e não pode ser exibido diretamente."*);
     - `400` → `InvalidPath` (*"Referência de arquivo inválida."*);
     - timeout/erro de rede → `Unavailable` (*"Não foi possível carregar o arquivo porque o assistente está indisponível no momento."*).
3. Em `src/AukaiCore/AppController.cs`:
   - Adicionar `Task<WorkspaceFileResult> ReadWorkspaceFileAsync(string targetPath, CancellationToken ct = default)` delegando para `_runtimeClient.ReadFileAsync(ActiveEndpoint.BaseUrl, targetPath, ct)` quando houver `ActiveEndpoint` conectado, sem alterar `Messages`, `Status` ou `CurrentScreen`.

**Definition of Done (DoD):**
- [x] `RuntimeClient.ReadFileAsync` trata todos os códigos HTTP e falhas de rede com mensagens claras em pt-BR sem expor detalhes internos.
- [x] `AppController.ReadWorkspaceFileAsync` funciona igual para endpoints locais e remotos sem afetar a sessão ou o histórico.

**Review Notes:**
- *(Auditado e aprovado em Stage 4.)*

---

### TASK-03 — Clickable Internal File Links & Read-Only Side Panel Viewer

- **Task ID:** `TASK-03`
- **Layer:** `UI/UX`
- **Status:** `verified`
- **Depends On:** `TASK-01, TASK-02`
- **Spec Reference:** `BR-01`–`BR-06`, `Scenario 1`–`Scenario 8` em `docs/specs/internal-file-viewer.md`

**Technical Design:**
1. Em `src/AukaiApp/MarkdownRichTextRenderer.cs`:
   - Adicionar sobrecarga/parâmetro opcional `Action<MarkdownInlineSpan> onFileReferenceClick = null` em `Render(string markdown, bool isDark, Action<MarkdownInlineSpan> onFileReferenceClick = null)` (propagando o callback para parágrafos, títulos, listas, citações e células de tabela).
   - Quando `span.Kind == MarkdownInlineKind.FileReference` e `onFileReferenceClick != null` e `!string.IsNullOrWhiteSpace(span.FileTarget)`:
     - renderizar como `Hyperlink` com cor e estilo visual distintos de `WebLink` (cor dedicada `FileRefLinkFg` em `LightPalette` e `DarkPalette`, fonte monoespaçada e `UnderlineStyle.None` com rótulo limpo `span.Text`), acionando `onFileReferenceClick(span)` ao clicar (nunca chamando `Process.Start`).
   - Adicionar helper público `RenderCodeDocument(string content, string language, bool isDark, int? startLine = null, int? endLine = null)` que renderiza o arquivo linha a linha em grade/lista somente leitura (`IsTextSelectionEnabled = true`) com numeração de linhas à esquerda, destaque de sintaxe via `SyntaxHighlighter`, destaque visual de fundo nas linhas entre `startLine` e `endLine` e retorno do elemento alvo para rolagem automática até `startLine`.
   - Adicionar helper `MapExtensionToSyntaxLanguage(string extension)` cobrindo `.cs`, `.py`, `.js`, `.ts`, `.jsx`, `.tsx`, `.json`, `.yml`, `.yaml`, `.sql`, `.sh`, `.bash`, `.ps1`, `.xml`, `.xaml`, `.html`, `.css`, `.go`, `.rs`, `.java`, `.swift`, `.kt`, `.c`, `.cpp`, `.h`.
2. Em `src/AukaiApp/MainWindow.xaml.cs`:
   - Na tela de chat (`BuildChatScreen`), estruturar o corpo como um `Grid` de 2 colunas: coluna esquerda (`*`) com a conversa + barra de digitação (preservando o rascunho intacto) e coluna direita (`Auto`, oculta inicialmente) abrigando o painel lateral do visualizador (`Border` com largura confortável, ex.: `440–520px` adaptável à janela).
   - Conteúdo do painel lateral (100% somente leitura, selecionável e copiável):
     - Cabeçalho: nome do arquivo + caminho relativo discreto (quando em subpasta), botão **Copiar** (com feedback *"Copiado"* por 1,5s) e botão **Fechar** (`×`); suporte a tecla `Esc` para fechar.
     - Estado de carregamento: `ProgressRing` + *"Carregando arquivo..."* com `CancellationTokenSource` substituído automaticamente se o usuário clicar em outro arquivo antes do anterior terminar (proteção contra condição de corrida).
     - Conteúdo renderizado conforme extensão:
       - `.md` / `.markdown`: `MarkdownRichTextRenderer.Render(result.Content, isDark, OpenInternalFileReference)` (permitindo clicar em referências internas dentro do próprio documento aberto!);
       - extensões de código/estruturadas: `MarkdownRichTextRenderer.RenderCodeDocument(...)` com `SyntaxHighlighter` e rolagem automática até `StartLine` (quando informado);
       - texto comum: `RichTextBlock` somente leitura com seleção habilitada e fonte limpa.
     - Estado de erro: mensagem clara em pt-BR + botão **Tentar novamente** (quando recuperável) e **Fechar**.
   - Reaplicar paleta Claro/Escuro automaticamente ao painel lateral caso o tema mude com o painel aberto, e preservar o conteúdo aberto sem perder o texto digitado no campo de chat.

**Definition of Done (DoD):**
- [x] Clicar em `soul.md` ou outro arquivo interno no chat (ou em tabelas, histórico ou dentro de outro `.md`) abre o painel lateral sem perder a conversa nem o rascunho.
- [x] Markdown renderiza formatado (sem opção de texto cru), código renderiza com syntax highlighting + destaque de `#L10-L20`, e todos os tipos são somente leitura, selecionáveis e copiáveis.
- [x] Trocar de arquivo atualiza o painel imediatamente; fechar (`×` ou `Esc`) restaura a largura total do chat preservando o rascunho.
- [x] Erros (`404`, `403`, `413`, `415`, indisponível) aparecem com aviso claro em pt-BR sem travar a janela.
- [x] Temas Claro e Escuro mantêm contraste legível.

**Review Notes:**
- *(Auditado e aprovado em Stage 4 com `RenderCodeDocument` em bandas O(1), seleção multi-linha, painel responsivo em janelas estreitas, links relativos em `.md`, `KeyboardAccelerator` para `Esc` e ciclo seguro de `CancellationTokenSource`.)*

---

### TASK-04 — BDD Tests (`AukaiCore.Tests`)

- **Task ID:** `TASK-04`
- **Layer:** `Tests`
- **Status:** `verified`
- **Depends On:** `TASK-03`
- **Spec Reference:** `Scenario 1`–`Scenario 8` em `docs/specs/internal-file-viewer.md`

**Technical Design:**
Expandir `tests/AukaiCore.Tests/Program.cs` (mantendo todos os 101 casos existentes) com novos casos BDD:
- `Scenario 1`: parsing de `[soul.md](file:///home/aukai/assistant/soul.md)` preserva `FileTarget`, `Text == "soul.md"` e `Url == null`; `RuntimeClient.ReadFileAsync` contra servidor HTTP real em loopback retorna conteúdo Markdown completo.
- `Scenario 2`: parsing de `[script.py](file:///home/aukai/assistant/script.py#L10-L20)` e `[app.cs](src/app.cs#L42)` extrai `StartLine`/`EndLine` corretamente.
- `Scenario 3`: `AppController.ReadWorkspaceFileAsync` abre um primeiro arquivo e depois troca para um segundo sem alterar `Messages` nem desconectar a sessão ativa.
- `Scenario 4`: resposta `404` (`not_found`) mapeada para `WorkspaceFileErrorKind.NotFound` com mensagem clara em pt-BR.
- `Scenario 5`: resposta `403` (`forbidden`) mapeada para `WorkspaceFileErrorKind.Forbidden` sem expor caminhos internos.
- `Scenario 6`: respostas `413` (`file_too_large`) e `415` (`binary_not_supported`) mapeadas para `TooLarge` e `BinaryNotSupported`.
- `Scenario 7`: `AppController.ReadWorkspaceFileAsync` funciona igual em endpoint remoto (`PrivateNetwork`) e preserva o histórico carregado.
- `Scenario 8`: links `https://...` continuam `WebLink` clicáveis e esquemas inseguros (`javascript:`, `cmd:`, `data:`, `ms-settings:`) continuam `Plain` com `Url == null` e `FileTarget == null`.

**Definition of Done (DoD):**
- [x] `verify-windows-app.ps1` (build x64 Release + `AukaiCore.Tests`) passa 100% com 0 warnings e 0 erros.

**Review Notes:**
- *(Auditado e aprovado em Stage 4; 115/115 casos BDD passando.)*
