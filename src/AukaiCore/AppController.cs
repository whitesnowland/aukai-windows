using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AukaiWindowsCore
{
    public class AppController
    {
        public const int DefaultHistoryPageSize = 10;

        private readonly IPreferencesStore _prefsStore;
        private readonly IRuntimeClient _runtimeClient;
        private readonly IDiscoveryService _discoveryService;
        private readonly ILocalEnvironmentManager _localEnv;
        private readonly IDesktopEnvironmentService _desktopEnv;
        private readonly Func<IAcpSessionClient> _acpFactory;
        private readonly object _historyLock = new object();
        private readonly List<ChatMessage> _allHistoryMessages = new List<ChatMessage>();

        private IAcpSessionClient _activeSession;
        private CancellationTokenSource _localOpCts;
        private CancellationTokenSource _setupOpCts;
        private Func<Task> _lastRetryAction;
        private bool _sawMissingPrerequisiteInSession;

        public AppScreenState CurrentScreen { get; private set; }
        public ConnectionStatus Status { get; private set; }
        public AssistantEndpoint ActiveEndpoint { get; private set; }
        public AssistantEndpoint LocalOnboardingEndpoint { get; private set; }
        public bool IsCheckingLocalOnboarding { get; private set; }
        public DesktopEnvironmentReport EnvironmentReport { get; private set; }
        public bool IsCheckingEnvironment { get; private set; }
        public bool IsSetupCompleteAwaitingReboot { get; private set; }
        public SetupStepKind? ActiveSetupStep { get; private set; }
        public string SetupStatusMessage { get; private set; }
        public string SetupErrorMessage { get; private set; }
        public List<AssistantEndpoint> DiscoveredEndpoints { get; private set; }
        public List<ChatMessage> Messages { get; private set; }
        public bool HasMoreHistory { get { lock (_historyLock) { return _allHistoryMessages.Count > Messages.Count; } } }
        public int TotalHistoryCount { get { lock (_historyLock) { return _allHistoryMessages.Count; } } }

        public List<ChatMessage> GetMessagesSnapshot()
        {
            lock (_historyLock)
            {
                return new List<ChatMessage>(Messages);
            }
        }
        public string ActiveLoginUrl { get; private set; }
        public string LastHumanError { get; private set; }
        public string LastTechnicalDetails { get; private set; }
        public LocalEnvProgress LastProgress { get; private set; }

        public event Action StateChanged;
        public event Action<LocalEnvProgress> ProgressUpdated;
        public event Action<string> AssistantChunkReceived;

        public AppController(
            IPreferencesStore prefsStore,
            IRuntimeClient runtimeClient,
            IDiscoveryService discoveryService,
            ILocalEnvironmentManager localEnv,
            Func<IAcpSessionClient> acpFactory = null,
            IDesktopEnvironmentService desktopEnv = null)
        {
            _prefsStore = prefsStore;
            _runtimeClient = runtimeClient;
            _discoveryService = discoveryService;
            _localEnv = localEnv;
            _desktopEnv = desktopEnv ?? new DesktopEnvironmentService(new SystemProcessRunner());
            _acpFactory = acpFactory ?? (delegate { return (IAcpSessionClient)new AcpSessionClient(); });

            CurrentScreen = AppScreenState.Onboarding;
            Status = ConnectionStatus.Disconnected;
            DiscoveredEndpoints = new List<AssistantEndpoint>();
            Messages = new List<ChatMessage>();
        }

        private void NotifyStateChanged()
        {
            var handler = StateChanged;
            if (handler != null) handler();
        }

        public async Task StartOnboardingAsync(CancellationToken ct = default(CancellationToken), bool forceOnboarding = false)
        {
            CancelPendingLocalOperation();
            CancelPendingSetupOperation();
            await CloseActiveSessionAsync().ConfigureAwait(false);

            LastHumanError = null;
            LastTechnicalDetails = null;
            if (!IsSetupCompleteAwaitingReboot)
            {
                SetupErrorMessage = null;
                SetupStatusMessage = null;
            }

            // BR-01 & BR-02: if user already saved a connection choice and did not explicitly force onboarding, reconnect directly
            if (!forceOnboarding)
            {
                var prefs = _prefsStore.Load();
                if (prefs != null && !string.IsNullOrWhiteSpace(prefs.DefaultBaseUrl))
                {
                    var origin = string.Equals(prefs.DefaultOrigin, RuntimeOrigin.PrivateNetwork.ToString(), StringComparison.OrdinalIgnoreCase)
                        ? RuntimeOrigin.PrivateNetwork
                        : RuntimeOrigin.Local;
                    var displayName = string.IsNullOrWhiteSpace(prefs.DefaultDisplayName)
                        ? (origin == RuntimeOrigin.Local ? "Aukai (Este computador)" : "Aukai")
                        : prefs.DefaultDisplayName;

                    CurrentScreen = AppScreenState.Discovering;
                    Status = ConnectionStatus.Connecting;
                    NotifyStateChanged();

                    RuntimeHealth savedHealth = null;
                    try
                    {
                        savedHealth = await _runtimeClient.CheckHealthAsync(
                            prefs.DefaultBaseUrl,
                            DiscoveryService.DefaultScanTimeout,
                            ct).ConfigureAwait(false);
                    }
                    catch
                    {
                        savedHealth = null;
                    }

                    var savedEndpoint = new AssistantEndpoint
                    {
                        BaseUrl = prefs.DefaultBaseUrl,
                        DisplayName = displayName,
                        Origin = origin,
                        Health = savedHealth
                    };

                    if (savedHealth != null)
                    {
                        await ConnectToEndpointAsync(savedEndpoint, ct, true).ConfigureAwait(false);
                        return;
                    }

                    ActiveEndpoint = savedEndpoint;
                    _lastRetryAction = delegate { return StartOnboardingAsync(); };
                    Status = ConnectionStatus.Offline;
                    CurrentScreen = AppScreenState.DefaultOffline;
                    NotifyStateChanged();
                    return;
                }
            }

            LocalOnboardingEndpoint = null;
            IsCheckingLocalOnboarding = true;
            CurrentScreen = AppScreenState.Onboarding;
            Status = ConnectionStatus.Disconnected;
            NotifyStateChanged();

            RuntimeHealth localHealth = null;
            try
            {
                localHealth = await _runtimeClient.CheckHealthAsync(
                    _localEnv.LocalBaseUrl,
                    TimeSpan.FromSeconds(2),
                    ct).ConfigureAwait(false);
            }
            catch
            {
                localHealth = null;
            }

            if (localHealth != null)
            {
                LocalOnboardingEndpoint = new AssistantEndpoint
                {
                    BaseUrl = _localEnv.LocalBaseUrl,
                    DisplayName = "Aukai (Este computador)",
                    Origin = RuntimeOrigin.Local,
                    Health = localHealth
                };
            }

            IsCheckingLocalOnboarding = false;
            NotifyStateChanged();
        }

        public async Task ConnectToLocalOnboardingAsync(CancellationToken ct = default(CancellationToken))
        {
            if (LocalOnboardingEndpoint == null) return;
            await ConnectToEndpointAsync(LocalOnboardingEndpoint, ct).ConfigureAwait(false);
        }

        public async Task OpenNewEnvironmentSetupAsync(CancellationToken ct = default(CancellationToken))
        {
            if (IsSetupCompleteAwaitingReboot && EnvironmentReport != null)
            {
                CurrentScreen = AppScreenState.NewEnvironmentSetup;
                NotifyStateChanged();
                return;
            }

            CancelPendingSetupOperation();
            SetupStatusMessage = null;
            SetupErrorMessage = null;
            ActiveSetupStep = null;
            CurrentScreen = AppScreenState.NewEnvironmentSetup;
            NotifyStateChanged();

            await RefreshEnvironmentCheckAsync(ct).ConfigureAwait(false);
        }

        public async Task RefreshEnvironmentCheckAsync(CancellationToken ct = default(CancellationToken), bool preserveMessages = false)
        {
            if (ActiveSetupStep.HasValue || IsSetupCompleteAwaitingReboot) return;
            IsCheckingEnvironment = true;
            if (!preserveMessages)
            {
                SetupErrorMessage = null;
            }
            NotifyStateChanged();

            try
            {
                var report = await _desktopEnv.CheckEnvironmentAsync(ct).ConfigureAwait(false);
                EnvironmentReport = report;
                if (!report.IsReadyToAdvance)
                {
                    _sawMissingPrerequisiteInSession = true;
                }
                else if (_sawMissingPrerequisiteInSession)
                {
                    IsSetupCompleteAwaitingReboot = true;
                    SetupErrorMessage = null;
                    SetupStatusMessage = "Tudo pronto! Reinicie o computador para concluir a ativação do WSL e do Docker Desktop.";
                }
                else
                {
                    IsSetupCompleteAwaitingReboot = false;
                    SetupErrorMessage = null;
                    SetupStatusMessage = "Seu computador já tem WSL e Docker prontos. Clique em Criar novo assistente para continuar.";
                }
            }
            catch (Exception ex)
            {
                SetupErrorMessage = "Não foi possível verificar o ambiente local: " + ex.Message;
            }
            finally
            {
                IsCheckingEnvironment = false;
                NotifyStateChanged();
            }
        }

        public async Task RunWslInstallAsync()
        {
            if (ActiveSetupStep.HasValue || IsCheckingEnvironment) return;

            CancelPendingSetupOperation();
            _setupOpCts = new CancellationTokenSource();
            var ct = _setupOpCts.Token;

            ActiveSetupStep = SetupStepKind.Wsl;
            SetupErrorMessage = null;
            SetupStatusMessage = "Instalando o WSL no Windows... Pode ser solicitada permissão de administrador.";
            NotifyStateChanged();

            try
            {
                var res = await _desktopEnv.InstallWslAsync(null, ct).ConfigureAwait(false);
                if (res.Success)
                {
                    SetupStatusMessage = res.HumanMessage;
                }
                else
                {
                    SetupStatusMessage = null;
                    SetupErrorMessage = res.HumanMessage;
                }
            }
            finally
            {
                ActiveSetupStep = null;
                NotifyStateChanged();
            }

            await RefreshEnvironmentCheckAsync(default(CancellationToken), true).ConfigureAwait(false);
        }

        public async Task RunDockerWingetInstallAsync()
        {
            if (ActiveSetupStep.HasValue || IsCheckingEnvironment) return;

            if (EnvironmentReport == null)
            {
                await RefreshEnvironmentCheckAsync().ConfigureAwait(false);
            }

            if (EnvironmentReport == null || !EnvironmentReport.WingetAvailable)
            {
                SetupStatusMessage = null;
                SetupErrorMessage = "O winget não está disponível neste computador. Use a opção Baixar pelo site oficial.";
                NotifyStateChanged();
                return;
            }

            CancelPendingSetupOperation();
            _setupOpCts = new CancellationTokenSource();
            var ct = _setupOpCts.Token;

            ActiveSetupStep = SetupStepKind.Docker;
            SetupErrorMessage = null;
            SetupStatusMessage = "Baixando e instalando o Docker Desktop via winget... Pode ser solicitada permissão de administrador.";
            NotifyStateChanged();

            try
            {
                var res = await _desktopEnv.InstallDockerViaWingetAsync(null, ct).ConfigureAwait(false);
                if (res.Success)
                {
                    SetupStatusMessage = res.HumanMessage;
                }
                else
                {
                    SetupStatusMessage = null;
                    SetupErrorMessage = res.HumanMessage;
                }
            }
            finally
            {
                ActiveSetupStep = null;
                NotifyStateChanged();
            }

            await RefreshEnvironmentCheckAsync(default(CancellationToken), true).ConfigureAwait(false);
        }

        public void OpenDockerOfficialSite()
        {
            try
            {
                _desktopEnv.OpenDockerOfficialSite();
                SetupErrorMessage = null;
                SetupStatusMessage = "Site oficial do Docker aberto no navegador. Após concluir o download e a instalação, clique em Verificar novamente.";
            }
            catch
            {
                SetupStatusMessage = null;
                SetupErrorMessage = "Não foi possível abrir o navegador automaticamente. Acesse " + DesktopEnvironmentService.DockerOfficialDownloadUrl + " para baixar o Docker Desktop.";
            }
            NotifyStateChanged();
        }

        public async Task RunAllSetupConfirmedAsync()
        {
            if (ActiveSetupStep.HasValue || IsCheckingEnvironment) return;

            if (EnvironmentReport == null)
            {
                await RefreshEnvironmentCheckAsync().ConfigureAwait(false);
            }

            var report = EnvironmentReport;
            if (report == null) return;
            if (report.IsReadyToAdvance)
            {
                if (_sawMissingPrerequisiteInSession)
                {
                    IsSetupCompleteAwaitingReboot = true;
                    SetupStatusMessage = "Tudo pronto! Reinicie o computador para concluir a ativação do WSL e do Docker Desktop.";
                }
                else
                {
                    SetupStatusMessage = "Seu computador já tem WSL e Docker prontos. Clique em Criar novo assistente para continuar.";
                }
                SetupErrorMessage = null;
                NotifyStateChanged();
                return;
            }

            CancelPendingSetupOperation();
            _setupOpCts = new CancellationTokenSource();
            var ct = _setupOpCts.Token;

            SetupErrorMessage = null;
            bool failed = false;
            NotifyStateChanged();

            try
            {
                // Step 1: WSL first
                if (!report.IsWslReady)
                {
                    ActiveSetupStep = SetupStepKind.Wsl;
                    SetupStatusMessage = "Etapa 1/2: Instalando o WSL no Windows...";
                    NotifyStateChanged();

                    var wslRes = await _desktopEnv.InstallWslAsync(null, ct).ConfigureAwait(false);
                    if (!wslRes.Success)
                    {
                        SetupStatusMessage = null;
                        SetupErrorMessage = wslRes.HumanMessage;
                        failed = true;
                    }
                }

                // Step 2: Docker Desktop via winget
                if (!failed && !report.IsDockerInstalled)
                {
                    if (!report.WingetAvailable)
                    {
                        SetupStatusMessage = null;
                        SetupErrorMessage = "O winget não está disponível para instalar o Docker Desktop automaticamente. Use a opção Baixar pelo site oficial.";
                        failed = true;
                    }
                    else
                    {
                        ActiveSetupStep = SetupStepKind.Docker;
                        SetupStatusMessage = "Etapa 2/2: Baixando e instalando o Docker Desktop via winget...";
                        NotifyStateChanged();

                        var dockerRes = await _desktopEnv.InstallDockerViaWingetAsync(null, ct).ConfigureAwait(false);
                        if (!dockerRes.Success)
                        {
                            SetupStatusMessage = null;
                            SetupErrorMessage = dockerRes.HumanMessage;
                            failed = true;
                        }
                    }
                }

                if (!failed)
                {
                    SetupStatusMessage = "Instalações concluídas. Caso o WSL ou o Docker precisem finalizar a ativação no Windows, reinicie o computador uma vez e abra o Aukai novamente.";
                }
            }
            finally
            {
                ActiveSetupStep = null;
                NotifyStateChanged();
            }

            await RefreshEnvironmentCheckAsync(default(CancellationToken), true).ConfigureAwait(false);
        }

        public void CancelPendingSetupOperation()
        {
            if (_setupOpCts != null)
            {
                try { _setupOpCts.Cancel(); } catch { }
                _setupOpCts.Dispose();
                _setupOpCts = null;
            }
        }

        public async Task CreateLocalAssistantFromSetupAsync()
        {
            if (IsSetupCompleteAwaitingReboot || EnvironmentReport == null || !EnvironmentReport.IsReadyToAdvance)
            {
                return;
            }
            await StartLocalAsync(false).ConfigureAwait(false);
        }

        public async Task RebootComputerAsync(CancellationToken ct = default(CancellationToken))
        {
            SetupErrorMessage = null;
            SetupStatusMessage = "Reiniciando o computador...";
            NotifyStateChanged();

            var res = await _desktopEnv.RebootComputerAsync(ct).ConfigureAwait(false);
            if (!res.Success)
            {
                SetupStatusMessage = null;
                SetupErrorMessage = res.HumanMessage;
                NotifyStateChanged();
            }
        }

        public async Task StartupAsync(CancellationToken ct = default(CancellationToken))
        {
            LastHumanError = null;
            LastTechnicalDetails = null;
            CurrentScreen = AppScreenState.Discovering;
            Status = ConnectionStatus.Connecting;
            NotifyStateChanged();

            var prefs = _prefsStore.Load();
            if (prefs != null && !string.IsNullOrWhiteSpace(prefs.DefaultBaseUrl))
            {
                var origin = string.Equals(prefs.DefaultOrigin, RuntimeOrigin.PrivateNetwork.ToString(), StringComparison.OrdinalIgnoreCase)
                    ? RuntimeOrigin.PrivateNetwork
                    : RuntimeOrigin.Local;

                var savedHealth = await _runtimeClient.CheckHealthAsync(prefs.DefaultBaseUrl, DiscoveryService.DefaultScanTimeout, ct).ConfigureAwait(false);
                var savedEndpoint = new AssistantEndpoint
                {
                    BaseUrl = prefs.DefaultBaseUrl,
                    DisplayName = string.IsNullOrWhiteSpace(prefs.DefaultDisplayName) ? "Aukai" : prefs.DefaultDisplayName,
                    Origin = origin,
                    Health = savedHealth
                };

                if (savedHealth != null)
                {
                    await ConnectToEndpointAsync(savedEndpoint, ct).ConfigureAwait(false);
                    return;
                }

                // Local default assistant: check & auto-start Docker Desktop / local runtime (BR-03, Scenario 2)
                if (origin == RuntimeOrigin.Local)
                {
                    ActiveEndpoint = savedEndpoint;
                    await StartLocalAsync(false).ConfigureAwait(false);
                    return;
                }

                // Remote saved default is offline (BR-05, Scenario 9)
                ActiveEndpoint = savedEndpoint;
                _lastRetryAction = delegate { return StartupAsync(); };
                Status = ConnectionStatus.Offline;
                CurrentScreen = AppScreenState.DefaultOffline;
                NotifyStateChanged();
                return;
            }

            await RescanAssistantsAsync(ct).ConfigureAwait(false);
        }

        public async Task RescanAssistantsAsync(CancellationToken ct = default(CancellationToken))
        {
            LastHumanError = null;
            CurrentScreen = AppScreenState.Discovering;
            Status = ConnectionStatus.Connecting;
            NotifyStateChanged();

            var found = await _discoveryService.DiscoverAsync(ct).ConfigureAwait(false);
            DiscoveredEndpoints = found;

            if (found.Count == 0)
            {
                Status = ConnectionStatus.Disconnected;
                CurrentScreen = AppScreenState.WelcomeChoice;
                NotifyStateChanged();
                return;
            }

            if (found.Count == 1)
            {
                var only = found[0];
                ActiveEndpoint = only;
                if (only.Origin == RuntimeOrigin.PrivateNetwork && only.IsAuthenticated)
                {
                    Status = ConnectionStatus.Disconnected;
                    CurrentScreen = AppScreenState.RemoteSuggested;
                    NotifyStateChanged();
                    return;
                }

                if (!only.IsAuthenticated)
                {
                    Status = ConnectionStatus.LoginRequired;
                    CurrentScreen = AppScreenState.MultipleAssistants;
                    NotifyStateChanged();
                    return;
                }

                // Single local ready assistant
                Status = ConnectionStatus.Disconnected;
                CurrentScreen = AppScreenState.MultipleAssistants;
                NotifyStateChanged();
                return;
            }

            // Multiple assistants found (Scenario 6)
            Status = ConnectionStatus.Disconnected;
            CurrentScreen = AppScreenState.MultipleAssistants;
            NotifyStateChanged();
        }

        public async Task StartLocalAsync(bool forceRebuild = false)
        {
            CancelPendingLocalOperation();
            _localOpCts = new CancellationTokenSource();
            var ct = _localOpCts.Token;
            _lastRetryAction = delegate { return StartLocalAsync(forceRebuild); };

            LastHumanError = null;
            LastTechnicalDetails = null;
            CurrentScreen = AppScreenState.PreparingLocal;
            Status = ConnectionStatus.Connecting;
            NotifyStateChanged();

            var res = await _localEnv.EnsureLocalAssistantReadyAsync(
                forceRebuild,
                delegate(LocalEnvProgress progress)
                {
                    LastProgress = progress;
                    var handler = ProgressUpdated;
                    if (handler != null) handler(progress);
                },
                ct).ConfigureAwait(false);

            LastTechnicalDetails = res.TechnicalDetails;

            if (!res.Success)
            {
                LastHumanError = res.HumanError;
                Status = ConnectionStatus.Offline;
                CurrentScreen = AppScreenState.Error;
                NotifyStateChanged();
                return;
            }

            var health = await _runtimeClient.CheckHealthAsync(_localEnv.LocalBaseUrl, TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
            if (health == null)
            {
                LastHumanError = "O assistente local não respondeu após a preparação. Clique em Tentar novamente.";
                Status = ConnectionStatus.Offline;
                CurrentScreen = AppScreenState.Error;
                NotifyStateChanged();
                return;
            }

            var localEndpoint = new AssistantEndpoint
            {
                BaseUrl = _localEnv.LocalBaseUrl,
                DisplayName = "Aukai (Este computador)",
                Origin = RuntimeOrigin.Local,
                Health = health
            };

            await ConnectToEndpointAsync(localEndpoint, ct).ConfigureAwait(false);
        }

        public void CancelPendingLocalOperation()
        {
            if (_localOpCts != null)
            {
                try { _localOpCts.Cancel(); } catch { }
                _localOpCts.Dispose();
                _localOpCts = null;
            }
        }

        public async Task ConnectToManualAddressAsync(string rawAddress, CancellationToken ct = default(CancellationToken))
        {
            _lastRetryAction = delegate { return ConnectToManualAddressAsync(rawAddress); };
            if (string.IsNullOrWhiteSpace(rawAddress))
            {
                LastHumanError = "Informe um endereço válido para conectar (por exemplo, http://aukai:47821).";
                CurrentScreen = AppScreenState.Error;
                NotifyStateChanged();
                return;
            }

            var normalized = rawAddress.Trim();
            if (!normalized.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                && !normalized.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                normalized = "http://" + normalized;
            }
            if (!normalized.Substring(normalized.IndexOf("://", StringComparison.Ordinal) + 3).Contains(":"))
            {
                normalized = normalized.TrimEnd('/') + ":" + DiscoveryService.DefaultPort;
            }

            CurrentScreen = AppScreenState.Discovering;
            Status = ConnectionStatus.Connecting;
            NotifyStateChanged();

            var health = await _runtimeClient.CheckHealthAsync(normalized, TimeSpan.FromSeconds(4), ct).ConfigureAwait(false);
            if (health == null)
            {
                LastHumanError = "Nenhum assistente Aukai respondeu em " + normalized + ". Verifique se o dispositivo está ligado e conectado à rede privada.";
                Status = ConnectionStatus.Offline;
                CurrentScreen = AppScreenState.Error;
                NotifyStateChanged();
                return;
            }

            var isLocal = normalized.Contains("127.0.0.1") || normalized.Contains("localhost");
            var endpoint = new AssistantEndpoint
            {
                BaseUrl = normalized.TrimEnd('/'),
                DisplayName = isLocal ? "Aukai (Este computador)" : normalized.Replace("http://", string.Empty).Replace("https://", string.Empty),
                Origin = isLocal ? RuntimeOrigin.Local : RuntimeOrigin.PrivateNetwork,
                Health = health
            };

            await ConnectToEndpointAsync(endpoint, ct).ConfigureAwait(false);
        }

        public async Task ConnectToEndpointAsync(AssistantEndpoint endpoint, CancellationToken ct = default(CancellationToken), bool resumeLatestSession = true)
        {
            if (endpoint == null) return;

            ActiveEndpoint = endpoint;
            _lastRetryAction = delegate { return ConnectToEndpointAsync(endpoint, default(CancellationToken), resumeLatestSession); };
            var latestHealth = await _runtimeClient.CheckHealthAsync(endpoint.BaseUrl, TimeSpan.FromSeconds(4), ct).ConfigureAwait(false);
            if (latestHealth == null)
            {
                endpoint.Health = null;
                Status = ConnectionStatus.Offline;
                CurrentScreen = AppScreenState.DefaultOffline;
                NotifyStateChanged();
                return;
            }

            endpoint.Health = latestHealth;
            if (!latestHealth.Authenticated)
            {
                ActiveLoginUrl = null;
                Status = ConnectionStatus.LoginRequired;
                CurrentScreen = AppScreenState.LoginRequired;
                NotifyStateChanged();
                return;
            }

            try
            {
                await OpenAcpSessionAsync(endpoint, ct, resumeLatestSession).ConfigureAwait(false);
                SaveDefaultEndpoint(endpoint);
                // Always resume the active session on subsequent transient disconnect retries (MAJOR-01)
                _lastRetryAction = delegate { return ConnectToEndpointAsync(endpoint, default(CancellationToken), true); };
                Status = ConnectionStatus.Online;
                CurrentScreen = AppScreenState.Chat;
                NotifyStateChanged();
            }
            catch (Exception ex)
            {
                LastHumanError = "Não foi possível estabelecer a sessão de conversa: " + ex.Message;
                LastTechnicalDetails = ex.ToString();
                Status = ConnectionStatus.Offline;
                CurrentScreen = AppScreenState.Error;
                NotifyStateChanged();
            }
        }

        public async Task<LoginStartResult> StartGuidedLoginAsync(CancellationToken ct = default(CancellationToken))
        {
            if (ActiveEndpoint == null)
            {
                return new LoginStartResult { Authenticated = false, Status = "error", Error = "Nenhum assistente selecionado." };
            }

            LastHumanError = null;
            var res = await _runtimeClient.StartLoginAsync(ActiveEndpoint.BaseUrl, ct).ConfigureAwait(false);
            if (res.Authenticated)
            {
                await ConnectToEndpointAsync(ActiveEndpoint, ct).ConfigureAwait(false);
                return res;
            }

            if (!string.IsNullOrEmpty(res.LoginUrl))
            {
                ActiveLoginUrl = res.LoginUrl;
            }
            else if (!string.IsNullOrEmpty(res.Error))
            {
                LastHumanError = res.Error;
            }
            NotifyStateChanged();
            return res;
        }

        public async Task<LoginCodeResult> SubmitLoginCodeAsync(string code, CancellationToken ct = default(CancellationToken))
        {
            if (ActiveEndpoint == null)
            {
                return new LoginCodeResult { Authenticated = false, Status = "error", Error = "Nenhum assistente selecionado." };
            }

            var res = await _runtimeClient.SubmitLoginCodeAsync(ActiveEndpoint.BaseUrl, code, ct).ConfigureAwait(false);
            if (res.Authenticated)
            {
                ActiveLoginUrl = null;
                await ConnectToEndpointAsync(ActiveEndpoint, ct).ConfigureAwait(false);
            }
            else
            {
                LastHumanError = string.IsNullOrEmpty(res.Error) ? "Não foi possível confirmar o login. Tente novamente." : res.Error;
                NotifyStateChanged();
            }
            return res;
        }

        public async Task CancelLoginAsync(CancellationToken ct = default(CancellationToken))
        {
            ActiveLoginUrl = null;
            if (ActiveEndpoint != null)
            {
                await _runtimeClient.CancelLoginAsync(ActiveEndpoint.BaseUrl, ct).ConfigureAwait(false);
            }
            NotifyStateChanged();
        }

        public async Task<string> SendChatMessageAsync(string text, CancellationToken ct = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            if (_activeSession == null || !_activeSession.IsConnected)
            {
                throw new InvalidOperationException("O assistente não está conectado no momento.");
            }

            var userMsg = new ChatMessage("user", text.Trim());
            lock (_historyLock)
            {
                _allHistoryMessages.Add(userMsg);
                Messages.Add(userMsg);
            }
            NotifyStateChanged();

            var reply = await _activeSession.SendPromptAsync(text.Trim(), ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(reply))
            {
                var assistantMsg = new ChatMessage("assistant", reply);
                lock (_historyLock)
                {
                    _allHistoryMessages.Add(assistantMsg);
                    Messages.Add(assistantMsg);
                }
            }
            NotifyStateChanged();
            return reply;
        }

        public List<ChatMessage> LoadOlderMessages(int pageSize = DefaultHistoryPageSize)
        {
            var result = new List<ChatMessage>();
            if (pageSize <= 0) return result;

            lock (_historyLock)
            {
                if (_allHistoryMessages.Count <= Messages.Count) return result;

                int remaining = _allHistoryMessages.Count - Messages.Count;
                int toLoad = Math.Min(pageSize, remaining);
                int startIndex = remaining - toLoad;
                for (int i = startIndex; i < startIndex + toLoad; i++)
                {
                    result.Add(_allHistoryMessages[i]);
                }

                Messages.InsertRange(0, result);
            }
            return result;
        }

        public async Task RestartSessionAsync(CancellationToken ct = default(CancellationToken))
        {
            if (ActiveEndpoint == null) return;
            await CloseActiveSessionAsync().ConfigureAwait(false);
            lock (_historyLock)
            {
                _allHistoryMessages.Clear();
                Messages.Clear();
            }
            await ConnectToEndpointAsync(ActiveEndpoint, ct, false).ConfigureAwait(false);
        }

        public async Task UpdateAssistantAsync()
        {
            await CloseActiveSessionAsync().ConfigureAwait(false);
            if (ActiveEndpoint != null && ActiveEndpoint.Origin == RuntimeOrigin.PrivateNetwork)
            {
                // Remote runtime: re-verify health and reconnect cleanly
                await ConnectToEndpointAsync(ActiveEndpoint).ConfigureAwait(false);
                return;
            }
            await StartLocalAsync(true).ConfigureAwait(false);
        }

        public async Task RetryLastActionAsync()
        {
            if (_lastRetryAction != null)
            {
                await _lastRetryAction().ConfigureAwait(false);
                return;
            }
            await StartupAsync().ConfigureAwait(false);
        }

        public async Task ShutdownAsync()
        {
            CancelPendingLocalOperation();
            CancelPendingSetupOperation();
            await CloseActiveSessionAsync().ConfigureAwait(false);
            Status = ConnectionStatus.Disconnected;
        }

        public async Task<WorkspaceFileResult> ReadWorkspaceFileAsync(string targetPath, CancellationToken ct = default(CancellationToken))
        {
            if (ActiveEndpoint == null || string.IsNullOrWhiteSpace(ActiveEndpoint.BaseUrl))
            {
                return new WorkspaceFileResult
                {
                    Success = false,
                    ErrorKind = WorkspaceFileErrorKind.Unavailable,
                    HumanError = "Não há um assistente conectado para abrir este arquivo."
                };
            }

            return await _runtimeClient.ReadFileAsync(ActiveEndpoint.BaseUrl, targetPath, ct).ConfigureAwait(false);
        }

        private async Task OpenAcpSessionAsync(AssistantEndpoint endpoint, CancellationToken ct, bool resumeLatestSession = true)
        {
            await CloseActiveSessionAsync().ConfigureAwait(false);
            var session = _acpFactory();
            session.TextDeltaReceived += delegate(string chunk)
            {
                var handler = AssistantChunkReceived;
                if (handler != null) handler(chunk);
            };
            session.Disconnected += delegate
            {
                if (_activeSession == session && CurrentScreen == AppScreenState.Chat)
                {
                    Status = ConnectionStatus.Offline;
                    NotifyStateChanged();
                }
            };
            await session.ConnectAndInitializeAsync(endpoint.BuildWebSocketUri(), ct, resumeLatestSession).ConfigureAwait(false);
            _activeSession = session;

            lock (_historyLock)
            {
                _allHistoryMessages.Clear();
                Messages.Clear();
                var replayed = session.ReplayedHistory;
                if (replayed != null && replayed.Count > 0)
                {
                    for (int i = 0; i < replayed.Count; i++)
                    {
                        _allHistoryMessages.Add(replayed[i]);
                    }

                    int start = Math.Max(0, _allHistoryMessages.Count - DefaultHistoryPageSize);
                    for (int i = start; i < _allHistoryMessages.Count; i++)
                    {
                        Messages.Add(_allHistoryMessages[i]);
                    }
                }
            }
        }

        private async Task CloseActiveSessionAsync()
        {
            if (_activeSession != null)
            {
                var session = _activeSession;
                _activeSession = null;
                await session.CloseAsync().ConfigureAwait(false);
                session.Dispose();
            }
        }

        private void SaveDefaultEndpoint(AssistantEndpoint endpoint)
        {
            _prefsStore.Save(new AppPreferences
            {
                DefaultBaseUrl = endpoint.BaseUrl,
                DefaultDisplayName = endpoint.DisplayName,
                DefaultOrigin = endpoint.Origin.ToString()
            });
        }
    }
}
