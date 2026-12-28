using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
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
            _ = _controller.StartupAsync();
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
            var avatarPath = Path.Combine(baseDir, "Assets", isDark ? "aukai_black.png" : "aukai_white.png");
            if (File.Exists(avatarPath))
            {
                AvatarImageBrush.ImageSource = new BitmapImage(new Uri(avatarPath));
            }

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
            UpdateHeaderTooltip();

            BodyHost.Content = _controller.CurrentScreen switch
            {
                AppScreenState.Discovering => BuildDiscoveringView(),
                AppScreenState.WelcomeChoice => BuildWelcomeChoiceView(),
                AppScreenState.RemoteSuggested => BuildRemoteSuggestedView(),
                AppScreenState.MultipleAssistants => BuildMultipleAssistantsView(),
                AppScreenState.DefaultOffline => BuildDefaultOfflineView(),
                AppScreenState.PreparingLocal => BuildPreparingLocalView(),
                AppScreenState.LoginRequired => BuildLoginRequiredView(),
                AppScreenState.Chat => BuildChatView(),
                AppScreenState.Error => BuildErrorView(),
                _ => BuildDiscoveringView()
            };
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
            retryBtn.Click += async (_, __) => await _controller.StartupAsync();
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
            foreach (var msg in _controller.Messages)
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

            _chatScroll = new ScrollViewer
            {
                Content = _chatStack,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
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

            DispatcherQueue.TryEnqueue(() =>
            {
                _chatScroll?.ChangeView(null, _chatScroll.ScrollableHeight, null);
                if (!_isSending) _chatInput?.Focus(FocusState.Programmatic);
            });

            return grid;
        }

        private async Task HandleSendAsync()
        {
            if (_isSending || _chatInput == null) return;
            var text = _chatInput.Text.Trim();
            if (string.IsNullOrEmpty(text)) return;

            _isSending = true;
            _chatInput.Text = string.Empty;
            if (_sendButton != null) _sendButton.IsEnabled = false;
            _streamingBuffer = new StringBuilder();
            _streamingBubble = null;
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
                _streamingBuffer = null;
                _streamingBubble = null;
                DispatcherQueue.TryEnqueue(RenderCurrentScreen);
            }
        }

        private void AppendStreamingChunk(string chunk)
        {
            if (_chatStack == null || _streamingBuffer == null) return;
            _streamingBuffer.Append(chunk);

            var isDark = IsDarkAppTheme();
            var rendered = MarkdownRichTextRenderer.Render(_streamingBuffer.ToString(), isDark);
            if (_streamingBubble == null)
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

            _chatScroll?.ChangeView(null, _chatScroll.ScrollableHeight, null);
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
                Child = MarkdownRichTextRenderer.Render(markdown, isDark)
            };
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
