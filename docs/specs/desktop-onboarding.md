# Desktop Onboarding

- **Slug:** `desktop-onboarding`
- **Status:** `done`
- **Depends On:** `docs/specs/windows-interface.md`
- **Date:** `2026-12-29`
- **Owner:** `whitesnowlandme@gmail.com`

---

## 1. Context and Objective

Ao abrir o aplicativo **desktop** do **Aukai** pela primeira vez no Windows, o usuário pode estar em situações diferentes: já ter o assistente rodando localmente, querer conectar-se pela rede ou precisar configurar um ambiente novo neste computador.

O objetivo desta especificação é definir o **fluxo de onboarding** do app desktop Windows, organizando a entrada inicial entre **ambiente local**, **rede** (escopo futuro) e **configuração de um novo ambiente** — garantindo que, na preparação de uma máquina nova, as runtimes necessárias (**WSL** e **Docker**) sejam verificadas e instaladas na ordem correta sempre sob comando explícito do usuário e com total clareza sobre o que será feito.

## 2. Scope

### In Scope
- Fluxo de entrada do onboarding desktop contemplando a identificação de um ambiente **local** já em execução e o direcionamento para **configurar um novo ambiente** (mantendo o caminho de **rede** previsto na arquitetura do fluxo, sem exigir implementação dele agora).
- Fluxo de configuração de um novo ambiente Windows:
  - verificação das runtimes necessárias na ordem correta (**1. WSL** → **2. Docker Desktop**) e da disponibilidade do **`winget`**;
  - execução individual de cada etapa acionada explicitamente pelo usuário (com duas opções para o Docker: **site oficial** e **`winget`**);
  - opção de **executar tudo** na ordem correta mediante confirmação explícita informando que vários pacotes serão baixados;
  - cancelamento, tratamento claro de falhas/indisponibilidade do `winget`, revalidação do ambiente sem reiniciar o app e avanço explícito quando o ambiente estiver pronto.

### Out of Scope (Non-Goals)
- Implementação da busca/scan de assistentes na rede ou conexão remota (fica para especificação dedicada; esta spec não obriga nem restringe como a interface apresenta esse caminho enquanto não estiver implementado).
- Desenho detalhado de telas, posicionamento de botões ou estilo visual (definidos e ajustados iterativamente durante a implementação da interface).
- Instalação headless em **VPS ou servidores sem interface gráfica** (que terá fluxo próprio via script ou pacote).
- Execução totalmente automatizada de instalações ou avanços de etapa sem acionamento do usuário.
- Preparo da imagem/container do Aukai após as runtimes locais estarem prontas (coberto em `docs/specs/windows-interface.md`).
- Tratamento antecipado de interações específicas do instalador do WSL (como configuração de senha/usuário), a serem avaliadas nos testes práticos.
- Onboarding específico do app desktop macOS (será especificado em `aukai-macos`).

## 3. Business Rules and Edge Cases

- **`[BR-01]` Caminhos do Fluxo de Onboarding:** Ao iniciar o app desktop, o fluxo considera três caminhos possíveis: **local** (container do assistente já rodando neste computador), **rede** (escopo futuro) e **configuração de um novo ambiente**.
  - Se um ambiente local já estiver rodando e pronto, o fluxo identifica-o e oferece a opção de conectar-se a ele (**sem conectar automaticamente**).
  - Quando o usuário precisa configurar uma nova máquina, o fluxo não inicia instalações automaticamente: aguarda a escolha explícita do usuário para entrar na configuração do novo ambiente.
- **`[BR-02]` Controle Explícito do Usuário em Cada Etapa:** Nenhuma instalação, download ou avanço para a etapa seguinte acontece de forma totalmente automatizada. O usuário sempre aciona cada etapa e decide quando avançar.
- **`[BR-03]` Verificação e Ordem das Runtimes no Novo Ambiente:** Ao entrar na configuração de um novo ambiente Windows, o fluxo verifica o que já está pronto ou pendente e organiza a preparação na ordem correta:
  1. **WSL**;
  2. **Docker Desktop**.
  - Para cada etapa, fica claro para o usuário qual é o estado atual e o que será feito ao executá-la.
- **`[BR-04]` Execução Individual e Opções para Obter o Docker:**
  - Cada dependência pendente pode ser executada individualmente pelo usuário.
  - Para o **Docker Desktop**, o fluxo oferece duas formas claras:
    - encaminhar o usuário ao **site oficial** para baixar manualmente;
    - baixar e instalar via **`winget`**.
  - Caso o **`winget`** não esteja disponível no ambiente, o fluxo informa essa limitação com clareza e mantém o caminho pelo **site oficial** disponível.
- **`[BR-05]` Execução Completa ("Executar tudo") com Confirmação:** O fluxo oferece a opção de executar todas as etapas pendentes na ordem correta (**WSL** → **Docker Desktop**), porém **sempre** exige confirmação prévia do usuário com aviso explícito de que vários pacotes serão baixados (ex.: *"Tem certeza que deseja executar tudo? Vários pacotes serão baixados."*). Se o usuário cancelar a confirmação, nada é executado.
- **`[BR-06]` Andamento, Cancelamento e Falhas Recuperáveis:** Durante qualquer instalação (individual ou completa), o fluxo informa o andamento em linguagem clara, permite **cancelar** e, em caso de falha ou recusa de permissão do sistema, explica o ocorrido sem travar e permite tentar novamente ou recorrer ao download manual pelo site oficial.
- **`[BR-07]` Revalidação, Preservação de Estado e Próximo Passo (Reiniciar vs. Criar Assistente):** Enquanto ainda houver dependências pendentes, o usuário pode revalidar o ambiente sem reiniciar o aplicativo. Quando todas as runtimes necessárias estiverem prontas:
  - **se houve instalação de dependências nesta sessão:** o fluxo marca a configuração como concluída, desabilita novas verificações desnecessárias, disponibiliza a ação explícita para **reiniciar o computador** (com confirmação prévia) e preserva esse estado se o usuário voltar à tela inicial e retornar antes de reiniciar;
  - **se o computador já possuía WSL e Docker prontos sem precisar instalar nesta sessão:** o fluxo não exige reinicialização e disponibiliza a ação explícita para **criar o novo assistente** diretamente.

## 4. Non-Functional Requirements and Constraints

- **Transparência:** Antes de qualquer download ou instalação, o usuário deve entender claramente o que será baixado ou executado.
- **Linguagem Simples (pt-BR):** Estados, confirmações e erros devem ser compreensíveis para usuários não técnicos, sem depender de leitura de logs brutos.
- **Responsividade:** A checagem do ambiente e a execução das instalações não podem travar o aplicativo.
- **Liberdade de Interface:** O contrato restringe apenas o fluxo e as garantias ao usuário, mantendo liberdade para iterar o layout e os controles visuais durante a implementação.

## 5. Acceptance Criteria (BDD / Gherkin)

- **Scenario 1 (Local Environment Already Running — Explicit Connect):**
  - **Given** o app desktop é aberto e já existe um container do assistente rodando localmente
  - **When** o fluxo inicial verifica o ambiente local
  - **Then** o fluxo identifica o ambiente local disponível e oferece a opção de conectar-se a ele sem conectar automaticamente nem exigir configuração de novo ambiente

- **Scenario 2 (Entry Flow Without Running Local Environment):**
  - **Given** o app desktop é aberto e não há container do assistente rodando localmente
  - **When** o onboarding inicia
  - **Then** o usuário pode escolher configurar um novo ambiente (sem que nenhum download ou instalação comece automaticamente)

- **Scenario 3 (New Environment — Ordered Check of WSL and Docker):**
  - **Given** o usuário escolhe configurar um novo ambiente em um Windows sem WSL e sem Docker Desktop instalados, com `winget` disponível
  - **When** a verificação do ambiente termina
  - **Then** o fluxo apresenta o estado das dependências na ordem correta (**WSL** → **Docker Desktop**), explica o que cada ação faz e permite executar individualmente (com **site oficial** e **`winget`** para o Docker) ou acionar **executar tudo**

- **Scenario 4 (Manual Step-by-Step Execution):**
  - **Given** o usuário está na configuração de um novo ambiente com WSL e Docker pendentes
  - **When** o usuário aciona apenas a etapa do **WSL**
  - **Then** apenas essa etapa é executada e a etapa seguinte não é disparada automaticamente sem nova ação do usuário

- **Scenario 5 (Docker via Official Website or `winget`):**
  - **Given** o Docker Desktop está pendente na configuração de um novo ambiente
  - **When** o usuário escolhe o caminho do **site oficial** ou o caminho via **`winget`**
  - **Then** o caminho do site oficial direciona o usuário à página oficial de download do Docker, enquanto o caminho via `winget` inicia a instalação informando o andamento e permitindo cancelar

- **Scenario 6 ("Executar tudo" Confirmation — Cancel and Confirm):**
  - **Given** existem dependências pendentes na configuração de um novo ambiente
  - **When** o usuário aciona **executar tudo**
  - **Then** o fluxo solicita confirmação avisando claramente que vários pacotes serão baixados — cancelando sem executar nada em caso de recusa, ou executando **WSL** → **Docker Desktop** na ordem correta após confirmação

- **Scenario 7 (`winget` Unavailable or Execution Failure):**
  - **Given** o `winget` não está disponível no sistema, ou uma instalação falha, é cancelada ou tem permissão negada
  - **When** a etapa é verificada ou interrompida
  - **Then** o fluxo informa o impedimento em português claro, não trava e mantém disponível a tentativa novamente e o download manual pelo site oficial do Docker

- **Scenario 8 (Revalidation, State Preservation and Explicit Reboot):**
  - **Given** as dependências necessárias foram instaladas enquanto o aplicativo permanecia aberto
  - **When** a verificação confirma que todas as runtimes estão instaladas (mesmo se o usuário voltar à tela inicial e retornar para a tela de configuração)
  - **Then** o fluxo reconhece o ambiente como concluído sem precisar reiniciar o app, desabilita **Verificar novamente**, mantém o estado preservado ao navegar de volta e disponibiliza a ação explícita para **reiniciar o computador**

## 6. Decisions and References

### Product Decisions Recorded in This Draft
- **Nome da spec (`desktop-onboarding`):** reflete o fluxo de primeira abertura do app desktop (local, rede como escopo futuro, e configuração de um novo ambiente), mantendo instalação headless de **VPS** fora de escopo.
- **Foco em fluxo, não em layout:** a spec não engessa posicionamento de controles nem exige exibir/ocultar o atalho de rede enquanto o scan em rede estiver fora de escopo; a interface será refinada iterativamente na implementação.
- **Zero automação forçada:** cada etapa (e o avanço) exige ação explícita do usuário; **executar tudo** exige confirmação prévia avisando que vários pacotes serão baixados.
- **Ordem e opções do novo ambiente:** **1. WSL** → **2. Docker Desktop** (**site oficial** e **`winget`**).
- **Iteração pós-teste prático:** eventuais interações do instalador do WSL (como criação de usuário/senha) serão ajustadas após os testes reais.

### References
- Contrato base da interface Windows: [`docs/specs/windows-interface.md`](windows-interface.md)
- Contrato agnóstico de interfaces do ecossistema: `whitesnowland/aukai:wiki/interfaces.md`
