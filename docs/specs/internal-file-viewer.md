# Internal File Reference Viewer

- **Slug:** `internal-file-viewer`
- **Status:** `done`
- **Depends On:** `docs/specs/chat-text-rendering.md`, `docs/specs/continuous-assistant-session.md`
- **Date:** `2026-12-30`
- **Owner:** `whitesnowlandme@gmail.com`

---

## 1. Context and Objective

Durante a conversa, o assistente frequentemente menciona arquivos do próprio ambiente de trabalho (como `soul.md`, `memory.md`, notas ou arquivos de código) usando referências internas. Na especificação anterior (`chat-text-rendering`), essas referências passaram a exibir apenas o rótulo limpo sem vazar caminhos técnicos do ambiente, porém ainda sem interação.

O objetivo desta especificação é permitir que o usuário clique nas referências a arquivos internos citadas na conversa para **visualizar seu conteúdo diretamente no aplicativo**, em modo somente leitura, com segurança e clareza — funcionando de forma transparente tanto para assistentes locais quanto remotos e evoluindo o comportamento de referências internas definido anteriormente em `chat-text-rendering`.

## 2. Scope

### In Scope
- Tornar clicáveis as referências válidas a arquivos internos do ambiente do assistente citadas nas mensagens da conversa (inclusive dentro de tabelas e no histórico recarregado), mantendo o rótulo limpo sem expor caminhos técnicos brutos.
- Ao acionar uma referência interna, buscar e exibir o conteúdo do arquivo diretamente no aplicativo (somente leitura), sem perder a conversa ativa nem o texto que o usuário esteja digitando.
- Apresentação adequada ao tipo de conteúdo textual:
  - **Markdown:** exibido formatado seguindo as mesmas regras de leitura do chat;
  - **Código-fonte e dados estruturados:** exibido em fonte monoespaçada com indentação preservada, destaque de sintaxe e destaque/posicionamento quando a referência indicar linhas específicas.
- Ações básicas no visualizador: copiar conteúdo, trocar para outro arquivo ao clicar em outra referência e fechar o visualizador.
- Proteção de segurança e confinamento ao ambiente autorizado do assistente, além de feedback claro para carregamento, arquivo inexistente, acesso negado, arquivo muito grande ou conteúdo binário não suportado.
- Consistência nos temas **Claro** e **Escuro** e funcionamento idêntico para assistentes locais e remotos.

### Out of Scope (Non-Goals)
- Edição, salvamento, criação, renomeação ou exclusão de arquivos pelo visualizador (somente leitura).
- Navegador ou árvore completa de diretórios do ambiente do assistente (escopo restrito às referências citadas nas mensagens).
- Visualização de arquivos binários ou mídia (imagens, áudio, vídeo, PDFs — tratados na especificação dedicada de *Media & Resources*).
- Abertura automática de arquivos do ambiente do assistente em programas externos do sistema operacional.
- Definição rígida de layout visual do visualizador (painel lateral, modal, proporções ou posicionamento dos controles — refinados iterativamente durante a implementação).
- Especificação técnica do mecanismo de leitura de arquivos na `aukai-runtime` (será especificada no repositório da runtime após aprovação deste contrato de comportamento).

## 3. Business Rules and Edge Cases

- **`[BR-01]` Identificação e Acionamento de Referências Internas:**
  - Referências a arquivos internos citadas em mensagens da conversa (como links `file://` ou caminhos relativos do ambiente do assistente) são apresentadas com o rótulo legível e aparência distinguível de links web externos, sem expor o caminho bruto do sistema.
  - Clicar na referência solicita o conteúdo do arquivo ao assistente conectado e abre o visualizador dentro do próprio aplicativo, sem abrir o navegador externo nem sair da conversa.
  - Links web (`http://` / `https://`) continuam abrindo no navegador padrão, e esquemas inseguros (`javascript:`, `cmd:`, `data:`, etc.) permanecem completamente inertes.
- **`[BR-02]` Visualização Somente Leitura Preservando a Conversa:**
  - O visualizador apresenta o nome do arquivo aberto, seu conteúdo em modo somente leitura (selecionável e copiável em qualquer tipo de arquivo, nunca editável), uma ação para **copiar** o texto completo (com confirmação visual breve) e uma forma clara de **fechar**.
  - Abrir, trocar de arquivo ou fechar o visualizador não limpa o histórico visível, não apaga o rascunho digitado pelo usuário e não interrompe respostas em andamento.
  - Se o usuário clicar em uma nova referência enquanto o visualizador já estiver aberto, o visualizador passa a exibir o novo arquivo selecionado.
- **`[BR-03]` Apresentação por Tipo de Conteúdo:**
  - **Documentos Markdown (ex.: `.md`):** renderizados visualmente com a mesma clareza do texto base do chat (títulos, listas, tabelas, blocos de código e links).
  - **Código-fonte e formatos estruturados (ex.: `.cs`, `.py`, `.js`, `.ts`, `.json`, `.yaml`, `.sql`, `.sh`, `.xml`, `.xaml`):** exibidos em fonte monoespaçada com indentação preservada e destaque de sintaxe; quando a referência apontar para uma linha ou intervalo (ex.: `#L10` ou `#L10-L20`), o visualizador destaca e posiciona a leitura no trecho indicado.
  - **Texto comum (ex.: `.txt`, `.log` ou sem extensão):** exibido em texto simples legível.
  - Referências internas clicadas dentro de um documento Markdown aberto no visualizador seguem a mesma regra e abrem o arquivo referenciado.
- **`[BR-04]` Confinamento de Segurança:**
  - Somente arquivos localizados dentro da área autorizada do ambiente do assistente podem ser visualizados.
  - Qualquer referência que tente acessar caminhos fora dessa área (como arquivos do sistema operacional ou travessia de diretórios) é bloqueada e exibe aviso claro de acesso não permitido, sem expor detalhes internos do servidor.
- **`[BR-05]` Estados de Carregamento e Falhas Recuperáveis:**
  - Durante a busca do arquivo, o visualizador indica carregamento sem congelar o aplicativo (permitindo fechar ou escolher outro arquivo).
  - Quando o arquivo não existe mais, não tem permissão de acesso, excede o limite seguro de tamanho, é um arquivo binário não suportado ou o assistente está temporariamente indisponível, o visualizador exibe mensagem clara em português explicando a situação e permite fechar ou tentar novamente sem afetar a conversa.
- **`[BR-06]` Histórico, Temas e Assistentes Locais ou Remotos:**
  - Referências internas funcionam igualmente em mensagens recém-chegadas, mensagens recarregadas ao reabrir o app e lotes antigos carregados pelo histórico paginado.
  - O visualizador acompanha os temas **Claro** e **Escuro** mantendo contraste legível.
  - O comportamento é idêntico esteja o assistente rodando localmente ou em uma máquina remota.

## 4. Non-Functional Requirements and Constraints

- **Somente Leitura e Confinamento:** nenhuma ação do visualizador pode modificar arquivos do ambiente, executar código embutido ou ler fora do espaço autorizado do assistente.
- **Responsividade e Proteção de Tamanho:** o carregamento e a renderização de arquivos não podem travar a janela; arquivos muito grandes devem ser recusados de forma limpa antes de comprometer o desempenho.
- **Linguagem Simples (pt-BR):** mensagens de estado, erros e ações do visualizador devem ser compreensíveis para qualquer usuário, sem expor erros técnicos crus.
- **Portabilidade de Contrato:** este comportamento estabelece o padrão a ser replicado nas demais interfaces clientes (como `aukai-macos`).
- **Liberdade de Interface:** o contrato define o fluxo e as garantias ao usuário sem engessar o formato visual do visualizador (painel lateral, modal ou proporções), que pode evoluir iterativamente durante a implementação.

## 5. Acceptance Criteria (BDD / Gherkin)

- **Scenario 1 (Open Markdown File Referenced in Chat):**
  - **Given** o usuário está conectado ao assistente e recebe uma mensagem com referência interna a um arquivo Markdown existente (ex.: `soul.md`)
  - **When** o usuário clica na referência do arquivo
  - **Then** o visualizador abre dentro do aplicativo preservando a conversa, exibe o nome do arquivo e o conteúdo Markdown formatado em modo somente leitura e permite selecionar ou copiar o conteúdo

- **Scenario 2 (Open Code File With Syntax Highlighting and Line Reference):**
  - **Given** o assistente cita um arquivo de código com indicação de trecho de linhas (ex.: `script.py#L10-L20`)
  - **When** o usuário clica na referência
  - **Then** o visualizador exibe o arquivo em fonte monoespaçada com destaque de sintaxe, indentação preservada e foco/destaque no intervalo de linhas indicado

- **Scenario 3 (Switch File and Close Without Losing Chat State):**
  - **Given** o usuário está com um arquivo aberto no visualizador e tem um rascunho digitado no campo de mensagem
  - **When** o usuário clica em uma segunda referência de arquivo e depois fecha o visualizador
  - **Then** o visualizador troca imediatamente para o segundo arquivo e, ao fechar, a conversa e o rascunho digitado permanecem intactos

- **Scenario 4 (Missing or Removed File):**
  - **Given** uma mensagem cita um arquivo interno que não existe ou foi removido posteriormente
  - **When** o usuário clica na referência
  - **Then** o visualizador informa em português claro que o arquivo não foi encontrado, sem travar a interface nem afetar a conversa

- **Scenario 5 (Access Outside Authorized Assistant Area Blocked):**
  - **Given** uma mensagem contém uma referência apontando para fora da área autorizada do assistente (ex.: caminho do sistema operacional ou travessia `../`)
  - **When** o usuário clica nessa referência
  - **Then** o acesso é recusado e o visualizador informa que o arquivo não está disponível para visualização, sem vazar caminhos internos nem detalhes do sistema

- **Scenario 6 (Binary or Oversized File):**
  - **Given** uma mensagem referencia um arquivo binário não textual ou um arquivo acima do limite seguro de leitura
  - **When** o usuário clica nessa referência
  - **Then** o visualizador exibe aviso claro de que o arquivo não pode ser visualizado diretamente, mantendo o aplicativo responsivo

- **Scenario 7 (History Messages, Light/Dark Themes and Remote Consistency):**
  - **Given** o usuário rola o histórico para carregar mensagens anteriores contendo referências internas e alterna entre os temas Claro e Escuro
  - **When** o usuário abre uma referência interna de uma mensagem antiga
  - **Then** o arquivo abre normalmente com contraste legível no tema ativo, seguindo o mesmo fluxo tanto em assistente local quanto remoto

- **Scenario 8 (Web Links and Unsafe Schemes Preserved):**
  - **Given** uma mensagem mistura uma referência interna, um link web (`https://...`) e um esquema inseguro (ex.: `javascript:...`)
  - **When** a mensagem é renderizada e o usuário interage com ela
  - **Then** a referência interna abre no visualizador do app, o link web abre no navegador padrão e o esquema inseguro permanece inerte

## 6. Decisions and References

### Product Decisions Recorded in This Draft
- **Evolução controlada de `chat-text-rendering` (`BR-04`):** referências internas deixam de ser inertes para abrir no visualizador integrado, mantendo links web externos e bloqueio de esquemas inseguros inalterados.
- **Escopo estritamente somente leitura:** focado em consultar arquivos citados pelo assistente (como memória, identidade, notas e código), deixando edição, navegação de pastas e mídia binária fora desta entrega.
- **Contrato de comportamento primeiro:** o comportamento do usuário é fechado aqui na interface antes de especificar o suporte técnico correspondente na `aukai-runtime`.
- **Liberdade de layout:** o formato visual (ex.: painel lateral junto à conversa vs. modal) será definido na etapa de planejamento e refinado visualmente na implementação.

### References
- Contrato de renderização de texto base: [`docs/specs/chat-text-rendering.md`](chat-text-rendering.md)
- Contrato de sessão contínua e histórico: [`docs/specs/continuous-assistant-session.md`](continuous-assistant-session.md)
- Contrato agnóstico de interfaces: `whitesnowland/aukai:wiki/interfaces.md`
