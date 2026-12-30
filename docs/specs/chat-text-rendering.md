# Chat Base Text & Markdown Rendering

- **Slug:** `chat-text-rendering`
- **Status:** `done`
- **Depends On:** `docs/specs/windows-interface.md`, `docs/specs/continuous-assistant-session.md`
- **Date:** `2026-12-30`
- **Owner:** `whitesnowlandme@gmail.com`

---

## 1. Context and Objective

Atualmente, a área de conversa do cliente exibe apenas um subconjunto mínimo de Markdown (parágrafos, títulos simples, negrito/itálico, listas simples e blocos de código sem destaque nem cópia). Como consequência, tabelas aparecem como texto bruto, links web não são clicáveis, referências internas como `[soul.md](file:///...)` vazam caminhos técnicos do container e blocos de código exigem seleção manual para copiar.

O objetivo desta especificação é definir o contrato de renderização completa do **texto base** das mensagens de chat (primeira parte do suporte de mensagens do cliente, separada da futura especificação de **mídia e recursos**), garantindo leitura confortável, interação segura com links e código, suporte consistente aos temas Claro e Escuro e fidelidade tanto no streaming em tempo real quanto no histórico recarregado.

## 2. Scope

### In Scope
- Renderização completa de elementos de **texto base** (Markdown) nas mensagens da conversa:
  - parágrafos, quebras de linha e seleção livre de texto;
  - títulos (níveis 1 a 6);
  - formatação inline: **negrito**, *itálico*, ***negrito + itálico***, ~~tachado~~ e `código inline`;
  - listas não ordenadas, listas ordenadas (com numeração preservada), listas aninhadas e checklists (`[ ]` / `[x]`);
  - citações em bloco (*blockquotes*) e linhas divisórias horizontais;
  - tabelas estruturadas com cabeçalho, formatação inline nas células e rolagem horizontal quando excederem a largura do balão;
  - blocos de código cercados com fonte monoespaçada, rótulo da linguagem (quando informado), destaque de sintaxe (*syntax highlighting*), rolagem horizontal e botão **Copiar** com feedback visual breve.
- Tratamento diferenciado de links:
  - links web (`http://` / `https://`) clicáveis abrindo no navegador padrão;
  - referências internas/locais (como `file://...` ou caminhos de arquivo do container) exibidas apenas pelo rótulo legível em estilo neutro **não clicável**, sem expor a URL interna.
- Consistência visual nos temas **Claro** e **Escuro**, tanto durante o streaming progressivo quanto ao carregar mensagens do histórico.
- Degradação segura para Markdown incompleto ou malformado sem travar a interface nem ocultar texto.

### Out of Scope (Non-Goals)
- Renderização e envio de **mídia e recursos** (`image`, `audio`, `resource`, `resource_link`, anexos de imagem/áudio/arquivo — serão tratados na especificação dedicada de *Media & Resources*).
- Visualização ou abertura de arquivos internos do ambiente do assistente ao clicar em nomes de arquivos citados na conversa.
- Exibição de chamadas de ferramentas (*tool calls* / *diffs* / saída de terminal), planos (*plan*) ou raciocínio oculto (*reasoning*).
- Controles de sessão como cancelar resposta no meio, seletor de modelo/modo ou comandos `/` (*slash commands*).
- Renderização de equações matemáticas (LaTeX) ou diagramas interativos customizados.

## 3. Business Rules and Edge Cases

- **`[BR-01]` Elementos Estruturais e Inline de Texto Base:** As mensagens do assistente renderizam visualmente:
  - títulos (níveis 1 a 6) com hierarquia clara de tamanho e peso;
  - parágrafos legíveis com seleção de texto habilitada;
  - **negrito**, *itálico*, ***negrito e itálico***, ~~tachado~~ e `código inline`;
  - listas não ordenadas, listas ordenadas mantendo a numeração real, itens aninhados e checklists (`[ ]` desmarcado / `[x]` marcado);
  - citações em bloco (*blockquotes*) com barra visual lateral e suporte a formatação inline interna;
  - linhas divisórias horizontais separando seções.
- **`[BR-02]` Tabelas Estruturadas e Responsivas:**
  - Tabelas Markdown válidas são exibidas em grade estruturada com cabeçalho diferenciado e linhas separadas com boa legibilidade.
  - Células suportam formatação inline (negrito, itálico, tachado, código inline e links conforme `BR-04`).
  - Quando a tabela for mais larga que o balão da mensagem, oferece rolagem horizontal dentro do próprio bloco da tabela sem cortar colunas nem alargar o balão além do limite da conversa.
- **`[BR-03]` Blocos de Código com Syntax Highlighting e Botão Copiar:**
  - Blocos de código cercados preservam indentação e quebras de linha em fonte monoespaçada, com rolagem horizontal para linhas longas.
  - Quando a linguagem for informada no bloco (ex.: `csharp`, `python`, `json`, `bash`, `sql`, `javascript`, `yaml`), o bloco exibe o rótulo da linguagem de forma discreta e aplica destaque de sintaxe (*syntax highlighting*) adaptado aos temas Claro e Escuro.
  - Todo bloco de código oferece uma ação **Copiar** que copia exatamente o texto cru do código para a área de transferência do sistema e exibe confirmação visual breve (ex.: *"Copiado"*), retornando ao estado normal em seguida.
- **`[BR-04]` Links Web Clicáveis vs. Referências Internas Não Clicáveis:**
  - Links com esquema `http://` ou `https://` (em formato `[rótulo](url)` ou URL direta no texto) são apresentados como links clicáveis e abrem no navegador padrão do usuário ao serem clicados.
  - Links ou referências com esquema `file://` ou caminhos locais/relativos (ex.: `[soul.md](file:///home/aukai/assistant/soul.md)`) **não** são clicáveis e **não** exibem o caminho bruto `file:///...`: exibem apenas o rótulo limpo (ex.: `soul.md`) em destaque neutro, sem simular aparência de link clicável.
  - Esquemas inseguros ou não suportados (ex.: `javascript:`, `cmd:`) nunca são executados nem tornados clicáveis.
- **`[BR-05]` Consistência Entre Streaming, Histórico e Temas:**
  - A renderização completa de texto base aplica-se igualmente durante o streaming da resposta, ao concluir a resposta e ao carregar mensagens do histórico (incluindo lotes paginados ao rolar para cima).
  - Ao alternar entre tema Claro e tema Escuro, cores de texto, links, tabelas, citações e destaque de sintaxe mantêm contraste legível.
- **`[BR-06]` Exclusão de Conteúdo Interno:** Eventos de raciocínio oculto (*reasoning*) e chamadas/atualizações técnicas de ferramentas (*tool calls*) continuam não sendo exibidos na conversa.
- **`[BR-07]` Degradação Segura para Conteúdo Parcial ou Malformado:** Se uma mensagem contiver Markdown incompleto (como um bloco de código ainda aberto durante o streaming ou uma tabela malformada), o cliente renderiza o texto de forma legível sem travar, sem lançar erros visíveis e sem omitir conteúdo.

## 4. Non-Functional Requirements and Constraints

- **Segurança em Links:** Apenas URLs explícitas `http://` e `https://` podem ser abertas externamente no navegador padrão; qualquer outro esquema deve ser tratado como texto inerte.
- **Legibilidade e Contraste:** Todos os blocos (código, syntax highlighting, tabelas, citações, links e rótulos neutros) devem manter contraste adequado tanto no tema Claro quanto no tema Escuro.
- **Fluidez Durante Streaming:** Atualizar a renderização enquanto os chunks chegam em tempo real não pode congelar a janela nem impedir o usuário de rolar ou ler a resposta.
- **Portabilidade de Contrato:** As regras definidas aqui estabelecem o padrão de texto base a ser replicado posteriormente nas demais interfaces clientes do ecossistema (como `aukai-macos`).

## 5. Acceptance Criteria (BDD / Gherkin)

- **Scenario 1 (Core Text Elements — Headings, Emphasis, Lists, Checklists, Blockquotes and Dividers):**
  - **Given** o usuário está conectado ao assistente em uma conversa ativa
  - **When** o assistente responde com títulos, **negrito**, *itálico*, ~~tachado~~, `código inline`, listas ordenadas/não ordenadas/aninhadas, checklists (`[ ]` e `[x]`), uma citação (`>`) e uma linha divisória (`---`)
  - **Then** todos os elementos são renderizados com formatação visual clara e texto selecionável, preservando a numeração real das listas ordenadas

- **Scenario 2 (Markdown Tables with Inline Formatting and Horizontal Overflow):**
  - **Given** o assistente envia uma resposta contendo uma tabela Markdown com cabeçalho, múltiplas colunas e formatação inline nas células
  - **When** a mensagem é renderizada na conversa
  - **Then** a tabela é exibida em grade estruturada com cabeçalho destacado, formatação inline aplicada nas células e rolagem horizontal quando exceder a largura do balão, sem quebrar o layout do chat

- **Scenario 3 (Code Blocks — Syntax Highlighting and Copy Button):**
  - **Given** o assistente responde com um bloco de código cercado indicando a linguagem (ex.: `python` ou `csharp`)
  - **When** o bloco é exibido e o usuário clica no botão **Copiar**
  - **Then** o bloco exibe o rótulo da linguagem, aplica destaque de sintaxe legível no tema ativo, copia exatamente o código cru para a área de transferência e mostra confirmação visual breve (*"Copiado"*)

- **Scenario 4 (Clickable Web Links vs. Non-Clickable Internal File References):**
  - **Given** o assistente responde contendo um link web `[Documentação](https://example.com)` e uma referência interna `[soul.md](file:///home/aukai/assistant/soul.md)`
  - **When** a mensagem é exibida na conversa
  - **Then** `Documentação` é exibido como link clicável que abre `https://example.com` no navegador padrão, enquanto `soul.md` é exibido apenas pelo rótulo limpo em destaque neutro **sem** link clicável e **sem** expor `file:///home/aukai/assistant/soul.md`

- **Scenario 5 (Unsafe Link Schemes Ignored):**
  - **Given** uma mensagem contém um link com esquema não permitido (ex.: `[teste](javascript:alert(1))`)
  - **When** a mensagem é renderizada
  - **Then** o conteúdo não é clicável e nenhuma ação externa é executada

- **Scenario 6 (Streaming Stability and Malformed/Incomplete Markdown Fallback):**
  - **Given** o assistente está enviando uma resposta em streaming contendo um bloco de código ou tabela ainda incompleto
  - **When** os chunks parciais chegam e depois o bloco é fechado
  - **Then** a interface permanece responsiva sem travar nem esconder texto parcial e renderiza o bloco completo corretamente assim que a mensagem termina

- **Scenario 7 (History Reload and Light/Dark Theme Consistency):**
  - **Given** uma conversa anterior contém tabelas, links web, referências internas, citações e blocos de código
  - **When** o usuário reabre o cliente (carregando o histórico) ou alterna entre os temas Claro e Escuro
  - **Then** todos os elementos de texto base são renderizados com as mesmas regras e com contraste legível em ambos os temas, mantendo *tool calls* e *reasoning* ocultos

## 6. Decisions and References

### Product Decisions Recorded in This Draft
- **Divisão do contrato de mensagens em duas etapas:** esta primeira especificação cobre exclusivamente o **texto base (Markdown)** das mensagens; recursos multimídia e anexos (`image`, `audio`, `resource`, `resource_link`) serão especificados na sequência em contrato próprio de *Media & Resources*.
- **Exclusão explícita de *tool calls* e *reasoning*:** mantidos fora da exibição do chat conforme decisão de produto.
- **Sem "falso link" para arquivos internos:** referências `file://` exibem apenas o nome limpo sem aparência clicável até que exista uma futura feature dedicada de visualização de arquivos internos no chat.

### References
- Contrato base da interface Windows: [`docs/specs/windows-interface.md`](windows-interface.md)
- Contrato de sessão contínua e paginação: [`docs/specs/continuous-assistant-session.md`](continuous-assistant-session.md)
- Documentação da comunicação ACP: `whitesnowland/aukai:wiki/comunicacao-acp.md`
