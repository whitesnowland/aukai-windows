using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Win32;
using Windows.Graphics;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using AukaiWindowsCore;

namespace AukaiWindowsApp
{
    public sealed partial class MainWindow : Window
    {
        private static readonly Brush OnlineBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x22, 0xC5, 0x5E));
        private static readonly Brush WarnBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0xF5, 0x9E, 0x0B));
        private static readonly Brush ErrorBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0xEF, 0x44, 0x44));
        private static readonly FontFamily UiFont = new FontFamily("Segoe UI Variable Text, Segoe UI");
        private static readonly FontFamily MonoFont = new FontFamily("Cascadia Mono, Cascadia Code, Consolas");
        private static readonly FontFamily FluentIconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

        private readonly AppController _controller;
        private readonly RuntimeClient _runtimeClient;
        private readonly UISettings _uiSettings = new UISettings();
        private readonly StringBuilder _liveTechLog = new StringBuilder();

        private ElementTheme _themePreference = ElementTheme.Default;
        private bool _micaEnabled;

        private TextBlock _prepStageTitle;
        private TextBlock _prepMessage;
        private TextBox _prepTechLogBox;
        private StackPanel _chatStack;
        private ScrollViewer _chatScroll;
        private TextBox _chatInput;
        private Button _sendButton;
        private StackPanel _typingPanel;
        private StringBuilder _streamingBuffer;
        private Border _streamingBubble;
        private bool _isSending;
        private int _streamingGeneration;
        private long _lastStreamRenderMs;
        private bool _streamRenderScheduled;
        private bool _chatInitialScrollPending;
        private bool _isLoadingOlderHistory;
        private string _chatDraftText = string.Empty;

        private Border _fileViewerHost;
        private bool _isFileViewerOpen;
        private bool _isFileViewerLoading;
        private MarkdownInlineSpan _activeFileRef;
        private WorkspaceFileResult _activeFileResult;
        private CancellationTokenSource _fileViewerCts;

        public MainWindow(AppController controller, RuntimeClient runtimeClient)
        {
            _controller = controller;
            _runtimeClient = runtimeClient;

            InitializeComponent();
            ConfigureNativeWindowChrome();
            ApplyThemeAndIcons();

            _uiSettings.ColorValuesChanged += (_, __) => DispatcherQueue.TryEnqueue(ApplyThemeAndIcons);
            RootGrid.ActualThemeChanged += (_, __) => ApplyThemeAndIcons();

            _controller.StateChanged += () => DispatcherQueue.TryEnqueue(RenderCurrentScreen);
            _controller.ProgressUpdated += progress => DispatcherQueue.TryEnqueue(() => UpdatePreparationProgress(progress));
            _controller.AssistantChunkReceived += chunk => DispatcherQueue.TryEnqueue(() => AppendStreamingChunk(chunk));

            Closed += OnWindowClosed;
            var escapeAccelerator = new KeyboardAccelerator { Key = VirtualKey.Escape };
            escapeAccelerator.Invoked += (_, args) =>
            {
                if (_isFileViewerOpen && _controller.CurrentScreen == AppScreenState.Chat)
                {
                    args.Handled = true;
                    CloseFileViewer();
                }
            };
            RootGrid.KeyboardAccelerators.Add(escapeAccelerator);
            _ = _controller.StartOnboardingAsync();
        }

        private bool IsDarkAppTheme()
        {
            if (_themePreference == ElementTheme.Dark) return true;
            if (_themePreference == ElementTheme.Light) return false;
            return RootGrid.ActualTheme == ElementTheme.Dark;
        }

        private static bool IsSystemTaskbarLight()
        {
            try
            {
                var val = Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "SystemUsesLightTheme",
                    0);
                if (val is int intVal) return intVal == 1;
            }
            catch
            {
                // Default to dark taskbar (high-contrast white icon)
            }
            return false;
        }

        private void ConfigureNativeWindowChrome()
        {
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBarDragArea);

            try
            {
                if (MicaController.IsSupported())
                {
                    SystemBackdrop = new MicaBackdrop();
                    _micaEnabled = true;
                }
            }
            catch
            {
                _micaEnabled = false;
            }

            try
            {
                var appWindow = AppWindow;
                if (appWindow != null)
                {
                    appWindow.Resize(new SizeInt32(980, 720));
                }
            }
            catch
            {
                // Ignore window sizing errors
            }
        }

        private void UpdateAvatarImage(bool isDark)
        {
            var avatarPath = Path.Combine(AppContext.BaseDirectory, "Assets", isDark ? "aukai_black.png" : "aukai_white.png");
            if (!File.Exists(avatarPath)) return;

            try
            {
                var bmp = new BitmapImage { DecodePixelWidth = 136 };
                using (var fs = File.OpenRead(avatarPath))
                using (var ras = fs.AsRandomAccessStream())
                {
                    bmp.SetSource(ras);
                }
                AvatarImage.Source = bmp;
            }
            catch
            {
                AvatarImage.Source = new BitmapImage(new Uri(avatarPath));
            }
        }

        private void ApplyThemeAndIcons()
        {
            RootGrid.RequestedTheme = _themePreference;
            bool isDark = IsDarkAppTheme();

            if (_micaEnabled)
            {
                RootGrid.Background = new SolidColorBrush(Colors.Transparent);
            }
            else
            {
                RootGrid.Background = new SolidColorBrush(isDark
                    ? Color.FromArgb(0xFF, 0x1C, 0x1E, 0x24)
                    : Color.FromArgb(0xFF, 0xF3, 0xF6, 0xFA));
            }

            // Inside the UI: match the app's own theme (aukai_black for Dark, aukai_white for Light)
            var baseDir = AppContext.BaseDirectory;
            UpdateAvatarImage(isDark);

            // On the Windows Taskbar: maximize CONTRAST against the Taskbar color!
            // Light taskbar -> black icon (aukai_black.ico); Dark taskbar -> white icon (aukai_white.ico)
            try
            {
                var appWindow = AppWindow;
                if (appWindow != null)
                {
                    bool taskbarLight = IsSystemTaskbarLight();
                    var icoPath = Path.Combine(baseDir, "Assets", taskbarLight ? "aukai_black.ico" : "aukai_white.ico");
                    if (File.Exists(icoPath))
                    {
                        appWindow.SetIcon(icoPath);
                    }

                    if (AppWindowTitleBar.IsCustomizationSupported())
                    {
                        var tb = appWindow.TitleBar;
                        tb.ButtonBackgroundColor = Colors.Transparent;
                        tb.ButtonInactiveBackgroundColor = Colors.Transparent;
                        if (isDark)
                        {
                            tb.ButtonForegroundColor = Colors.White;
                            tb.ButtonHoverForegroundColor = Colors.White;
                            tb.ButtonPressedForegroundColor = Colors.White;
                            tb.ButtonInactiveForegroundColor = Color.FromArgb(0xFF, 0x94, 0xA3, 0xB8);
                            tb.ButtonHoverBackgroundColor = Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF);
                            tb.ButtonPressedBackgroundColor = Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF);
                        }
                        else
                        {
                            tb.ButtonForegroundColor = Color.FromArgb(0xFF, 0x11, 0x18, 0x27);
                            tb.ButtonHoverForegroundColor = Color.FromArgb(0xFF, 0x11, 0x18, 0x27);
                            tb.ButtonPressedForegroundColor = Color.FromArgb(0xFF, 0x11, 0x18, 0x27);
                            tb.ButtonInactiveForegroundColor = Color.FromArgb(0xFF, 0x64, 0x74, 0x8B);
                            tb.ButtonHoverBackgroundColor = Color.FromArgb(0x12, 0x00, 0x00, 0x00);
                            tb.ButtonPressedBackgroundColor = Color.FromArgb(0x1E, 0x00, 0x00, 0x00);
                        }
                    }
                }
            }
            catch
            {
                // Ignore titlebar/icon customization errors
            }

            if (BodyHost.Content != null)
            {
                RenderCurrentScreen();
            }
        }

        private void OnWindowClosed(object sender, WindowEventArgs args)
        {
            CancelFileViewerRequest();
            try { _controller.ShutdownAsync().Wait(2000); } catch { }
            try { _runtimeClient?.Dispose(); } catch { }
        }

        private Brush GetMutedBrush() => new SolidColorBrush(IsDarkAppTheme()
            ? Color.FromArgb(0xFF, 0x9C, 0xA3, 0xAF)
            : Color.FromArgb(0xFF, 0x64, 0x74, 0x8B));

        private Brush GetPrimaryBrush() => new SolidColorBrush(IsDarkAppTheme()
            ? Color.FromArgb(0xFF, 0xF1, 0xF5, 0xF9)
            : Color.FromArgb(0xFF, 0x11, 0x18, 0x27));

        private Brush GetCardBg() => new SolidColorBrush(IsDarkAppTheme()
            ? Color.FromArgb(0xB8, 0x25, 0x29, 0x32)
            : Color.FromArgb(0xE8, 0xFF, 0xFF, 0xFF));

        private Brush GetCardBorder() => new SolidColorBrush(IsDarkAppTheme()
            ? Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x1A, 0x00, 0x00, 0x00));

        private Brush GetUserBubbleBg() => new SolidColorBrush(IsDarkAppTheme()
            ? Color.FromArgb(0xD8, 0x19, 0x1C, 0x22)
            : Color.FromArgb(0xFF, 0xE2, 0xEC, 0xF8));

        private Brush GetUserBubbleBorder() => new SolidColorBrush(IsDarkAppTheme()
            ? Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0xFF, 0xC8, 0xDA, 0xEE));

        private Brush GetInputBg() => new SolidColorBrush(IsDarkAppTheme()
            ? Color.FromArgb(0xCC, 0x28, 0x2C, 0x35)
            : Color.FromArgb(0xEB, 0xFF, 0xFF, 0xFF));

        private Brush GetInputBorder() => new SolidColorBrush(IsDarkAppTheme()
            ? Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x22, 0x00, 0x00, 0x00));

        private MenuFlyout BuildSettingsMenuFlyout()
        {
            var menu = new MenuFlyout { Placement = FlyoutPlacementMode.TopEdgeAlignedRight };

            var epName = _controller.ActiveEndpoint != null ? _controller.ActiveEndpoint.DisplayName : "Aukai";
            var statusLabel = _controller.Status switch
            {
                ConnectionStatus.Online => "● Online",
                ConnectionStatus.Connecting => "● Conectando...",
                ConnectionStatus.LoginRequired => "● Login necessário",
                ConnectionStatus.Offline => "● Offline",
                _ => "● Desconectado"
            };
            menu.Items.Add(new MenuFlyoutItem { Text = $"{epName} ({statusLabel})", IsEnabled = false });
            menu.Items.Add(new MenuFlyoutSeparator());

            var onboardingItem = new MenuFlyoutItem { Text = "Início / Onboarding" };
            onboardingItem.Click += async (_, __) => await _controller.StartOnboardingAsync(forceOnboarding: true);
            menu.Items.Add(onboardingItem);

            var switchItem = new MenuFlyoutItem { Text = "Trocar assistente / Re-escanear" };
            switchItem.Click += async (_, __) => await _controller.RescanAssistantsAsync();
            menu.Items.Add(switchItem);

            var restartItem = new MenuFlyoutItem { Text = "Reiniciar sessão" };
            restartItem.Click += async (_, __) => await _controller.RestartSessionAsync();
            menu.Items.Add(restartItem);

            var updateItem = new MenuFlyoutItem { Text = "Atualizar assistente" };
            updateItem.Click += async (_, __) =>
            {
                _liveTechLog.Clear();
                await _controller.UpdateAssistantAsync();
            };
            menu.Items.Add(updateItem);

            menu.Items.Add(new MenuFlyoutSeparator());

            var themeSub = new MenuFlyoutSubItem { Text = "Tema" };
            var themeSys = new RadioMenuFlyoutItem { Text = "Seguir o Windows", IsChecked = _themePreference == ElementTheme.Default };
            themeSys.Click += (_, __) => { _themePreference = ElementTheme.Default; ApplyThemeAndIcons(); };
            var themeDark = new RadioMenuFlyoutItem { Text = "Escuro", IsChecked = _themePreference == ElementTheme.Dark };
            themeDark.Click += (_, __) => { _themePreference = ElementTheme.Dark; ApplyThemeAndIcons(); };
            var themeLight = new RadioMenuFlyoutItem { Text = "Claro", IsChecked = _themePreference == ElementTheme.Light };
            themeLight.Click += (_, __) => { _themePreference = ElementTheme.Light; ApplyThemeAndIcons(); };
            themeSub.Items.Add(themeSys);
            themeSub.Items.Add(themeDark);
            themeSub.Items.Add(themeLight);
            menu.Items.Add(themeSub);

            return menu;
        }

        private Button CreateSettingsGearButton()
        {
            var btn = new Button
            {
                Width = 36,
                Height = 36,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                Content = new FontIcon
                {
                    Glyph = "\uE713",
                    FontFamily = FluentIconFont,
                    FontSize = 18,
                    Foreground = GetMutedBrush()
                },
                Flyout = BuildSettingsMenuFlyout()
            };
            ToolTipService.SetToolTip(btn, "Configurações do assistente");
            return btn;
        }

        private void UpdateHeaderTooltip()
        {
            var epName = _controller.ActiveEndpoint != null ? _controller.ActiveEndpoint.DisplayName : "Aukai";
            var status = _controller.Status switch
            {
                ConnectionStatus.Online => "Online",
                ConnectionStatus.Connecting => "Conectando...",
                ConnectionStatus.LoginRequired => "Login necessário",
                ConnectionStatus.Offline => "Offline",
                _ => "Pronto"
            };
            ToolTipService.SetToolTip(AukaiPillBorder, $"{epName} — {status}");
        }

        private void RenderCurrentScreen()
        {
            if (_chatInput != null && _controller.CurrentScreen == AppScreenState.Chat)
            {
                _chatDraftText = _chatInput.Text ?? string.Empty;
            }
            if (_controller.CurrentScreen != AppScreenState.Chat)
            {
                ResetFileViewerState();
            }

            UpdateHeaderTooltip();

            bool hideBrandHeader = _controller.CurrentScreen == AppScreenState.Onboarding
                || _controller.CurrentScreen == AppScreenState.NewEnvironmentSetup;
            BrandHeaderStack.Visibility = hideBrandHeader ? Visibility.Collapsed : Visibility.Visible;
            if (hideBrandHeader)
            {
                AppTitleBarDragArea.Height = 36;
                AppTitleBarDragArea.Padding = new Thickness(0);
            }
            else
            {
                AppTitleBarDragArea.Height = double.NaN;
                AppTitleBarDragArea.Padding = new Thickness(0, 24, 0, 10);
                UpdateAvatarImage(IsDarkAppTheme());
            }

            BodyHost.Content = _controller.CurrentScreen switch
            {
                AppScreenState.Onboarding => BuildOnboardingView(),
                AppScreenState.NewEnvironmentSetup => BuildNewEnvironmentSetupView(),
                AppScreenState.Discovering => BuildDiscoveringView(),
                AppScreenState.WelcomeChoice => BuildWelcomeChoiceView(),
                AppScreenState.RemoteSuggested => BuildRemoteSuggestedView(),
                AppScreenState.MultipleAssistants => BuildMultipleAssistantsView(),
                AppScreenState.DefaultOffline => BuildDefaultOfflineView(),
                AppScreenState.PreparingLocal => BuildPreparingLocalView(),
                AppScreenState.LoginRequired => BuildLoginRequiredView(),
                AppScreenState.Chat => BuildChatView(),
                AppScreenState.Error => BuildErrorView(),
                _ => BuildOnboardingView()
            };
        }

        private UIElement BuildOnboardingView()
        {
            var panel = new StackPanel { Spacing = 12 };
            var localEp = _controller.LocalOnboardingEndpoint;
            var checking = _controller.IsCheckingLocalOnboarding;

            // 1. Conectar ao assistente local (verificado sem conectar automaticamente)
            var localCard = new Border
            {
                Background = GetInputBg(),
                BorderBrush = GetCardBorder(),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 12, 14, 12)
            };
            var localStack = new StackPanel { Spacing = 8 };

            var localHeader = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (checking)
            {
                localHeader.Children.Add(new ProgressRing { IsActive = true, Width = 16, Height = 16 });
                localHeader.Children.Add(new TextBlock
                {
                    Text = "Verificando se já existe um assistente local em execução...",
                    FontSize = 13,
                    Foreground = GetMutedBrush(),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            else if (localEp != null)
            {
                localHeader.Children.Add(new TextBlock
                {
                    Text = localEp.IsAuthenticated
                        ? "● Assistente local encontrado (Pronto)"
                        : "● Assistente local encontrado (Login necessário)",
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = localEp.IsAuthenticated ? OnlineBrush : WarnBrush
                });
            }
            else
            {
                localHeader.Children.Add(new TextBlock
                {
                    Text = "Nenhum assistente local em execução encontrado.",
                    FontSize = 13,
                    Foreground = GetMutedBrush()
                });
            }
            localStack.Children.Add(localHeader);

            var localBtnRow = new Grid { ColumnSpacing = 8 };
            localBtnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            localBtnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var connectLocalBtn = localEp != null
                ? CreateAccentButton(localEp.IsAuthenticated ? "Conectar ao assistente local" : "Fazer Login no assistente local")
                : new Button { Content = "Conectar ao assistente local" };
            connectLocalBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            connectLocalBtn.IsEnabled = !checking && localEp != null;
            connectLocalBtn.Click += async (_, __) => await _controller.ConnectToLocalOnboardingAsync();
            Grid.SetColumn(connectLocalBtn, 0);
            localBtnRow.Children.Add(connectLocalBtn);

            var recheckLocalBtn = new Button
            {
                Content = "Verificar",
                IsEnabled = !checking
            };
            ToolTipService.SetToolTip(recheckLocalBtn, "Verificar novamente se há um container local rodando");
            recheckLocalBtn.Click += async (_, __) => await _controller.StartOnboardingAsync(forceOnboarding: true);
            Grid.SetColumn(recheckLocalBtn, 1);
            localBtnRow.Children.Add(recheckLocalBtn);

            localStack.Children.Add(localBtnRow);
            localCard.Child = localStack;
            panel.Children.Add(localCard);

            // 2. Procurar na rede (desabilitado nesta etapa)
            var scanNetworkBtn = new Button
            {
                Content = "Procurar na rede (Em breve)",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                IsEnabled = false
            };
            ToolTipService.SetToolTip(scanNetworkBtn, "A busca de assistentes na rede privada será disponibilizada em uma próxima etapa.");
            panel.Children.Add(scanNetworkBtn);

            // 3. Configurar um novo assistente
            var setupNewBtn = localEp == null
                ? CreateAccentButton("Configurar um novo assistente")
                : new Button { Content = "Configurar um novo assistente" };
            setupNewBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            setupNewBtn.Click += async (_, __) => await _controller.OpenNewEnvironmentSetupAsync();
            panel.Children.Add(setupNewBtn);

            return BuildCenteredCard(
                "Bem-vindo ao Aukai",
                "Escolha como deseja começar. Nenhuma conexão ou instalação acontece sem a sua confirmação:",
                panel);
        }

        private UIElement BuildNewEnvironmentSetupView()
        {
            var panel = new StackPanel { Spacing = 12 };
            var report = _controller.EnvironmentReport;
            var checking = _controller.IsCheckingEnvironment;
            var activeStep = _controller.ActiveSetupStep;
            var isBusy = checking || activeStep.HasValue;
            var awaitingReboot = _controller.IsSetupCompleteAwaitingReboot;
            var isEnvReady = report != null && report.IsReadyToAdvance;

            // Botão superior: "Executar tudo" ocioso -> "Cancelar <tarefa>" durante a execução
            Button topActionBtn;
            if (activeStep.HasValue)
            {
                var taskLabel = activeStep == SetupStepKind.Wsl
                    ? "instalação do WSL"
                    : "instalação do Docker Desktop";
                topActionBtn = new Button
                {
                    Content = "Cancelar " + taskLabel,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    IsEnabled = true
                };
                topActionBtn.Click += (_, __) => _controller.CancelPendingSetupOperation();
            }
            else
            {
                topActionBtn = CreateAccentButton("Executar tudo");
                topActionBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
                topActionBtn.IsEnabled = !isBusy && report != null && report.HasExecutablePendingSteps;
                topActionBtn.Click += async (_, __) => await ConfirmAndRunAllSetupAsync();
            }
            panel.Children.Add(topActionBtn);

            if (checking && report == null)
            {
                var checkingRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                checkingRow.Children.Add(new ProgressRing { IsActive = true, Width = 18, Height = 18 });
                checkingRow.Children.Add(new TextBlock
                {
                    Text = "Verificando WSL, Docker Desktop e winget neste computador...",
                    FontSize = 13,
                    Foreground = GetMutedBrush(),
                    VerticalAlignment = VerticalAlignment.Center
                });
                panel.Children.Add(checkingRow);
            }
            else if (report != null)
            {
                // Etapa 1: WSL
                var wslActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                if (!report.IsWslReady)
                {
                    var installWslBtn = new Button
                    {
                        Content = activeStep == SetupStepKind.Wsl ? "Instalando WSL..." : "Instalar WSL",
                        IsEnabled = !isBusy
                    };
                    installWslBtn.Click += async (_, __) => await _controller.RunWslInstallAsync();
                    wslActions.Children.Add(installWslBtn);
                }

                panel.Children.Add(BuildSetupStepCard(
                    "1. WSL (Subsistema do Windows para Linux)",
                    activeStep == SetupStepKind.Wsl ? RuntimeCheckStatus.Installing : report.WslStatus,
                    report.IsWslReady
                        ? report.WslDetail
                        : "Pré-requisito do Docker Desktop no Windows. Ao clicar, o Windows instalará e habilitará o WSL.",
                    wslActions));

                // Etapa 2: Docker Desktop
                var dockerActions = new StackPanel { Spacing = 8 };
                if (!report.IsDockerInstalled)
                {
                    var dockerButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };

                    var siteBtn = new Button
                    {
                        Content = "Baixar pelo site oficial",
                        IsEnabled = !isBusy
                    };
                    ToolTipService.SetToolTip(siteBtn, "Abre o site oficial do Docker Desktop no navegador para download manual");
                    siteBtn.Click += (_, __) => _controller.OpenDockerOfficialSite();
                    dockerButtons.Children.Add(siteBtn);

                    var wingetBtn = new Button
                    {
                        Content = activeStep == SetupStepKind.Docker ? "Instalando via winget..." : "Instalar via winget",
                        IsEnabled = !isBusy && report.WingetAvailable
                    };
                    ToolTipService.SetToolTip(wingetBtn, "Baixa e instala o Docker Desktop usando o gerenciador oficial winget do Windows");
                    wingetBtn.Click += async (_, __) => await _controller.RunDockerWingetInstallAsync();
                    dockerButtons.Children.Add(wingetBtn);

                    dockerActions.Children.Add(dockerButtons);

                    if (!report.WingetAvailable)
                    {
                        dockerActions.Children.Add(new TextBlock
                        {
                            Text = report.WingetDetail,
                            FontSize = 12,
                            Foreground = WarnBrush,
                            TextWrapping = TextWrapping.Wrap
                        });
                    }
                }

                panel.Children.Add(BuildSetupStepCard(
                    "2. Docker Desktop",
                    activeStep == SetupStepKind.Docker ? RuntimeCheckStatus.Installing : report.DockerStatus,
                    report.IsDockerInstalled
                        ? report.DockerDetail
                        : "Necessário para rodar o assistente isolado neste computador. Escolha baixar pelo site oficial ou instalar via winget.",
                    dockerActions));
            }

            if (activeStep.HasValue)
            {
                panel.Children.Add(new ProgressBar { IsIndeterminate = true });
                panel.Children.Add(new TextBlock
                {
                    Text = _controller.SetupStatusMessage ?? "Executando etapa...",
                    FontSize = 12.5,
                    Foreground = GetPrimaryBrush(),
                    TextWrapping = TextWrapping.Wrap
                });
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(_controller.SetupErrorMessage))
                {
                    panel.Children.Add(new InfoBar
                    {
                        IsOpen = true,
                        IsClosable = false,
                        Severity = InfoBarSeverity.Error,
                        Message = _controller.SetupErrorMessage
                    });
                }
                else if (!string.IsNullOrWhiteSpace(_controller.SetupStatusMessage))
                {
                    panel.Children.Add(new InfoBar
                    {
                        IsOpen = true,
                        IsClosable = false,
                        Severity = InfoBarSeverity.Informational,
                        Message = _controller.SetupStatusMessage
                    });
                }
            }

            // Ações explícitas de navegação / revalidação / ação principal (Criar novo assistente ou Reiniciar após instalação)
            var footerRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 4, 0, 0) };

            var backBtn = new Button
            {
                Content = "Voltar",
                IsEnabled = !isBusy
            };
            backBtn.Click += async (_, __) => await _controller.StartOnboardingAsync(forceOnboarding: true);
            footerRow.Children.Add(backBtn);

            var recheckBtn = new Button
            {
                Content = "Verificar novamente",
                IsEnabled = !isBusy && !awaitingReboot && !isEnvReady
            };
            recheckBtn.Click += async (_, __) => await _controller.RefreshEnvironmentCheckAsync();
            footerRow.Children.Add(recheckBtn);

            if (awaitingReboot)
            {
                var rebootBtn = CreateAccentButton("Reiniciar computador");
                rebootBtn.IsEnabled = !isBusy;
                rebootBtn.Click += async (_, __) => await ConfirmAndRebootComputerAsync();
                footerRow.Children.Add(rebootBtn);
            }
            else
            {
                var createBtn = CreateAccentButton("Criar novo assistente");
                createBtn.IsEnabled = !isBusy && isEnvReady;
                createBtn.Click += async (_, __) =>
                {
                    _liveTechLog.Clear();
                    await _controller.CreateLocalAssistantFromSetupAsync();
                };
                footerRow.Children.Add(createBtn);
            }

            panel.Children.Add(footerRow);

            return BuildCenteredCard(
                "Configurar um novo assistente",
                "Verificamos se seu computador já possui os pré-requisitos para criar o assistente local.",
                panel);
        }

        private Border BuildSetupStepCard(string title, RuntimeCheckStatus status, string description, UIElement actions)
        {
            var statusText = status switch
            {
                RuntimeCheckStatus.Ready => "Pronto",
                RuntimeCheckStatus.Stopped => "Instalado (Parado)",
                RuntimeCheckStatus.Missing => "Não instalado",
                RuntimeCheckStatus.Installing => "Em andamento...",
                RuntimeCheckStatus.Checking => "Verificando...",
                RuntimeCheckStatus.Error => "Erro",
                _ => "Desconhecido"
            };
            var statusBrush = status switch
            {
                RuntimeCheckStatus.Ready => OnlineBrush,
                RuntimeCheckStatus.Stopped => OnlineBrush,
                RuntimeCheckStatus.Installing => WarnBrush,
                RuntimeCheckStatus.Error => ErrorBrush,
                _ => WarnBrush
            };

            var stack = new StackPanel { Spacing = 6 };

            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleTb = new TextBlock
            {
                Text = title,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = GetPrimaryBrush(),
                TextWrapping = TextWrapping.Wrap
            };
            Grid.SetColumn(titleTb, 0);
            header.Children.Add(titleTb);

            var badgeTb = new TextBlock
            {
                Text = statusText,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = statusBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            Grid.SetColumn(badgeTb, 1);
            header.Children.Add(badgeTb);

            stack.Children.Add(header);

            stack.Children.Add(new TextBlock
            {
                Text = description,
                FontSize = 12.5,
                Foreground = GetMutedBrush(),
                TextWrapping = TextWrapping.Wrap
            });

            if (actions is Panel p && p.Children.Count > 0)
            {
                stack.Children.Add(actions);
            }

            return new Border
            {
                Background = GetInputBg(),
                BorderBrush = GetCardBorder(),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 12, 14, 12),
                Child = stack
            };
        }

        private async Task ConfirmAndRunAllSetupAsync()
        {
            var report = _controller.EnvironmentReport;
            if (report == null) return;

            var stepsSummary = new StringBuilder();
            stepsSummary.AppendLine("Tem certeza que deseja executar tudo? Vários pacotes serão baixados.");
            stepsSummary.AppendLine();
            stepsSummary.Append("Etapas pendentes: ");
            if (!report.IsWslReady && !report.IsDockerInstalled)
            {
                if (report.WingetAvailable)
                {
                    stepsSummary.Append("1. WSL → 2. Docker Desktop (via winget).");
                }
                else
                {
                    stepsSummary.Append("1. WSL (o Docker Desktop precisará ser baixado pelo site oficial, pois o winget não está disponível).");
                }
            }
            else if (!report.IsWslReady)
            {
                stepsSummary.Append("1. WSL.");
            }
            else
            {
                stepsSummary.Append("2. Docker Desktop (via winget).");
            }

            var dialog = new ContentDialog
            {
                Title = "Executar tudo",
                Content = stepsSummary.ToString(),
                PrimaryButtonText = "Executar tudo",
                CloseButtonText = "Cancelar",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = Content.XamlRoot
            };

            ContentDialogResult result;
            try
            {
                result = await dialog.ShowAsync();
            }
            catch
            {
                return;
            }

            if (result == ContentDialogResult.Primary)
            {
                await _controller.RunAllSetupConfirmedAsync();
            }
        }

        private async Task ConfirmAndRebootComputerAsync()
        {
            var dialog = new ContentDialog
            {
                Title = "Reiniciar computador",
                Content = "Deseja reiniciar o computador agora para finalizar a ativação do WSL e do Docker Desktop? Salve seus arquivos abertos antes de continuar.",
                PrimaryButtonText = "Reiniciar agora",
                CloseButtonText = "Cancelar",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = Content.XamlRoot
            };

            ContentDialogResult result;
            try
            {
                result = await dialog.ShowAsync();
            }
            catch
            {
                return;
            }

            if (result == ContentDialogResult.Primary)
            {
                await _controller.RebootComputerAsync();
            }
        }

        private UIElement BuildDiscoveringView()
        {
            var ring = new ProgressRing { IsActive = true, Width = 32, Height = 32, HorizontalAlignment = HorizontalAlignment.Left };
            return BuildCenteredCard(
                "Procurando assistente...",
                "Verificando se já existe um Aukai disponível neste computador ou na sua rede privada.",
                ring);
        }

        private UIElement BuildWelcomeChoiceView()
        {
            var panel = new StackPanel { Spacing = 12 };

            var startLocalBtn = CreateAccentButton("Iniciar neste computador");
            startLocalBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            startLocalBtn.Click += async (_, __) =>
            {
                _liveTechLog.Clear();
                await _controller.StartLocalAsync(false);
            };
            panel.Children.Add(startLocalBtn);
            panel.Children.Add(BuildManualConnectBox("Conectar a outro dispositivo"));

            return BuildCenteredCard(
                "Bem-vindo ao Aukai",
                "Nenhum assistente em execução foi encontrado agora. Escolha como deseja começar:",
                panel);
        }

        private UIElement BuildRemoteSuggestedView()
        {
            var ep = _controller.ActiveEndpoint;
            var panel = new StackPanel { Spacing = 12 };

            var connectBtn = CreateAccentButton("Conectar a " + ep.DisplayName);
            connectBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            connectBtn.Click += async (_, __) => await _controller.ConnectToEndpointAsync(ep);
            panel.Children.Add(connectBtn);

            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var localBtn = new Button { Content = "Iniciar neste computador" };
            localBtn.Click += async (_, __) =>
            {
                _liveTechLog.Clear();
                await _controller.StartLocalAsync(false);
            };
            var rescanBtn = new Button { Content = "Procurar novamente" };
            rescanBtn.Click += async (_, __) => await _controller.RescanAssistantsAsync();
            row.Children.Add(localBtn);
            row.Children.Add(rescanBtn);
            panel.Children.Add(row);

            panel.Children.Add(new Expander
            {
                Header = "Informar outro endereço",
                IsExpanded = false,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = BuildManualConnectBox("Endereço do assistente")
            });

            return BuildCenteredCard(
                "Assistente encontrado na rede privada",
                $"Encontramos {ep.DisplayName} pronto para uso. Você pode conectar diretamente sem iniciar nada neste computador.",
                panel);
        }

        private UIElement BuildMultipleAssistantsView()
        {
            var panel = new StackPanel { Spacing = 10 };

            foreach (var ep in _controller.DiscoveredEndpoints)
            {
                var captured = ep;
                var card = new Border
                {
                    Background = GetInputBg(),
                    BorderBrush = GetCardBorder(),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(14, 12, 14, 12)
                };

                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var info = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
                info.Children.Add(new TextBlock { Text = captured.DisplayName, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = GetPrimaryBrush() });
                info.Children.Add(new TextBlock
                {
                    Text = $"{captured.OriginLabel}  •  {captured.StatusLabel}",
                    FontSize = 12,
                    Foreground = captured.IsAuthenticated ? OnlineBrush : WarnBrush
                });
                Grid.SetColumn(info, 0);
                grid.Children.Add(info);

                var actionBtn = CreateAccentButton(captured.IsAuthenticated ? "Conectar" : "Fazer Login no Antigravity");
                actionBtn.Click += async (_, __) => await _controller.ConnectToEndpointAsync(captured);
                Grid.SetColumn(actionBtn, 1);
                grid.Children.Add(actionBtn);

                card.Child = grid;
                panel.Children.Add(card);
            }

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 4, 0, 0) };
            var startLocal = new Button { Content = "Iniciar neste computador" };
            startLocal.Click += async (_, __) =>
            {
                _liveTechLog.Clear();
                await _controller.StartLocalAsync(false);
            };
            var rescan = new Button { Content = "Re-escanear" };
            rescan.Click += async (_, __) => await _controller.RescanAssistantsAsync();
            actions.Children.Add(startLocal);
            actions.Children.Add(rescan);
            panel.Children.Add(actions);

            panel.Children.Add(new Expander
            {
                Header = "Informar outro endereço",
                IsExpanded = false,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = BuildManualConnectBox("Endereço do assistente")
            });

            return BuildCenteredCard(
                "Escolha qual assistente conectar",
                "Selecione um dos assistentes disponíveis abaixo:",
                panel);
        }

        private UIElement BuildDefaultOfflineView()
        {
            var ep = _controller.ActiveEndpoint;
            var name = ep != null ? ep.DisplayName : "seu assistente padrão";
            var panel = new StackPanel { Spacing = 10 };

            var retryBtn = CreateAccentButton("Tentar novamente");
            retryBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            retryBtn.Click += async (_, __) => await _controller.RetryLastActionAsync();
            panel.Children.Add(retryBtn);

            var searchBtn = new Button { Content = "Procurar outro assistente", HorizontalAlignment = HorizontalAlignment.Stretch };
            searchBtn.Click += async (_, __) => await _controller.RescanAssistantsAsync();
            panel.Children.Add(searchBtn);

            var localBtn = new Button { Content = "Iniciar neste computador", HorizontalAlignment = HorizontalAlignment.Stretch };
            localBtn.Click += async (_, __) =>
            {
                _liveTechLog.Clear();
                await _controller.StartLocalAsync(false);
            };
            panel.Children.Add(localBtn);

            return BuildCenteredCard(
                "Assistente indisponível no momento",
                $"Não foi possível alcançar {name}. Ele pode estar desligado ou fora da rede privada.",
                panel);
        }

        private UIElement BuildPreparingLocalView()
        {
            var panel = new StackPanel { Spacing = 12 };

            _prepStageTitle = new TextBlock
            {
                Text = _controller.LastProgress != null ? LocalEnvProgress.StageTitle(_controller.LastProgress.Stage) : "Verificando ambiente",
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = GetPrimaryBrush()
            };
            panel.Children.Add(_prepStageTitle);

            _prepMessage = new TextBlock
            {
                Text = _controller.LastProgress != null ? _controller.LastProgress.HumanMessage : "Preparando o ambiente local do assistente...",
                FontSize = 13.5,
                Foreground = GetMutedBrush(),
                TextWrapping = TextWrapping.Wrap
            };
            panel.Children.Add(_prepMessage);

            panel.Children.Add(new ProgressBar { IsIndeterminate = true });

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var cancelBtn = new Button { Content = "Cancelar" };
            cancelBtn.Click += (_, __) => _controller.CancelPendingLocalOperation();
            var retryBtn = new Button { Content = "Tentar novamente" };
            retryBtn.Click += async (_, __) =>
            {
                _liveTechLog.Clear();
                await _controller.RetryLastActionAsync();
            };
            btnRow.Children.Add(cancelBtn);
            btnRow.Children.Add(retryBtn);
            panel.Children.Add(btnRow);

            _prepTechLogBox = new TextBox
            {
                Text = _liveTechLog.ToString(),
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Height = 140,
                FontFamily = MonoFont,
                FontSize = 11.5
            };
            ScrollViewer.SetVerticalScrollBarVisibility(_prepTechLogBox, ScrollBarVisibility.Auto);
            panel.Children.Add(new Expander
            {
                Header = "Ver detalhes técnicos",
                IsExpanded = false,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = _prepTechLogBox
            });

            return BuildCenteredCard(
                "Preparando o Aukai",
                "Etapas: Verificando ambiente → Preparando assistente → Conectando",
                panel);
        }

        private void UpdatePreparationProgress(LocalEnvProgress progress)
        {
            if (progress == null) return;
            if (!string.IsNullOrEmpty(progress.TechnicalLine))
            {
                _liveTechLog.AppendLine(progress.TechnicalLine);
            }
            if (_prepStageTitle != null)
            {
                _prepStageTitle.Text = LocalEnvProgress.StageTitle(progress.Stage);
            }
            if (_prepMessage != null && !string.IsNullOrEmpty(progress.HumanMessage))
            {
                _prepMessage.Text = progress.HumanMessage;
            }
            if (_prepTechLogBox != null)
            {
                _prepTechLogBox.Text = _liveTechLog.ToString();
            }
        }

        private UIElement BuildLoginRequiredView()
        {
            var panel = new StackPanel { Spacing = 12 };
            var hasUrl = !string.IsNullOrEmpty(_controller.ActiveLoginUrl);

            if (!hasUrl)
            {
                var startLoginBtn = CreateAccentButton("Fazer Login no Antigravity");
                startLoginBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
                startLoginBtn.Click += async (_, __) =>
                {
                    var res = await _controller.StartGuidedLoginAsync();
                    if (!string.IsNullOrEmpty(res.LoginUrl))
                    {
                        OpenUrlInBrowser(res.LoginUrl);
                    }
                };
                panel.Children.Add(startLoginBtn);
            }
            else
            {
                var openBrowserBtn = new Button
                {
                    Content = "Abrir página de login no navegador",
                    HorizontalAlignment = HorizontalAlignment.Stretch
                };
                openBrowserBtn.Click += (_, __) => OpenUrlInBrowser(_controller.ActiveLoginUrl);
                panel.Children.Add(openBrowserBtn);

                panel.Children.Add(new TextBlock
                {
                    Text = "Cole abaixo o código de autorização exibido após concluir o login no navegador:",
                    FontSize = 13,
                    Foreground = GetMutedBrush(),
                    TextWrapping = TextWrapping.Wrap
                });

                var codeBox = new TextBox { PlaceholderText = "Cole o código de autorização aqui" };
                panel.Children.Add(codeBox);

                var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                var submitBtn = CreateAccentButton("Concluir login");
                submitBtn.Click += async (_, __) => await _controller.SubmitLoginCodeAsync(codeBox.Text);
                var cancelBtn = new Button { Content = "Cancelar" };
                cancelBtn.Click += async (_, __) => await _controller.CancelLoginAsync();
                btnRow.Children.Add(submitBtn);
                btnRow.Children.Add(cancelBtn);
                panel.Children.Add(btnRow);
            }

            if (!string.IsNullOrEmpty(_controller.LastHumanError))
            {
                panel.Children.Add(new InfoBar
                {
                    IsOpen = true,
                    IsClosable = false,
                    Severity = InfoBarSeverity.Error,
                    Message = _controller.LastHumanError
                });
            }

            return BuildCenteredCard(
                "Login necessário",
                "Para continuar, conclua o login oficial na sua conta Antigravity. A interface nunca armazena suas credenciais.",
                panel);
        }

        private UIElement BuildChatView()
        {
            var isDark = IsDarkAppTheme();
            var rootSplit = new Grid();
            rootSplit.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 260 });
            rootSplit.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            if (_controller.Status == ConnectionStatus.Offline)
            {
                var actionPanel = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    Margin = new Thickness(0, 0, 0, 10)
                };
                var retryBtn = CreateAccentButton("Tentar novamente");
                retryBtn.Click += async (_, __) => await _controller.RetryLastActionAsync();
                var switchBtn = new Button { Content = "Trocar assistente" };
                switchBtn.Click += async (_, __) => await _controller.RescanAssistantsAsync();
                actionPanel.Children.Add(retryBtn);
                actionPanel.Children.Add(switchBtn);

                var infoBar = new InfoBar
                {
                    IsOpen = true,
                    IsClosable = false,
                    Severity = InfoBarSeverity.Error,
                    Title = "Conexão interrompida",
                    Message = "A conexão com o assistente foi perdida. Sua conversa continua preservada.",
                    Content = actionPanel,
                    Margin = new Thickness(20, 6, 20, 0)
                };
                Grid.SetRow(infoBar, 0);
                grid.Children.Add(infoBar);
            }

            _chatStack = new StackPanel { Padding = new Thickness(22, 8, 22, 16), Spacing = 14 };
            foreach (var msg in _controller.GetMessagesSnapshot())
            {
                _chatStack.Children.Add(CreateMessageBlock(msg, isDark));
            }

            if (_isSending && _streamingBuffer != null && _streamingBuffer.Length > 0)
            {
                _streamingBubble = CreateAssistantBubbleCard(_streamingBuffer.ToString(), isDark);
                _chatStack.Children.Add(WrapWithTimestamp(_streamingBubble, DateTime.Now, false));
            }

            _typingPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Visibility = _isSending ? Visibility.Visible : Visibility.Collapsed,
                Margin = new Thickness(4, 2, 0, 4)
            };
            _typingPanel.Children.Add(new ProgressRing { IsActive = true, Width = 15, Height = 15 });
            _typingPanel.Children.Add(new TextBlock
            {
                Text = "Aukai está respondendo...",
                Foreground = GetMutedBrush(),
                FontFamily = UiFont,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            });
            _chatStack.Children.Add(_typingPanel);

            if (_chatScroll != null)
            {
                _chatScroll.ViewChanged -= OnChatScrollViewChanged;
            }
            _chatInitialScrollPending = true;
            _isLoadingOlderHistory = false;
            var newScroll = new ScrollViewer
            {
                Content = _chatStack,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            newScroll.ViewChanged += OnChatScrollViewChanged;
            RoutedEventHandler onLoaded = null;
            onLoaded = (_, __) =>
            {
                newScroll.Loaded -= onLoaded;
                if (newScroll != _chatScroll) return;
                newScroll.UpdateLayout();
                newScroll.ChangeView(null, newScroll.ScrollableHeight, null, true);
                if (!_isSending) _chatInput?.Focus(FocusState.Programmatic);
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (newScroll == _chatScroll)
                    {
                        _chatInitialScrollPending = false;
                    }
                });
            };
            newScroll.Loaded += onLoaded;
            _chatScroll = newScroll;
            Grid.SetRow(_chatScroll, 1);
            grid.Children.Add(_chatScroll);

            // Bottombar matching Fluent 2 mockup: input pill with embedded Send icon + outside Settings gear
            var bottomGrid = new Grid
            {
                Padding = new Thickness(18, 8, 16, 16),
                ColumnSpacing = 8
            };
            bottomGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bottomGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var inputContainer = new Border
            {
                Background = GetInputBg(),
                BorderBrush = GetInputBorder(),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 3, 6, 3)
            };

            var inputInner = new Grid();
            inputInner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            inputInner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _chatInput = new TextBox
            {
                PlaceholderText = "Pergunte qualquer coisa ao Aukai...",
                Text = _chatDraftText ?? string.Empty,
                FontFamily = UiFont,
                FontSize = 13.5,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 120,
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(2, 6, 6, 6),
                VerticalAlignment = VerticalAlignment.Center
            };
            _chatInput.TextChanged += (_, __) => { _chatDraftText = _chatInput.Text ?? string.Empty; };
            _chatInput.Resources["TextControlBackgroundPointerOver"] = new SolidColorBrush(Colors.Transparent);
            _chatInput.Resources["TextControlBackgroundFocused"] = new SolidColorBrush(Colors.Transparent);
            _chatInput.Resources["TextControlBorderBrush"] = new SolidColorBrush(Colors.Transparent);
            _chatInput.Resources["TextControlBorderBrushPointerOver"] = new SolidColorBrush(Colors.Transparent);
            _chatInput.Resources["TextControlBorderBrushFocused"] = new SolidColorBrush(Colors.Transparent);
            _chatInput.PreviewKeyDown += async (_, e) =>
            {
                if (e.Key == VirtualKey.Enter)
                {
                    var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift);
                    if ((shift & CoreVirtualKeyStates.Down) == 0)
                    {
                        e.Handled = true;
                        await HandleSendAsync();
                    }
                }
            };
            Grid.SetColumn(_chatInput, 0);
            inputInner.Children.Add(_chatInput);

            _sendButton = new Button
            {
                Width = 32,
                Height = 32,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                IsEnabled = !_isSending && _controller.Status == ConnectionStatus.Online,
                Content = new FontIcon
                {
                    Glyph = "\uE724",
                    FontFamily = FluentIconFont,
                    FontSize = 16,
                    Foreground = GetPrimaryBrush()
                }
            };
            ToolTipService.SetToolTip(_sendButton, "Enviar mensagem");
            _sendButton.Click += async (_, __) => await HandleSendAsync();
            Grid.SetColumn(_sendButton, 1);
            inputInner.Children.Add(_sendButton);

            inputContainer.Child = inputInner;
            Grid.SetColumn(inputContainer, 0);
            bottomGrid.Children.Add(inputContainer);

            var settingsBtn = CreateSettingsGearButton();
            Grid.SetColumn(settingsBtn, 1);
            bottomGrid.Children.Add(settingsBtn);

            Grid.SetRow(bottomGrid, 2);
            grid.Children.Add(bottomGrid);

            Grid.SetColumn(grid, 0);
            rootSplit.Children.Add(grid);

            _fileViewerHost = new Border
            {
                Width = 440,
                Margin = new Thickness(0, 8, 16, 16),
                Background = GetCardBg(),
                BorderBrush = GetCardBorder(),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Visibility = _isFileViewerOpen ? Visibility.Visible : Visibility.Collapsed
            };
            rootSplit.SizeChanged += (_, e) =>
            {
                if (_fileViewerHost != null && e.NewSize.Width > 0)
                {
                    double availableForViewer = Math.Max(220, e.NewSize.Width - 260 - 16);
                    double desired = Math.Floor(e.NewSize.Width * 0.46);
                    _fileViewerHost.Width = Math.Max(220, Math.Min(480, Math.Min(desired, availableForViewer)));
                }
            };
            Grid.SetColumn(_fileViewerHost, 1);
            rootSplit.Children.Add(_fileViewerHost);

            if (_isFileViewerOpen)
            {
                RefreshFileViewerContent();
            }

            return rootSplit;
        }

        private void OnChatScrollViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
        {
            if (!ReferenceEquals(sender, _chatScroll) || _chatInitialScrollPending || _isLoadingOlderHistory || _chatScroll == null || _chatStack == null)
            {
                return;
            }
            if (e.IsIntermediate || _chatScroll.ScrollableHeight <= 0 || !_controller.HasMoreHistory || _chatScroll.VerticalOffset > 24)
            {
                return;
            }

            _isLoadingOlderHistory = true;
            var activeScroll = _chatScroll;
            double prevScrollable = activeScroll.ScrollableHeight;
            double prevOffset = activeScroll.VerticalOffset;

            var older = _controller.LoadOlderMessages();
            if (older.Count > 0)
            {
                bool isDark = IsDarkAppTheme();
                for (int i = 0; i < older.Count; i++)
                {
                    _chatStack.Children.Insert(i, CreateMessageBlock(older[i], isDark));
                }

                _chatStack.UpdateLayout();
                activeScroll.UpdateLayout();
                double delta = Math.Max(0, activeScroll.ScrollableHeight - prevScrollable);
                activeScroll.ChangeView(null, prevOffset + delta, null, true);
            }

            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (activeScroll == _chatScroll)
                {
                    _isLoadingOlderHistory = false;
                }
            });
        }

        private async Task HandleSendAsync()
        {
            if (_isSending || _chatInput == null) return;
            var text = _chatInput.Text.Trim();
            if (string.IsNullOrEmpty(text)) return;

            _isSending = true;
            _streamingGeneration++;
            _chatDraftText = string.Empty;
            _chatInput.Text = string.Empty;
            if (_sendButton != null) _sendButton.IsEnabled = false;
            _streamingBuffer = new StringBuilder();
            _streamingBubble = null;
            _lastStreamRenderMs = 0;
            _streamRenderScheduled = false;
            if (_typingPanel != null) _typingPanel.Visibility = Visibility.Visible;

            try
            {
                await _controller.SendChatMessageAsync(text);
            }
            catch (Exception ex)
            {
                var dialog = new ContentDialog
                {
                    Title = "Não foi possível enviar",
                    Content = ex.Message,
                    CloseButtonText = "OK",
                    XamlRoot = Content.XamlRoot
                };
                try { await dialog.ShowAsync(); } catch { }
            }
            finally
            {
                _isSending = false;
                _streamingGeneration++;
                _streamRenderScheduled = false;
                _streamingBuffer = null;
                _streamingBubble = null;
                DispatcherQueue.TryEnqueue(RenderCurrentScreen);
            }
        }

        private void AppendStreamingChunk(string chunk)
        {
            if (_chatStack == null || _streamingBuffer == null) return;
            _streamingBuffer.Append(chunk);

            long now = Environment.TickCount64;
            if (_streamingBubble == null || now - _lastStreamRenderMs >= 60)
            {
                RenderStreamingBuffer();
                return;
            }

            if (!_streamRenderScheduled)
            {
                _streamRenderScheduled = true;
                int expectedGen = _streamingGeneration;
                _ = Task.Delay(60).ContinueWith(_ => DispatcherQueue.TryEnqueue(() =>
                {
                    if (expectedGen != _streamingGeneration) return;
                    _streamRenderScheduled = false;
                    RenderStreamingBuffer();
                }));
            }
        }

        private void RenderStreamingBuffer()
        {
            if (_chatStack == null || _streamingBuffer == null || !_isSending || _streamingBuffer.Length == 0) return;
            _lastStreamRenderMs = Environment.TickCount64;

            bool isNewBubble = _streamingBubble == null;
            bool shouldAutoScroll = isNewBubble
                || (_chatScroll != null && (_chatScroll.ScrollableHeight - _chatScroll.VerticalOffset) <= 64);

            var isDark = IsDarkAppTheme();
            var rendered = MarkdownRichTextRenderer.Render(_streamingBuffer.ToString(), isDark, OpenInternalFileReference);
            if (isNewBubble)
            {
                _streamingBubble = new Border
                {
                    Background = GetCardBg(),
                    BorderBrush = GetCardBorder(),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(18, 14, 18, 14),
                    MaxWidth = 640,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Child = rendered
                };
                var wrapped = WrapWithTimestamp(_streamingBubble, DateTime.Now, false);
                var idx = _chatStack.Children.IndexOf(_typingPanel);
                if (idx >= 0) _chatStack.Children.Insert(idx, wrapped);
                else _chatStack.Children.Add(wrapped);
            }
            else
            {
                _streamingBubble.Child = rendered;
            }

            if (shouldAutoScroll)
            {
                _chatScroll?.ChangeView(null, _chatScroll.ScrollableHeight, null);
            }
        }

        private UIElement CreateMessageBlock(ChatMessage msg, bool isDark)
        {
            var isUser = string.Equals(msg.Role, "user", StringComparison.OrdinalIgnoreCase);
            Border bubble;
            if (isUser)
            {
                bubble = new Border
                {
                    Background = GetUserBubbleBg(),
                    BorderBrush = GetUserBubbleBorder(),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(18),
                    Padding = new Thickness(16, 9, 16, 10),
                    MaxWidth = 560,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Child = new TextBlock
                    {
                        Text = msg.Content,
                        FontFamily = UiFont,
                        FontSize = 13.5,
                        Foreground = GetPrimaryBrush(),
                        TextWrapping = TextWrapping.Wrap,
                        IsTextSelectionEnabled = true
                    }
                };
            }
            else
            {
                bubble = CreateAssistantBubbleCard(msg.Content, isDark);
            }

            return WrapWithTimestamp(bubble, msg.Timestamp, isUser);
        }

        private Border CreateAssistantBubbleCard(string markdown, bool isDark)
        {
            return new Border
            {
                Background = GetCardBg(),
                BorderBrush = GetCardBorder(),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(18, 14, 18, 14),
                MaxWidth = 640,
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = MarkdownRichTextRenderer.Render(markdown, isDark, OpenInternalFileReference)
            };
        }

        private void OpenInternalFileReference(MarkdownInlineSpan fileRef)
        {
            if (fileRef == null || string.IsNullOrWhiteSpace(fileRef.FileTarget)) return;
            _ = LoadInternalFileAsync(fileRef, null);
        }

        private void OpenInternalFileReferenceFromDocument(MarkdownInlineSpan fileRef, string currentDocumentPath)
        {
            if (fileRef == null || string.IsNullOrWhiteSpace(fileRef.FileTarget)) return;
            var rawTarget = fileRef.FileTarget;
            var resolved = MarkdownParser.ResolveRelativeFileTarget(currentDocumentPath, rawTarget);
            string fallbackTarget = null;
            if (!string.Equals(resolved, rawTarget, StringComparison.OrdinalIgnoreCase)
                && !rawTarget.StartsWith("./", StringComparison.Ordinal)
                && !rawTarget.StartsWith("../", StringComparison.Ordinal)
                && !rawTarget.StartsWith(".\\", StringComparison.Ordinal)
                && !rawTarget.StartsWith("..\\", StringComparison.Ordinal))
            {
                fallbackTarget = rawTarget;
            }
            var resolvedSpan = new MarkdownInlineSpan(MarkdownInlineKind.FileReference, fileRef.Text)
            {
                FileTarget = resolved,
                StartLine = fileRef.StartLine,
                EndLine = fileRef.EndLine
            };
            _ = LoadInternalFileAsync(resolvedSpan, fallbackTarget);
        }

        private async Task LoadInternalFileAsync(MarkdownInlineSpan fileRef, string fallbackTarget)
        {
            CancelFileViewerRequest();
            var cts = new CancellationTokenSource();
            _fileViewerCts = cts;

            _activeFileRef = fileRef;
            _activeFileResult = null;
            _isFileViewerOpen = true;
            _isFileViewerLoading = true;
            RefreshFileViewerContent();

            try
            {
                var result = await _controller.ReadWorkspaceFileAsync(fileRef.FileTarget, cts.Token);
                if (!result.Success
                    && result.ErrorKind == WorkspaceFileErrorKind.NotFound
                    && !string.IsNullOrWhiteSpace(fallbackTarget)
                    && ReferenceEquals(_fileViewerCts, cts))
                {
                    var fallbackResult = await _controller.ReadWorkspaceFileAsync(fallbackTarget, cts.Token);
                    if (fallbackResult.Success)
                    {
                        result = fallbackResult;
                    }
                }

                if (!ReferenceEquals(_fileViewerCts, cts) || cts.IsCancellationRequested) return;

                _activeFileResult = result;
                _isFileViewerLoading = false;
                RefreshFileViewerContent();
            }
            catch (OperationCanceledException)
            {
                // Superseded by another file click or closed by user
            }
            catch
            {
                if (!ReferenceEquals(_fileViewerCts, cts) || cts.IsCancellationRequested) return;
                _activeFileResult = new WorkspaceFileResult
                {
                    Success = false,
                    ErrorKind = WorkspaceFileErrorKind.Unavailable,
                    HumanError = "Não foi possível carregar o arquivo no momento."
                };
                _isFileViewerLoading = false;
                RefreshFileViewerContent();
            }
            finally
            {
                if (ReferenceEquals(_fileViewerCts, cts))
                {
                    _fileViewerCts = null;
                }
                try { cts.Dispose(); } catch { }
            }
        }

        private void CloseFileViewer()
        {
            ResetFileViewerState();
            if (_fileViewerHost != null)
            {
                _fileViewerHost.Visibility = Visibility.Collapsed;
                _fileViewerHost.Child = null;
            }
        }

        private void ResetFileViewerState()
        {
            CancelFileViewerRequest();
            _isFileViewerOpen = false;
            _isFileViewerLoading = false;
            _activeFileRef = null;
            _activeFileResult = null;
        }

        private void CancelFileViewerRequest()
        {
            var cts = _fileViewerCts;
            _fileViewerCts = null;
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
            }
        }

        private void RefreshFileViewerContent()
        {
            if (_fileViewerHost == null) return;
            if (!_isFileViewerOpen)
            {
                _fileViewerHost.Visibility = Visibility.Collapsed;
                _fileViewerHost.Child = null;
                return;
            }

            bool isDark = IsDarkAppTheme();
            _fileViewerHost.Background = GetCardBg();
            _fileViewerHost.BorderBrush = GetCardBorder();
            _fileViewerHost.Visibility = Visibility.Visible;

            var panelGrid = new Grid();
            panelGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panelGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Header bar: filename + optional relative path/line badge + Copy + Close
            var titleName = (_activeFileResult != null && _activeFileResult.Success && !string.IsNullOrWhiteSpace(_activeFileResult.Name))
                ? _activeFileResult.Name
                : (_activeFileRef != null && !string.IsNullOrWhiteSpace(_activeFileRef.Text) ? _activeFileRef.Text : "Arquivo");

            var subtitleParts = new System.Collections.Generic.List<string>();
            if (_activeFileResult != null && _activeFileResult.Success
                && !string.IsNullOrWhiteSpace(_activeFileResult.Path)
                && !string.Equals(_activeFileResult.Path, titleName, StringComparison.OrdinalIgnoreCase))
            {
                subtitleParts.Add(_activeFileResult.Path);
            }
            if (_activeFileRef != null && _activeFileRef.StartLine.HasValue)
            {
                var rangeLabel = _activeFileRef.EndLine.HasValue && _activeFileRef.EndLine.Value != _activeFileRef.StartLine.Value
                    ? $"Linhas {_activeFileRef.StartLine.Value}–{_activeFileRef.EndLine.Value}"
                    : $"Linha {_activeFileRef.StartLine.Value}";
                subtitleParts.Add(rangeLabel);
            }

            var headerGrid = new Grid
            {
                Padding = new Thickness(16, 12, 10, 10),
                BorderBrush = GetCardBorder(),
                BorderThickness = new Thickness(0, 0, 0, 1),
                ColumnSpacing = 8
            };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(new TextBlock
            {
                Text = titleName,
                FontFamily = MonoFont,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = GetPrimaryBrush(),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (subtitleParts.Count > 0)
            {
                titleStack.Children.Add(new TextBlock
                {
                    Text = string.Join(" · ", subtitleParts),
                    FontFamily = UiFont,
                    FontSize = 11.5,
                    Foreground = GetMutedBrush(),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }
            Grid.SetColumn(titleStack, 0);
            headerGrid.Children.Add(titleStack);

            var headerActions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center
            };

            if (_activeFileResult != null && _activeFileResult.Success)
            {
                var contentToCopy = _activeFileResult.Content ?? string.Empty;
                var copyBtn = new Button
                {
                    Content = "Copiar",
                    FontFamily = UiFont,
                    FontSize = 12,
                    Padding = new Thickness(10, 4, 10, 4),
                    MinHeight = 0,
                    CornerRadius = new CornerRadius(6)
                };
                copyBtn.Click += async (_, __) =>
                {
                    try
                    {
                        if (MarkdownRichTextRenderer.CopyTextToClipboard(contentToCopy))
                        {
                            copyBtn.Content = "Copiado";
                            copyBtn.IsEnabled = false;
                            await Task.Delay(1500);
                            copyBtn.Content = "Copiar";
                            copyBtn.IsEnabled = true;
                        }
                    }
                    catch
                    {
                        // Ignore if panel closed during confirmation
                    }
                };
                headerActions.Children.Add(copyBtn);
            }

            var closeBtn = new Button
            {
                Width = 30,
                Height = 30,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                Content = new FontIcon
                {
                    Glyph = "\uE8BB",
                    FontFamily = FluentIconFont,
                    FontSize = 12,
                    Foreground = GetMutedBrush()
                }
            };
            ToolTipService.SetToolTip(closeBtn, "Fechar visualizador (Esc)");
            closeBtn.Click += (_, __) => CloseFileViewer();
            headerActions.Children.Add(closeBtn);

            Grid.SetColumn(headerActions, 1);
            headerGrid.Children.Add(headerActions);
            Grid.SetRow(headerGrid, 0);
            panelGrid.Children.Add(headerGrid);

            // Body: loading, error, or read-only content
            FrameworkElement bodyElement;
            if (_isFileViewerLoading)
            {
                var loadingStack = new StackPanel
                {
                    Spacing = 12,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Padding = new Thickness(24)
                };
                loadingStack.Children.Add(new ProgressRing { IsActive = true, Width = 28, Height = 28 });
                loadingStack.Children.Add(new TextBlock
                {
                    Text = "Carregando arquivo...",
                    FontFamily = UiFont,
                    FontSize = 13,
                    Foreground = GetMutedBrush(),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                bodyElement = loadingStack;
            }
            else if (_activeFileResult == null || !_activeFileResult.Success)
            {
                var errStack = new StackPanel
                {
                    Spacing = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Padding = new Thickness(24)
                };
                errStack.Children.Add(new TextBlock
                {
                    Text = "Não foi possível visualizar este arquivo",
                    FontFamily = UiFont,
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = GetPrimaryBrush(),
                    TextWrapping = TextWrapping.Wrap
                });
                errStack.Children.Add(new TextBlock
                {
                    Text = (_activeFileResult != null && !string.IsNullOrWhiteSpace(_activeFileResult.HumanError))
                        ? _activeFileResult.HumanError
                        : "Ocorreu um erro ao carregar o arquivo.",
                    FontFamily = UiFont,
                    FontSize = 13,
                    Foreground = GetMutedBrush(),
                    TextWrapping = TextWrapping.Wrap
                });
                var errActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                if (_activeFileResult != null && _activeFileResult.ErrorKind == WorkspaceFileErrorKind.Unavailable && _activeFileRef != null)
                {
                    var retryBtn = CreateAccentButton("Tentar novamente");
                    var refToRetry = _activeFileRef;
                    retryBtn.Click += (_, __) => OpenInternalFileReference(refToRetry);
                    errActions.Children.Add(retryBtn);
                }
                var dismissBtn = new Button { Content = "Fechar" };
                dismissBtn.Click += (_, __) => CloseFileViewer();
                errActions.Children.Add(dismissBtn);
                errStack.Children.Add(errActions);
                bodyElement = errStack;
            }
            else
            {
                UIElement contentControl;
                UIElement highlightTarget = null;
                var ext = _activeFileResult.Extension ?? string.Empty;
                var syntaxLang = MarkdownRichTextRenderer.MapExtensionToSyntaxLanguage(ext);

                if (MarkdownRichTextRenderer.IsMarkdownExtension(ext))
                {
                    var currentDocPath = _activeFileResult.Path;
                    contentControl = MarkdownRichTextRenderer.Render(
                        _activeFileResult.Content,
                        isDark,
                        nestedRef => OpenInternalFileReferenceFromDocument(nestedRef, currentDocPath));
                }
                else if (!string.IsNullOrEmpty(syntaxLang) || (_activeFileRef != null && _activeFileRef.StartLine.HasValue))
                {
                    contentControl = MarkdownRichTextRenderer.RenderCodeDocument(
                        _activeFileResult.Content,
                        syntaxLang,
                        isDark,
                        _activeFileRef != null ? _activeFileRef.StartLine : null,
                        _activeFileRef != null ? _activeFileRef.EndLine : null,
                        out highlightTarget);
                }
                else
                {
                    contentControl = MarkdownRichTextRenderer.RenderPlainTextDocument(_activeFileResult.Content, isDark);
                }

                var padded = new Border
                {
                    Padding = new Thickness(16, 14, 16, 18),
                    Child = contentControl
                };
                var viewerScroll = new ScrollViewer
                {
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    Content = padded
                };

                if (highlightTarget != null)
                {
                    var targetToScroll = highlightTarget;
                    RoutedEventHandler scrollOnLoaded = null;
                    scrollOnLoaded = (_, __) =>
                    {
                        viewerScroll.Loaded -= scrollOnLoaded;
                        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                        {
                            try
                            {
                                targetToScroll.StartBringIntoView(new BringIntoViewOptions
                                {
                                    VerticalAlignmentRatio = 0.25,
                                    HorizontalAlignmentRatio = 0.0,
                                    AnimationDesired = false
                                });
                            }
                            catch
                            {
                                // Ignore if panel closed before layout settled
                            }
                        });
                    };
                    viewerScroll.Loaded += scrollOnLoaded;
                }

                bodyElement = viewerScroll;
            }

            Grid.SetRow(bodyElement, 1);
            panelGrid.Children.Add(bodyElement);
            _fileViewerHost.Child = panelGrid;
        }

        private StackPanel WrapWithTimestamp(Border bubble, DateTime timestamp, bool isUser)
        {
            var wrapper = new StackPanel
            {
                Spacing = 4,
                HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left
            };
            wrapper.Children.Add(new TextBlock
            {
                Text = timestamp.ToString("HH:mm"),
                FontFamily = UiFont,
                FontSize = 11,
                Foreground = GetMutedBrush(),
                HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Margin = new Thickness(4, 0, 4, 0)
            });
            wrapper.Children.Add(bubble);
            return wrapper;
        }

        private UIElement BuildErrorView()
        {
            var panel = new StackPanel { Spacing = 12 };

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var retryBtn = CreateAccentButton("Tentar novamente");
            retryBtn.Click += async (_, __) =>
            {
                _liveTechLog.Clear();
                await _controller.RetryLastActionAsync();
            };
            var switchBtn = new Button { Content = "Conectar a outro dispositivo" };
            switchBtn.Click += async (_, __) => await _controller.RescanAssistantsAsync();
            btnRow.Children.Add(retryBtn);
            btnRow.Children.Add(switchBtn);
            panel.Children.Add(btnRow);

            if (!string.IsNullOrWhiteSpace(_controller.LastTechnicalDetails))
            {
                var errLogBox = new TextBox
                {
                    Text = _controller.LastTechnicalDetails,
                    IsReadOnly = true,
                    AcceptsReturn = true,
                    TextWrapping = TextWrapping.Wrap,
                    Height = 140,
                    FontFamily = MonoFont,
                    FontSize = 11.5
                };
                ScrollViewer.SetVerticalScrollBarVisibility(errLogBox, ScrollBarVisibility.Auto);
                panel.Children.Add(new Expander
                {
                    Header = "Ver detalhes técnicos",
                    IsExpanded = false,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Content = errLogBox
                });
            }

            return BuildCenteredCard(
                "Não foi possível continuar",
                string.IsNullOrEmpty(_controller.LastHumanError) ? "Ocorreu um problema inesperado." : _controller.LastHumanError,
                panel);
        }

        private UIElement BuildManualConnectBox(string heading)
        {
            var container = new StackPanel { Spacing = 6 };
            container.Children.Add(new TextBlock { Text = heading, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = GetMutedBrush() });

            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var addrBox = new TextBox { Text = "http://aukai:47821" };
            Grid.SetColumn(addrBox, 0);
            row.Children.Add(addrBox);

            var connectBtn = new Button { Content = "Conectar" };
            connectBtn.Click += async (_, __) => await _controller.ConnectToManualAddressAsync(addrBox.Text);
            Grid.SetColumn(connectBtn, 1);
            row.Children.Add(connectBtn);

            container.Children.Add(row);
            return container;
        }

        private UIElement BuildCenteredCard(string title, string subtitle, UIElement body)
        {
            var stack = new StackPanel { Spacing = 10 };
            stack.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = GetPrimaryBrush() });
            stack.Children.Add(new TextBlock
            {
                Text = subtitle,
                FontSize = 13.5,
                Foreground = GetMutedBrush(),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6)
            });
            if (body != null)
            {
                stack.Children.Add(body);
            }

            var outer = new Grid();
            outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var scroll = new ScrollViewer
            {
                Content = new Border
                {
                    Background = GetCardBg(),
                    BorderBrush = GetCardBorder(),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(28, 24, 28, 24),
                    MaxWidth = 540,
                    Margin = new Thickness(24, 8, 24, 24),
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Child = stack
                }
            };
            Grid.SetRow(scroll, 0);
            outer.Children.Add(scroll);

            var footer = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Padding = new Thickness(16, 4, 16, 14)
            };
            footer.Children.Add(CreateSettingsGearButton());
            Grid.SetRow(footer, 1);
            outer.Children.Add(footer);

            return outer;
        }

        private Button CreateAccentButton(string text)
        {
            var btn = new Button { Content = text };
            if (Application.Current.Resources.TryGetValue("AccentButtonStyle", out var style) && style is Style accentStyle)
            {
                btn.Style = accentStyle;
            }
            return btn;
        }

        private static void OpenUrlInBrowser(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch
            {
                // Best-effort browser launch
            }
        }
    }
}
