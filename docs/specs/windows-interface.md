# Windows Assistant Interface

- **Slug:** `windows-interface`
- **Status:** `done`
- **Depends On:** `whitesnowland/aukai-core@v0.1.0:docs/specs/personal-assistant-core.md`
- **Date:** `2026-12-28`
- **Owner:** `whitesnowlandme@gmail.com`

---

## 1. Context and Objective

Para usar o assistente pessoal **Aukai** no Windows hoje, o usuário precisa operar comandos manuais em terminal para preparar o ambiente, autenticar-se e iniciar a conversa. Isso cria atrito elevado e expõe detalhes de infraestrutura que deveriam ser invisíveis no uso diário.

Esta especificação define o **contrato comportamental puro** da primeira interface do Aukai para **Windows** — descrevendo exclusivamente o que o usuário vê, decide e vivencia do momento em que abre a aplicação até o encerramento da sessão, sem prescrever arquitetura interna, protocolos de transporte ou tecnologia de interface.

O objetivo é oferecer uma experiência sem configuração manual que:
- descubra automaticamente assistentes já disponíveis (neste computador ou na rede privada do usuário);
- verifique e prepare o ambiente local automaticamente quando o usuário optar por rodar neste computador (partindo da premissa de Docker Desktop já instalado);
- conduza o login oficial no Antigravity de forma simples e segura;
- entregue uma conversa clara em texto/Markdown preservando persona e memórias entre sessões.

Por ser o ponto mais próximo da jornada real do usuário, este contrato também estabelece a referência comportamental a partir da qual serão derivadas as especificações de suporte nas demais camadas do ecossistema.

## 2. Scope

### In Scope
- Descoberta silenciosa inicial de assistentes disponíveis neste computador e na rede privada do usuário.
- Jornada completa dos 8 cenários de conexão da interface (primeira execução em ambiente limpo, primeira execução com assistente na rede privada, assistente aguardando login, múltiplos assistentes disponíveis, uso diário direto, assistente padrão offline, múltiplas interfaces simultâneas e encerramento limpo).
- Verificação automática do ambiente local no Windows (assumindo Docker Desktop instalado), incluindo tentativa automática de iniciar o Docker Desktop caso esteja fechado/parado, com opções de cancelar e tentar novamente.
- Preparação automática do assistente na primeira execução local com progresso em etapas simples em linguagem humana (`Verificando ambiente` → `Preparando assistente` → `Conectando`) e detalhes técnicos recolhidos por padrão (expansíveis sob demanda ou em erro).
- Fluxo guiado para o login oficial no Antigravity pela própria interface quando o assistente selecionado ainda não estiver autenticado, sem ler, exibir ou armazenar credenciais/tokens.
- Experiência de conversa em texto com renderização de Markdown, onboarding mínimo na primeira conversa (apenas o nome da persona) e retomada automática de persona e memórias nas sessões seguintes.
- Barra superior essencial durante o uso regular com indicador de estado/assistente ativo e controles para **trocar/re-escanear assistente**, **reiniciar sessão** e **atualizar assistente** (preservando persona, memórias e autenticação).

### Out of Scope (Non-Goals)
- Instalação automática do Docker Desktop ou do WSL2 pela interface (esta versão assume que o Docker Desktop já está instalado no Windows e apenas diagnostica e tenta iniciá-lo quando parado).
- Controle visual dedicado para iniciar nova conversa ou limpar histórico/contexto fora do fluxo padrão de sessão.
- Seletor visual de níveis de autonomia/permissões (`Autônomo` / `Balanceado` / `Restrito`) ou fluxo gráfico próprio de aprovação de ações na interface.
- Tela ou editor visual dedicado para consultar ou editar persona (`soul.md`) e arquivos de memória fora da conversa natural.
- Recursos multimídia avançados (voz, anexos, geração visual interativa customizada) além de texto e Markdown.
- Escolha de tecnologia visual, empacotamento, protocolos internos de comunicação ou detalhes de implementação de servidor/container (tratados na etapa de Engenharia e nos contratos das camadas subjacentes).
- Interceptação, armazenamento ou exibição de tokens OAuth, senhas ou credenciais do usuário pela interface.

## 3. Business Rules and Edge Cases

- **`[BR-01]` Descoberta Silenciosa na Abertura:** Ao ser aberta, a interface realiza uma verificação silenciosa e breve (~2 segundos) para identificar assistentes disponíveis neste computador e na rede privada do usuário.
  - Se já houver um assistente padrão salvo, online e autenticado, a interface conecta-se diretamente à conversa sem exibir telas intermediárias.
  - Se não houver assistente padrão salvo e nenhum assistente for encontrado, a interface apresenta duas escolhas claras: **Iniciar neste computador** ou **Conectar a outro dispositivo**.
- **`[BR-02]` Prioridade ao Assistente Disponível na Rede sem Forçar Ambiente Local:** Quando não há assistente padrão salvo e um assistente já está disponível e autenticado na rede privada, a interface destaca a opção direta de **Conectar** a ele **sem** iniciar nem preparar o ambiente local automaticamente. Uma opção discreta permanece acessível caso o usuário prefira iniciar neste computador ou informar outro endereço.
- **`[BR-03]` Verificação do Ambiente Local e Inicialização Automática do Docker Desktop:** Quando o usuário escolhe iniciar neste computador (ou quando a interface reconecta a um assistente padrão local), ela verifica se o ambiente local está pronto para receber o assistente:
  - Se o Docker Desktop estiver instalado, porém fechado/parado, a interface tenta iniciá-lo automaticamente e aguarda até ficar operacional, informando o estado atual e oferecendo os botões **Cancelar** e **Tentar novamente**.
  - Se a inicialização do Docker Desktop falhar, exceder o tempo limite ou se o Docker Desktop não for encontrado instalado, a interface exibe mensagem clara em linguagem humana explicando o impedimento e oferece **Tentar novamente** ou voltar para **Conectar a outro dispositivo**.
- **`[BR-04]` Preparação Automática com Progresso em Linguagem Humana:** Quando o ambiente local está operacional mas o assistente ainda não está preparado (primeira execução ou atualização), a interface realiza todo o preparo automaticamente sem exigir comandos manuais do usuário, exibindo etapas claras e sequenciais: **`Verificando ambiente`** → **`Preparando assistente`** → **`Conectando`**. Detalhes técnicos ficam recolhidos por padrão, podendo ser expandidos voluntariamente pelo usuário ou apresentados para diagnóstico em caso de erro.
- **`[BR-05]` Múltiplos Assistentes e Fallback quando Offline:**
  - Quando mais de um assistente é encontrado na descoberta (por exemplo, um local e um na rede privada), a interface lista todos indicando claramente a origem (`Local` ou `Rede privada`) e o estado (`Pronto` ou `Login necessário`), conectando-se ao escolhido e salvando-o como padrão.
  - Quando o assistente padrão salvo está indisponível ao abrir, a interface informa o estado offline sem travar e oferece três opções explícitas: **Tentar novamente**, **Procurar outro assistente** ou **Iniciar neste computador**.
- **`[BR-06]` Autenticação Oficial Guiada sem Captura de Credenciais:** Quando um assistente encontrado (local ou na rede privada) ainda não está autenticado, a interface exibe o indicador **`Login necessário`** e a ação **Fazer Login no Antigravity**. Ao acionar:
  - a interface inicia o fluxo oficial de login do assistente, abre (ou oferece abrir) o navegador padrão do usuário para autenticação e disponibiliza um passo simples para concluir a autorização;
  - concluída a autenticação com sucesso, a interface entra automaticamente na conversa e salva o assistente como padrão;
  - se o usuário cancelar ou o login falhar, a interface permite tentar novamente sem corromper o ambiente nem perder dados;
  - a interface **nunca** armazena, registra em logs nem exibe tokens ou credenciais de acesso.
- **`[BR-07]` Conversa em Texto/Markdown e Onboarding Mínimo:** Conectada a um assistente autenticado, a interface exibe uma área de conversa em texto com renderização legível de Markdown (incluindo listas, ênfases e blocos de código), entrada de mensagem e feedback visual enquanto o assistente formula a resposta.
  - Na primeira conversa de um assistente ainda não inicializado, o fluxo inicia com o onboarding mínimo (perguntando apenas o nome da persona).
  - Nas conversas e aberturas seguintes, o onboarding não se repete e o assistente retoma automaticamente a persona e as memórias salvas.
- **`[BR-08]` Controles Essenciais na Barra Superior:** Durante a conversa, a barra superior exibe de forma discreta o nome e o estado do assistente conectado (ex.: online, reconectando, offline) e disponibiliza controles para:
  - **Trocar assistente / Re-escanear** (voltar à lista de assistentes descobertos ou atualizar a busca);
  - **Reiniciar sessão** (reiniciar a sessão ativa mantendo a conexão e o estado salvo);
  - **Atualizar assistente** (aplicar atualização do assistente exibindo progresso legível).
  - Tanto **Reiniciar sessão** quanto **Atualizar assistente** devem preservar integralmente a persona, as memórias e a autenticação existentes.
- **`[BR-09]` Múltiplas Interfaces Simultâneas sem Interferência:** Duas ou mais interfaces (por exemplo, Windows, macOS ou celular) podem operar conectadas simultaneamente ao mesmo assistente em sessões independentes. Interações, reinício de sessão ou fechamento de uma interface não interrompem nem corrompem as demais.
- **`[BR-10]` Encerramento Limpo e Preservação de Dados:** Ao fechar a janela ou encerrar a aplicação, a interface finaliza sua sessão de forma limpa sem deixar processos pendentes no computador. Quando conectada a um assistente em outro dispositivo, o assistente remoto continua disponível para outros acessos; em qualquer modo, persona e memórias permanecem intactas.
- **`[BR-11]` Tratamento Claro de Falhas Recuperáveis:** Em falhas de rede durante a preparação, queda de conexão durante a conversa ou erro na atualização, a interface exibe mensagem compreensível em português, preserva a conversa e os dados já existentes e oferece recuperação direta (**Tentar novamente**, expandir detalhes técnicos ou trocar de assistente).

## 4. Non-Functional Requirements and Constraints

- **Segurança e Privacidade:** Nenhuma credencial, código de autorização concluído ou token OAuth pode ser persistido pela interface ou exibido em logs/detalhes técnicos. A autenticação deve ocorrer exclusivamente pelo fluxo oficial do Antigravity.
- **Clareza para Usuário Não Técnico:** Todas as telas, estados, etapas de preparação e mensagens de erro devem usar linguagem humana em português (pt-BR); jargão de infraestrutura permanece oculto por padrão em detalhes técnicos expansíveis.
- **Responsividade na Abertura:** A varredura inicial de descoberta não deve bloquear a interface por tempo indeterminado (~2 segundos para apresentar opções quando não há assistente imediato), e a interface nunca deve congelar durante inicialização do Docker Desktop ou preparação local.
- **Desacoplamento de Dados:** Toda identidade (`soul.md`) e memória (`memory.md`, `memory/`) permanece sob responsabilidade do assistente/ambiente onde ele roda, nunca acoplada exclusivamente a uma instalação da interface.
- **Fidelidade ao Contrato Agnóstico:** Todo comportamento definido aqui deve permanecer compatível com o modelo modular de interfaces do ecossistema Aukai (`whitesnowland/aukai:wiki/interfaces.md`), servindo de referência replicável para futuros clientes.

## 5. Acceptance Criteria (BDD / Gherkin)

- **Scenario 1 (First Run — Clean Local Environment with Docker Desktop Ready):**
  - **Given** a interface é aberta pela primeira vez sem assistente padrão salvo, nenhum assistente responde na rede privada e o Docker Desktop já está instalado e em execução
  - **When** o usuário escolhe **Iniciar neste computador**
  - **Then** a interface prepara o assistente automaticamente exibindo as etapas legíveis `Verificando ambiente` → `Preparando assistente` → `Conectando` (com detalhes técnicos recolhidos por padrão), conduz o login oficial no Antigravity se necessário, abre a conversa para o onboarding mínimo e salva o assistente local como padrão

- **Scenario 2 (Local Environment — Docker Desktop Installed but Stopped):**
  - **Given** o usuário escolhe **Iniciar neste computador** (ou reabre a interface com assistente padrão local) e o Docker Desktop está instalado, porém fechado/parado
  - **When** a interface verifica o ambiente local
  - **Then** a interface tenta iniciar o Docker Desktop automaticamente, exibe status claro de aguardo com opções de **Cancelar** e **Tentar novamente**, e prossegue automaticamente para a preparação/conexão assim que o ambiente ficar operacional

- **Scenario 3 (Local Environment — Docker Desktop Failure or Missing Prerequisite):**
  - **Given** o usuário escolhe **Iniciar neste computador**, mas o Docker Desktop não está instalado ou falha ao iniciar dentro do tempo esperado
  - **When** a verificação do ambiente local é concluída com falha
  - **Then** a interface exibe mensagem clara explicando o problema (com detalhes técnicos opcionais recolhidos) e oferece **Tentar novamente** ou **Conectar a outro dispositivo**, sem travar

- **Scenario 4 (First Run — Assistant Already Available on Private Network):**
  - **Given** a interface é aberta sem assistente padrão salvo e existe um assistente já autenticado disponível na rede privada do usuário
  - **When** a varredura silenciosa inicial termina
  - **Then** a interface apresenta o assistente encontrado com ação direta **Conectar** (e opção discreta para usar este computador ou outro endereço) **sem** iniciar nem preparar o ambiente local, e ao clicar em **Conectar** salva-o como padrão e abre a conversa com persona e memórias existentes

- **Scenario 5 (Assistant Discovered Without Login — Guided Authentication):**
  - **Given** um assistente (local ou na rede privada) é encontrado, porém ainda não está autenticado no Antigravity
  - **When** o usuário visualiza o assistente descoberto e aciona **Fazer Login no Antigravity**
  - **Then** a interface exibe o estado `Login necessário`, aciona o fluxo oficial de autenticação abrindo (ou oferecendo abrir) o navegador padrão do usuário com um passo simples para concluir a autorização, nunca armazena nem expõe tokens e entra diretamente na conversa assim que o login é confirmado

- **Scenario 6 (Multiple Assistants Discovered):**
  - **Given** tanto um assistente local quanto um assistente na rede privada estão disponíveis no momento da abertura sem padrão salvo (ou ao acionar troca de assistente)
  - **When** a descoberta termina
  - **Then** a interface lista todos os assistentes encontrados com origem (`Local` / `Rede privada`) e estado (`Pronto` / `Login necessário`), conecta-se ao escolhido pelo usuário e o salva como padrão

- **Scenario 7 (Daily Use — Direct Connection and Text/Markdown Conversation):**
  - **Given** o assistente padrão salvo está online e autenticado, com persona já configurada e memórias previamente registradas
  - **When** o usuário abre a interface e envia mensagens em texto
  - **Then** a interface conecta-se diretamente à conversa sem telas extras, exibe a barra superior com indicador de estado do assistente, renderiza as respostas em Markdown e o assistente responde assumindo a persona e utilizando as memórias existentes sem repetir o onboarding

- **Scenario 8 (First Conversation — Minimal Onboarding):**
  - **Given** a interface acaba de conectar-se a um assistente local recém-preparado e autenticado cujo perfil ainda está no estado inicial
  - **When** a primeira conversa é iniciada
  - **Then** o assistente pergunta apenas o nome da persona e, após a resposta do usuário, passa a operar imediatamente com o nome escolhido sem questionários adicionais

- **Scenario 9 (Saved Default Assistant Offline):**
  - **Given** a interface possui um assistente padrão salvo que está desligado ou inacessível no momento da abertura
  - **When** a interface tenta conectar-se automaticamente
  - **Then** a interface informa claramente a indisponibilidade e apresenta as ações **Tentar novamente**, **Procurar outro assistente** e **Iniciar neste computador**, permitindo recuperar sem travar

- **Scenario 10 (Top-Bar Controls — Switch, Restart Session and Update Preserving Data):**
  - **Given** o usuário está em uma conversa ativa com persona e memórias salvas
  - **When** o usuário utiliza a barra superior para **Trocar assistente / Re-escanear**, **Reiniciar sessão** ou **Atualizar assistente**
  - **Then** cada ação executa com feedback claro de estado e, ao reiniciar sessão ou atualizar o assistente, a persona, as memórias e a autenticação permanecem 100% preservadas

- **Scenario 11 (Multiple Simultaneous Interfaces):**
  - **Given** outra interface (ex.: macOS ou celular) já está conectada ao mesmo assistente
  - **When** o usuário abre a interface Windows no mesmo assistente e ambos trocam mensagens simultaneamente, e depois uma das interfaces é fechada
  - **Then** ambas operam de forma independente sem interferência mútua e o fechamento de uma não derruba a sessão da outra

- **Scenario 12 (Graceful Interface Shutdown):**
  - **Given** o usuário está com uma sessão ativa aberta na interface Windows
  - **When** o usuário fecha a janela ou encerra o aplicativo
  - **Then** a sessão do cliente é encerrada de forma limpa sem processos órfãos, um assistente remoto permanece disponível para novas conexões e todos os dados de persona e memória permanecem intactos

## 6. Decisions and References

### Product Decisions Recorded in This Draft
- **Premissa do ambiente Windows (v1):** assume-se Docker Desktop já instalado; quando fechado/parado, a interface tenta iniciá-lo automaticamente com opções de **Cancelar** e **Tentar novamente**.
- **Comunicação de preparo local:** etapas em linguagem humana (`Verificando ambiente` → `Preparando assistente` → `Conectando`) com detalhes técnicos recolhidos por padrão (expansíveis sob demanda ou em falha).
- **Recorte intencional da v1:** foco em descoberta/conexão (8 cenários), verificação/preparo local, login guiado, onboarding mínimo, chat texto/Markdown e barra superior essencial (status, trocar/re-escanear, reiniciar sessão, atualizar). Controles visuais de nova conversa, seletor de autonomia e visualizador externo de memórias ficam para especificações futuras.

### Downstream Behavioral Capabilities Implied by This Contract
As especificações das camadas de runtime e núcleo que serão refinadas na sequência deverão viabilizar, sob seu próprio contrato, as seguintes capacidades exigidas pelo comportamento acima:

| Interface Behavior | Expected Downstream Capability | Target Repository |
| :--- | :--- | :--- |
| Descoberta silenciosa e verificação de estado (`BR-01`, `BR-02`, `BR-05`) | Anunciar identidade, disponibilidade, estado de autenticação e sessões ativas de forma segura e não-intrusiva | `aukai-runtime` |
| Autenticação oficial guiada (`BR-06`) | Permitir iniciar o fluxo oficial de login e sinalizar conclusão sem expor tokens | `aukai-runtime` |
| Conversa em texto/Markdown e múltiplas sessões (`BR-07`, `BR-09`, `BR-10`) | Sessões de conversa concorrentes e isoladas com encerramento limpo e carregamento automático de persona/memórias | `aukai-runtime` |
| Fluidez da captura silenciosa durante o chat (`BR-07`) | Permitir que o assistente atualize sua própria persona e memórias sem interromper a conversa com pedidos manuais de permissão | `aukai-core` + `aukai-runtime` |
| Alcance em rede privada sem configuração manual complexa (`BR-02`, `BR-05`) | Permitir que o assistente conecte e exponha seu ambiente na rede privada do usuário | `aukai-runtime` |

### References
- Contrato agnóstico de interfaces: `whitesnowland/aukai:wiki/interfaces.md`
- Contrato do núcleo do assistente: `whitesnowland/aukai-core@v0.1.0:docs/specs/personal-assistant-core.md`
- Matriz local de cenários do workspace: `CENARIOS-INTERFACE.md`
