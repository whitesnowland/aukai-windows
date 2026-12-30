# Aukai Windows

Interface nativa moderna para **Windows 10 (1809+) e Windows 11** em **C# (.NET 8) + WinUI 3 (Windows App SDK 1.7)** para o assistente pessoal **Aukai**, seguindo o contrato comportamental definido em [`docs/specs/windows-interface.md`](docs/specs/windows-interface.md).

---

## Principais Capacidades (`v0.6.0`)

- **Visualizador integrado de arquivos internos (`internal-file-viewer`):** referências a arquivos internos citadas pelo assistente (como `soul.md`, `memory.md` ou arquivos de código com `#L10-L20`) são clicáveis — no chat, em tabelas, no histórico e dentro de outros Markdowns abertos — abrindo um painel lateral somente leitura ao lado da conversa (preservando conversa e rascunho) com botão **Copiar**, fechar (`×` / `Esc`), Markdown formatado, código em bandas O(1) com seleção multi-linha + destaque de sintaxe + foco no intervalo de linhas, e tratamento seguro de erros em temas Claro e Escuro.

- **Renderização rica de texto base (Markdown) no chat (`chat-text-rendering`):** títulos H1–H6, negrito/itálico/negrito+itálico, tachado, listas ordenadas com numeração real, listas aninhadas, checklists (`☐`/`☑`), citações em bloco, divisórias, tabelas estruturadas em largura total com scroll horizontal, blocos de código com destaque de sintaxe (*syntax highlighting* em tema Claro e Escuro) e botão **Copiar** (*"Copiado"*) e links web `http/https` clicáveis.

- **Conversa única contínua e reconexão automática (`continuous-assistant-session`):** após a primeira conexão no onboarding, lembra a escolha em `%LOCALAPPDATA%\Aukai\config.json` (sem tokens/credenciais), pula o onboarding nas aberturas seguintes e retoma silenciosamente a última conversa do runtime via `session/list` + `session/load`, exibindo inicialmente as **10 últimas mensagens** e carregando **mais 10** a cada scroll até o topo.

- **Onboarding desktop passo a passo (`desktop-onboarding`):** ao abrir, verifica se já há container local rodando sem conectar automaticamente e exibe as opções **Conectar ao assistente local**, **Procurar na rede (Em breve)** e **Configurar um novo assistente**.
- **Configuração guiada de nova máquina Windows:** verifica **1. WSL** → **2. Docker Desktop** (com **Baixar pelo site oficial** e **Instalar via `winget`**), oferece **Executar tudo** com pop-up de confirmação (que vira **Cancelar [tarefa]** durante a execução), exibe **Reiniciar computador** somente quando dependências foram instaladas na sessão (preservando o estado ao voltar) e oferece **Criar novo assistente** diretamente quando WSL e Docker já estão prontos.

- **Design nativo Windows 10/11 (Fluent + WinUI 3):** titlebar nativa customizada (`ExtendsContentIntoTitleBar`) integrando o seletor `● Aukai ▾` ao lado dos botões nativos de janela e Snap Layouts, com material **Mica** no Windows 11 e fallback limpo no Windows 10.
- **Pronto para MSIX / Microsoft Store:** inclui `src/AukaiApp/Package.appxmanifest` com suporte mínimo Windows 10 1809 (`10.0.17763.0`) e `runFullTrust`, além de build local *unpackaged* (`WindowsPackageType=None`) sem necessidade de certificado.
- **Descoberta silenciosa na abertura:** busca automaticamente assistentes disponíveis neste computador e na rede privada (Tailscale) antes de exibir opções.
- **Prioridade ao assistente na rede privada:** quando já existe um assistente pronto na rede privada, oferece conexão direta sem ligar o ambiente local.
- **Verificação e preparo local automático (Docker Desktop):** se o Docker Desktop estiver fechado/parado, tenta iniciá-lo automaticamente com opções de **Cancelar** e **Tentar novamente**, e conduz o preparo em etapas legíveis (`Verificando ambiente` → `Preparando assistente` → `Conectando`) com detalhes técnicos recolhidos.
- **Login oficial guiado sem captura de tokens:** abre o navegador padrão para o login oficial do Antigravity e oferece campo simples para concluir a autorização, sem armazenar nem exibir credenciais.
- **Conversa em texto/Markdown:** renderização via `RichTextBlock` com blocos de código, indicador de resposta em andamento e banner inline de reconexão em caso de queda.

---

## Pré-requisitos

- **Desenvolvimento / Build:** Windows 10 (1809+) ou Windows 11 + `.NET 8 SDK` (`dotnet`) + `Windows App Runtime 1.7`.
- **Execução local do assistente:** **Docker Desktop** instalado (opcional se for conectar apenas a um assistente em outro dispositivo na rede privada).

---

## Build, Execução e Testes

```powershell
# Compilar o app WinUI 3 em dist/Aukai.exe (modo local unpackaged)
.\build-windows-app.ps1

# Compilar preparando pacote MSIX (para distribuição Microsoft Store)
.\build-windows-app.ps1 -Msix

# Executar o aplicativo nativo WinUI 3
.\dist\Aukai.exe

# Executar a suíte completa de verificação (manifesto MSIX + build WinUI 3 + 115 casos BDD)
.\tests\verify-windows-app.ps1
```
