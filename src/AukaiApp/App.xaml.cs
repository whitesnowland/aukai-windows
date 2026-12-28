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
        }

        protected override void OnLaunched(LaunchActivatedEventArgs args)
        {
            _runtimeClient = new RuntimeClient();
            var prefsStore = new PreferencesStore();
            var discovery = new DiscoveryService(_runtimeClient);
            var localEnv = new LocalEnvironmentManager(new SystemProcessRunner(), _runtimeClient);
            var controller = new AppController(prefsStore, _runtimeClient, discovery, localEnv);

            _window = new MainWindow(controller, _runtimeClient);
            _window.Activate();
        }
    }
}
