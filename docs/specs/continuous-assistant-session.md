# Continuous Assistant Session & Connection Persistence

- **Slug:** `continuous-assistant-session`
- **Status:** `done`
- **Depends On:** `docs/specs/windows-interface.md`, `docs/specs/desktop-onboarding.md`
- **Date:** `2026-12-29`
- **Owner:** `whitesnowlandme@gmail.com`

---

## 1. Context and Objective

Hoje, ao fechar e reabrir o aplicativo cliente do **Aukai**, o usuário cai novamente na tela inicial de onboarding e inicia uma conversa vazia do zero. Isso quebra a continuidade de um assistente pessoal único e obriga o usuário a repetir etapas de entrada no uso diário.

O objetivo desta especificação é definir o comportamento de **persistência de conexão** e **persistência de conversa** no cliente: depois que o usuário configura ou escolhe seu assistente pela primeira vez, o cliente lembra essa escolha nas próximas aberturas e retoma automaticamente a **última conversa existente no assistente** — exibindo inicialmente apenas as **10 últimas mensagens** e carregando **mais 10 sob demanda** conforme o usuário rola o histórico para cima, sem telas de seleção de sessão.

## 2. Scope

### In Scope
- Persistência local da configuração de conexão escolhida pelo usuário (lembrar a qual assistente conectar automaticamente nas próximas aberturas após o onboarding inicial).
- Abertura direta na conversa nas execuções seguintes quando o assistente salvo estiver disponível e autenticado (e encaminhamento ao login oficial ou aviso de indisponibilidade quando aplicável).
- Persistência contínua de chat baseada na conversa mais recente mantida pelo próprio assistente, sem lista visual de sessões.
- Carregamento paginado na tela: exibir inicialmente apenas as **10 últimas mensagens** da conversa e carregar **mais 10 mensagens anteriores** a cada vez que o usuário rolar até o topo do histórico.
- Comportamento ao iniciar uma nova sessão (**Reiniciar sessão**): a nova sessão passa a ser a conversa mais recente e será a retomada automaticamente nas próximas aberturas ou em outros clientes conectados ao mesmo assistente.
- Exibição apenas das trocas reais entre usuário e assistente ao recarregar o histórico (filtrando eventos internos/raciocínio que o motor reenvia junto com a conversa).

### Out of Scope (Non-Goals)
- Tela ou menu de configurações gerais para trocar de assistente ou configurar um novo assistente fora do onboarding (será especificado separadamente em uma feature dedicada de Configurações).
- Tela, barra lateral ou seletor visual para listar, renomear, pesquisar ou alternar entre múltiplas conversas antigas.
- Espelhamento simultâneo em tempo real (live sync) de novas mensagens entre duas janelas abertas no exato mesmo instante.
- Renderização avançada de Markdown ou visualização de arquivos internos do assistente (tratados em especificações próprias).
- Armazenamento de tokens OAuth, senhas ou credenciais na persistência local do cliente.

## 3. Business Rules and Edge Cases

- **`[BR-01]` Persistência da Configuração de Conexão:**
  - Na primeira abertura do cliente (sem configuração de conexão salva), o fluxo segue o onboarding inicial (`docs/specs/desktop-onboarding.md`) aguardando a escolha explícita do usuário.
  - Assim que o usuário conecta a um assistente, o cliente salva essa preferência de conexão.
  - Nas aberturas seguintes, o cliente pula o onboarding e reconecta automaticamente ao assistente salvo, levando o usuário direto para a conversa.
- **`[BR-02]` Assistente Salvo Indisponível ou Sem Login na Abertura:**
  - Se o assistente salvo estiver online, porém não autenticado, o cliente direciona ao fluxo de login oficial antes de abrir a conversa.
  - Se o assistente salvo estiver desligado ou inacessível na abertura, o cliente informa claramente a indisponibilidade sem travar e permite tentar novamente.
- **`[BR-03]` Retomada Automática da Última Conversa (Conversa Única Contínua):**
  - Ao conectar a um assistente autenticado, o cliente consulta silenciosamente se já existe uma conversa anterior salva no assistente.
  - Se existir, retoma automaticamente a **conversa mais recente** sem exibir tela ou lista para escolher sessão — funcionando da mesma forma ao reabrir o cliente ou ao conectar a partir de outro dispositivo.
  - Se não existir nenhuma conversa anterior (primeiro uso absoluto), inicia a primeira conversa normalmente.
- **`[BR-04]` Carregamento Paginado em Lotes de 10 Mensagens:**
  - Ao carregar uma conversa existente na tela, o cliente exibe inicialmente **apenas as 10 últimas mensagens** (considerando apenas as mensagens reais trocadas entre usuário e assistente, sem eventos técnicos internos ou raciocínio oculto reenviados pelo motor).
  - Se houver mensagens mais antigas, o cliente **não** carrega o restante antecipadamente: somente quando o usuário rolar para o topo do histórico (**scroll para cima**), carrega e exibe **mais 10 mensagens anteriores**, repetindo em lotes de 10 até alcançar o início da conversa.
  - Caso a conversa possua 10 ou menos mensagens, todas são exibidas inicialmente e nenhum carregamento adicional é disparado.
- **`[BR-05]` Nova Sessão Passa a Ser a Conversa Atual:**
  - Quando uma nova sessão é iniciada pelo usuário (via ação já existente de reiniciar sessão na interface, sem introduzir novo botão dedicado), a conversa exibida na tela inicia limpa preservando integralmente a persona e as memórias de longo prazo do assistente.
  - A partir desse momento, essa nova sessão torna-se a conversa mais recente no assistente e passa a ser a retomada automaticamente nas próximas aberturas ou em outros clientes (`BR-03`).
- **`[BR-06]` Privacidade da Persistência Local:** A configuração salva localmente pelo cliente armazena apenas os dados de conexão necessários para reencontrar o assistente escolhido, nunca gravando tokens de acesso, códigos de login ou credenciais.

## 4. Non-Functional Requirements and Constraints

- **Imersão de Assistente Único:** O carregamento da última conversa deve acontecer de forma silenciosa e direta, sem seletores de sessão ou telas intermediárias no uso diário.
- **Leveza em Conversas Longas:** Limitar a exibição inicial às 10 últimas mensagens evita degradação de memória e travamentos na interface conforme a conversa única cresce ao longo do tempo.
- **Portabilidade Entre Clientes:** Como o histórico de conversa vive no assistente (runtime), o comportamento deve funcionar de forma consistente tanto ao reabrir o mesmo cliente quanto ao abrir em outro cliente (ex.: Windows e macOS).
- **Segurança:** Nenhuma credencial ou segredo pode ser persistido na configuração local do cliente.
- **Resiliência:** Se o carregamento da última conversa falhar por inconsistência pontual, o cliente não deve travar nem perder a conexão — deve manter o uso disponível preservando persona e memórias.

## 5. Acceptance Criteria (BDD / Gherkin)

- **Scenario 1 (First Run Without Saved Connection — Onboarding Still Runs):**
  - **Given** o cliente é aberto pela primeira vez e não há configuração de conexão salva
  - **When** a aplicação inicia
  - **Then** o cliente apresenta o fluxo de onboarding normalmente sem conectar automaticamente, e salva a configuração de conexão assim que o usuário escolher e conectar ao assistente

- **Scenario 2 (Returning User — Direct Reconnection and Initial Load of Last 10 Messages):**
  - **Given** o usuário já conectou anteriormente ao assistente, a última conversa possui 25 mensagens reais e o aplicativo foi fechado
  - **When** o usuário abre o aplicativo novamente com o assistente disponível e autenticado
  - **Then** o cliente pula o onboarding, conecta diretamente ao assistente salvo, retoma automaticamente a última conversa sem exibir lista de sessões e renderiza inicialmente **apenas as 10 últimas mensagens** na tela

- **Scenario 3 (On-Demand History Pagination on Scroll Up):**
  - **Given** o cliente retomou uma conversa com 25 mensagens exibindo inicialmente as 10 últimas
  - **When** o usuário rola o chat até o topo (primeira vez) e depois rola até o topo novamente (segunda vez)
  - **Then** no primeiro scroll são carregadas mais 10 mensagens anteriores (total de 20 visíveis) e no segundo scroll são carregadas as 5 mensagens restantes (total de 25 visíveis), sem carregar mais nada após alcançar o início da conversa

- **Scenario 4 (Cross-Client Continuity — Another Client Loads the Same Latest Conversation):**
  - **Given** o usuário manteve uma conversa com o assistente em um cliente e fechou a janela
  - **When** o usuário abre outro cliente conectado ao mesmo assistente
  - **Then** o cliente retoma automaticamente a conversa mais recente do assistente e exibe inicialmente as 10 últimas mensagens desse diálogo

- **Scenario 5 (First Conversation Ever — No Prior Session Exists):**
  - **Given** o usuário acabou de configurar um assistente novo que ainda não possui nenhuma conversa registrada
  - **When** o cliente conecta pela primeira vez ao assistente autenticado
  - **Then** o cliente inicia a primeira conversa normalmente pronta para o onboarding de identidade do assistente

- **Scenario 6 (User Explicitly Starts a New Session — Becomes the New Latest Conversation):**
  - **Given** o usuário está em uma conversa ativa com histórico anterior e aciona **Reiniciar sessão**, trocando novas mensagens na nova conversa
  - **When** o usuário fecha e reabre o cliente
  - **Then** o cliente retoma automaticamente a nova sessão (por ser a mais recente no assistente) com suas mensagens, preservando a persona e as memórias de longo prazo do assistente

- **Scenario 7 (Saved Assistant Unavailable on Reopen):**
  - **Given** o cliente possui uma configuração de conexão salva, mas o assistente salvo está desligado ou inacessível ao abrir o aplicativo
  - **When** o cliente tenta reconectar automaticamente
  - **Then** o cliente informa claramente a indisponibilidade sem travar e permite tentar novamente

- **Scenario 8 (History Filtering — Internal Events Excluded from Displayed Messages and Count):**
  - **Given** o histórico retornado pelo motor para a última conversa contém chamadas internas de ferramentas e pensamentos ocultos misturados às mensagens reais
  - **When** o cliente carrega as 10 últimas mensagens na tela
  - **Then** apenas as mensagens reais trocadas entre usuário e assistente são exibidas e contabilizadas no limite de 10 mensagens

## 6. Decisions and References

### Product Decisions Recorded in This Draft
- **Assistente único, sem lista de sessões:** o cliente sempre retoma silenciosamente a conversa mais recente mantida pelo motor do assistente.
- **Paginação de 10 em 10 sob demanda:** ao abrir, exibe apenas as 10 últimas mensagens e carrega mais 10 apenas quando o usuário fizer scroll para o topo do histórico.
- **Troca voluntária de assistente fora de escopo:** a gestão de configurações e troca/adição de assistentes em telas comuns (exceto onboarding) pertencerá a uma especificação própria de Configurações.
- **Filtro de eventos internos no replay:** necessário porque o `session/load` do motor reenvia também eventos técnicos (`tool_call`) e raciocínio oculto junto às mensagens da conversa.

### References
- Contrato base da interface Windows: [`docs/specs/windows-interface.md`](windows-interface.md)
- Contrato de onboarding desktop: [`docs/specs/desktop-onboarding.md`](desktop-onboarding.md)
- Documentação da comunicação ACP: `whitesnowland/aukai:wiki/comunicacao-acp.md`
