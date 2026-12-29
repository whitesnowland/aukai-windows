using Microsoft.UI.Xaml;
using AukaiWindowsCore;

namespace AukaiWindowsApp
{
    public partial class App : Application
    {
        private Window _window;
        private RuntimeClient _runtimeClient;

        public App()
        {
            InitializeComponent();
            UnhandledException += (sender, e) =>
            {
                e.Handled = true;
            };
        }

        protected override void OnLaunched(LaunchActivatedEventArgs args)
        {
            _runtimeClient = new RuntimeClient();
            var runner = new SystemProcessRunner();
            var prefsStore = new PreferencesStore();
            var discovery = new DiscoveryService(_runtimeClient);
            var localEnv = new LocalEnvironmentManager(runner, _runtimeClient);
            var desktopEnv = new DesktopEnvironmentService(runner);
            var controller = new AppController(prefsStore, _runtimeClient, discovery, localEnv, null, desktopEnv);

            _window = new MainWindow(controller, _runtimeClient);
            _window.Activate();
        }
    }
}
