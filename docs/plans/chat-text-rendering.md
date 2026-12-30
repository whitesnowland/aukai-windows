# Implementation Plan: Chat Base Text & Markdown Rendering

- **Slug:** `chat-text-rendering`
- **Spec:** `docs/specs/chat-text-rendering.md`
- **Status:** `verified`
- **Date:** `2026-12-30`
- **Owner:** `whitesnowlandme@gmail.com`

---

## 1. Engineering Overview

Evolução da renderização de **texto base (Markdown)** no cliente Windows (**WinUI 3 + .NET 8 + AukaiCore**) sem adicionar dependências externas pesadas, mantendo 100% do parsing e do *syntax highlighting* em C# puro dentro de `AukaiCore` (totalmente testável em `AukaiCore.Tests`) e a renderização nativa Fluent 2 em `AukaiApp`:

1. **Parser de Markdown completo e tolerante a streaming (`src/AukaiCore/MarkdownParser.cs`):**
   - Suporte a títulos H1–H6, parágrafos, listas ordenadas (preservando numeração real), não ordenadas, aninhadas, checklists (`[ ]`/`[x]`), citações (`>`), linhas divisórias (`---`), tabelas estruturadas (`| ... |`) com formatação inline por célula e blocos de código cercados (` ```lang ` / ` ~~~lang `) tolerantes a blocos ainda abertos durante streaming.
   - Classificação estrita de links inline: apenas `http://` e `https://` viram `WebLink`; referências `file://` ou caminhos locais viram `FileReference` (somente rótulo limpo, sem expor caminho bruto); esquemas inseguros (`javascript:`, `data:`, `cmd:`, etc.) degradam para `Plain` inerte.
2. **Syntax Highlighter leve e sem dependências (`src/AukaiCore/SyntaxHighlighter.cs`):**
   - Tokenizador léxico em C# puro (`Keyword`, `String`, `Comment`, `Number`, `TypeOrIdentifier`, `Plain`) cobrindo linguagens comuns (`csharp`, `python`, `javascript`/`typescript`, `json`, `bash`/`powershell`, `yaml`, `sql`, `xml`/`html`/`xaml`) com fallback seguro para texto simples quando a linguagem não for reconhecida.
3. **Renderização nativa WinUI 3 (`src/AukaiApp/MarkdownRichTextRenderer.cs` + `MainWindow.xaml.cs`):**
   - Paletas de alto contraste para tema Claro e tema Escuro.
   - `Hyperlink` nativo para `WebLink` abrindo no navegador padrão (validando novamente `http`/`https`); `FileReference` em destaque neutro não clicável; `Strikethrough`, `BoldItalic`, listas aninhadas e checklists (`☐`/`☑`); citações com barra lateral; divisórias horizontais; tabelas em `Grid` dentro de `ScrollViewer` horizontal; blocos de código com cabeçalho (linguagem + botão **Copiar** com confirmação *"Copiado"* por ~1,5s via `Clipboard`) e `RichTextBlock` colorido em `ScrollViewer` horizontal.
   - Throttling leve (~60ms) na re-renderização durante streaming intenso em `MainWindow.xaml.cs` mantendo a UI fluida.

## 2. Layer Stack

| Layer | Tasks | Responsibility | Depends On |
| :--- | :--- | :--- | :--- |
| `Model` / `Service` | `TASK-01` | Expansão do `MarkdownParser` (blocos, tabelas, listas/checklists, links seguros, inline completo) | `None` |
| `Service` | `TASK-02` | `SyntaxHighlighter` léxico em C# puro para blocos de código | `None` |
| `UI/UX` | `TASK-03` | Renderização WinUI 3 em `MarkdownRichTextRenderer` (Claro/Escuro, tabelas, copiar código, links) + fluidez no streaming | `TASK-01, TASK-02` |
| `Tests` | `TASK-04` | Suíte BDD em `AukaiCore.Tests` cobrindo `Scenario 1`–`Scenario 7` e regressões | `TASK-03` |

## 3. Implementation Flow

```mermaid
flowchart LR
    T1["TASK-01 (MarkdownParser)"] --> T3["TASK-03 (UI/UX: MarkdownRichTextRenderer)"]
    T2["TASK-02 (SyntaxHighlighter)"] --> T3
    T3 --> T4["TASK-04 (Tests: AukaiCore.Tests)"]
```

## 4. Tasks

### TASK-01 — Full Base Markdown Parser & Safe Link Classifier

- **Task ID:** `TASK-01`
- **Layer:** `Service`
- **Status:** `verified`
- **Depends On:** `None`
- **Spec Reference:** `BR-01`, `BR-02`, `BR-03`, `BR-04`, `BR-07`, `Scenario 1`–`Scenario 6` em `docs/specs/chat-text-rendering.md`

**Technical Design:**
Estender `src/AukaiCore/MarkdownParser.cs` preservando compatibilidade com os membros existentes:
- Novos `MarkdownBlockKind`: `Blockquote`, `HorizontalRule`, `Table`, `ChecklistItem`.
- Novos `MarkdownInlineKind`: `BoldItalic`, `Strikethrough`, `WebLink`, `FileReference`.
- Novos campos em `MarkdownInlineSpan`: `Url` (`string`, preenchido apenas para `WebLink`).
- Novos campos em `MarkdownBlock`: `Language`, `IndentLevel`, `NumberLabel`, `IsChecked`, `TableHeaders`, `TableRows`.
- Blocos suportados:
  - Títulos H1–H6 (`#`..`######`).
  - Linhas divisórias (`---`, `***`, `___`).
  - Citações (`> ...`), agrupando linhas consecutivas com formatação inline preservada.
  - Listas com indentação (`IndentLevel = leadingSpaces / 2`): checklists (`- [ ]` / `- [x]`), marcadores (`-`, `*`, `+`) e numeradas (`1.`, `2.`, preservando `NumberLabel`).
  - Tabelas Markdown (`header` + linha separadora `| --- |` + linhas de dados), com parsing inline por célula e fallback seguro para parágrafo se a tabela estiver incompleta/malformada.
  - Blocos de código cercados (` ```lang ` / ` ~~~lang `) extraindo `Language`, preservando indentação exata e degradando sem erro quando ainda abertos durante streaming.
- Inlines suportados:
  - `` `code` ``, `[rótulo](destino)` (classificando estritamente `http://`/`https://` como `WebLink`, `file://`/caminhos relativos como `FileReference` sem URL, e esquemas inseguros como `Plain`), URLs diretas `http://`/`https://`, `***negrito+itálico***`, `**negrito**`, `~~tachado~~` e `*itálico*` / `_itálico_` (respeitando limites de palavra para não quebrar `snake_case`).

**Definition of Done (DoD):**
- [x] Todos os elementos de `BR-01`, `BR-02`, `BR-03`, `BR-04` e `BR-07` são parseados corretamente mantendo compatibilidade com testes existentes de `MarkdownParser`.
- [x] Links `file://` retornam `FileReference` apenas com o rótulo limpo e `Url == null`; esquemas inseguros retornam `Plain` inerte.
- [x] Markdown parcial ou malformado (bloco de código aberto, tabela sem separador) nunca lança exceção nem descarta texto.

**Review Notes:**
- *(Aguardando implementação)*

---

### TASK-02 — Lightweight Pure-C# Syntax Highlighter

- **Task ID:** `TASK-02`
- **Layer:** `Service`
- **Status:** `verified`
- **Depends On:** `None`
- **Spec Reference:** `BR-03`, `BR-05`, `Scenario 3`, `Scenario 7` em `docs/specs/chat-text-rendering.md`

**Technical Design:**
Criar `src/AukaiCore/SyntaxHighlighter.cs`:
- Enum `SyntaxTokenKind` (`Plain`, `Keyword`, `String`, `Comment`, `Number`, `TypeOrIdentifier`).
- Classe `SyntaxToken` (`Kind`, `Text`).
- `SyntaxHighlighter.Tokenize(string code, string language)`:
  - Normaliza aliases de linguagem (`cs`/`c#`/`csharp`, `py`/`python`, `js`/`ts`/`javascript`/`typescript`, `sh`/`bash`/`shell`/`powershell`/`ps1`, `json`, `yml`/`yaml`, `sql`, `xml`/`html`/`xaml`, `go`/`rust`/`java`/`swift`).
  - Tokeniza comentários (`//`, `/* */`, `#`, `--`), strings (`"..."`, `'...'`, escapes), números, chaves JSON/YAML e palavras-chave da linguagem preservando 100% dos caracteres originais (concatenação de todos os tokens sempre igual a `code`).
  - Para linguagem vazia ou desconhecida, retorna um único token `Plain` com `code`.

**Definition of Done (DoD):**
- [x] A concatenação dos tokens produzidos por `Tokenize(code, lang)` é sempre idêntica ao `code` original (zero perda de texto ou indentação).
- [x] Identifica corretamente palavras-chave, strings, comentários e números nas linguagens principais e degrada para `Plain` em linguagens desconhecidas.

**Review Notes:**
- *(Aguardando implementação)*

---

### TASK-03 — Native WinUI 3 Rich Markdown Renderer & Streaming Smoothness

- **Task ID:** `TASK-03`
- **Layer:** `UI/UX`
- **Status:** `verified`
- **Depends On:** `TASK-01, TASK-02`
- **Spec Reference:** `BR-01`–`BR-07`, `Scenario 1`–`Scenario 7` em `docs/specs/chat-text-rendering.md`

**Technical Design:**
Atualizar `src/AukaiApp/MarkdownRichTextRenderer.cs` e `src/AukaiApp/MainWindow.xaml.cs`:
- **Paletas Claro e Escuro:** definir cores dedicadas com contraste validado para texto, links web, referências neutras (`FileReference`), bordas de tabela/citação e tokens de syntax highlighting (`Keyword`, `String`, `Comment`, `Number`, `TypeOrIdentifier`).
- **Blocos:**
  - `Heading`: escala H1–H6.
  - `BulletItem`, `NumberedItem` (exibindo `block.NumberLabel`), `ChecklistItem` (exibindo `☑`/`☐`), todos com recuo proporcional a `IndentLevel`.
  - `Blockquote`: `Border` com barra lateral de 3px, fundo suave e `RichTextBlock` interno.
  - `HorizontalRule`: linha divisória horizontal sutil.
  - `Table`: `ScrollViewer` horizontal envolvendo `Border` + `Grid` com linha de cabeçalho destacada, separadores sutis e `RichTextBlock` por célula suportando todos os spans inline.
  - `CodeBlock`: card com barra superior contendo rótulo da linguagem à esquerda e botão **Copiar** à direita (copiando `block.RawText` via `Windows.ApplicationModel.DataTransfer.Clipboard` e exibindo *"Copiado"* por ~1,5s), seguido de `ScrollViewer` horizontal com `RichTextBlock` (`NoWrap`, `IsTextSelectionEnabled = true`) colorido via `SyntaxHighlighter.Tokenize`.
- **Inlines:**
  - `WebLink`: `Hyperlink` com validação defensiva `http`/`https` abrindo no navegador padrão.
  - `FileReference`: `Run` neutro em fonte monoespaçada/discreta sem sublinhado e sem clique.
  - `Bold`, `Italic`, `BoldItalic`, `Strikethrough` (`TextDecorations.Strikethrough`), `Code`, `Plain`.
- **Streaming em `MainWindow.xaml.cs`:** aplicar intervalo mínimo (~60ms) nas re-renderizações de `_streamingBubble` para manter fluidez em respostas longas com tabelas/código, garantindo renderização final completa ao encerrar o turno.

**Definition of Done (DoD):**
- [x] Todos os elementos de `BR-01`–`BR-05` renderizam corretamente em tema Claro e tema Escuro, tanto no streaming quanto no histórico recarregado.
- [x] Botão **Copiar** nos blocos de código copia o texto cru exato e exibe feedback temporário *"Copiado"*.
- [x] Build WinUI 3 Release compila com 0 erros e 0 warnings.

**Review Notes:**
- *(Aguardando implementação)*

---

### TASK-04 — Automated BDD & Unit Tests for Base Text Rendering

- **Task ID:** `TASK-04`
- **Layer:** `Tests`
- **Status:** `verified`
- **Depends On:** `TASK-03`
- **Spec Reference:** `Scenario 1`–`Scenario 7` em `docs/specs/chat-text-rendering.md`

**Technical Design:**
Expandir `tests/AukaiCore.Tests/Program.cs` com a suíte `TestChatTextRenderingScenarios()` cobrindo:
- `Scenario 1`: H1–H6, negrito, itálico, negrito+itálico, tachado, código inline, preservação de `snake_case`, listas ordenadas (numeração real), aninhadas, checklists (`[ ]`/`[x]`), citações e linhas divisórias.
- `Scenario 2`: tabela válida com células contendo negrito/código/link web/referência de arquivo e fallback seguro em tabela incompleta/malformada.
- `Scenario 3`: blocos de código com linguagem e indentação preservada + `SyntaxHighlighter` para C#, Python, JSON, SQL, Bash (verificando reconstrução 100% fiel do código original e fallback para linguagem desconhecida).
- `Scenario 4` e `Scenario 5`: `[Doc](https://example.com)` e URL direta → `WebLink`; `[soul.md](file:///home/aukai/assistant/soul.md)` → `FileReference` sem URL; `[x](javascript:alert(1))` e `cmd:` → `Plain` inerte.
- `Scenario 6`: bloco de código ainda aberto durante streaming e sintaxe parcial degradam sem lançar exceções nem perder texto.
- Manter todos os 76 testes BDD existentes passando.

**Definition of Done (DoD):**
- [x] Todos os cenários BDD de `chat-text-rendering` e todos os 76 testes anteriores passam via `.\tests\verify-windows-app.ps1`.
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

- [x] Todos os cenários BDD em `docs/specs/chat-text-rendering.md` passaram.
- [x] Nenhum comportamento não intencional ou violação da spec foi introduzido.
- [x] Plano de verificação executado e aprovado.
- [x] `CHANGELOG.md` e documentação relevante atualizados.
- **Auditor Notes:** Auditoria independente da Etapa 4 (Stoat Framework v2.0.0) aprovada (`APPROVED`, `0` CRITICAL, `0` MAJOR). Aplicados ainda os 8 polimentos `MINOR-01`–`MINOR-08` (geração de turno + auto-scroll condicional no streaming, contraste WCAG AA em comentários Dark, `try/catch` no botão Copiar, `VerticalScrollMode = Disabled` nos `ScrollViewer` horizontais, `LineHeight` em H1/H2, URLs `<https://...>` e cobertura extra de SQL/Bash/XAML/pipes/esquemas inseguros). `verify-windows-app.ps1` aprovado com `0` warnings/erros e `101/101` testes BDD passando.
