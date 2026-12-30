using System;
using System.Collections.Generic;

namespace AukaiWindowsCore
{
    public enum RuntimeOrigin
    {
        Local,
        PrivateNetwork
    }

    public enum PreparationStage
    {
        None,
        CheckingEnvironment,
        StartingDockerDesktop,
        PreparingAssistant,
        Connecting
    }

    public enum AppScreenState
    {
        Onboarding,
        NewEnvironmentSetup,
        Discovering,
        WelcomeChoice,
        RemoteSuggested,
        MultipleAssistants,
        DefaultOffline,
        PreparingLocal,
        LoginRequired,
        Chat,
        Error
    }

    public enum RuntimeCheckStatus
    {
        Unknown,
        Checking,
        Ready,
        Stopped,
        Missing,
        Installing,
        Error
    }

    public enum SetupStepKind
    {
        Wsl,
        Docker
    }

    public class DesktopEnvironmentReport
    {
        public RuntimeCheckStatus WslStatus { get; set; }
        public string WslDetail { get; set; }
        public RuntimeCheckStatus DockerStatus { get; set; }
        public string DockerDetail { get; set; }
        public bool WingetAvailable { get; set; }
        public string WingetDetail { get; set; }
        public string TechnicalDetails { get; set; }

        public bool IsWslReady
        {
            get { return WslStatus == RuntimeCheckStatus.Ready; }
        }

        public bool IsDockerInstalled
        {
            get { return DockerStatus == RuntimeCheckStatus.Ready || DockerStatus == RuntimeCheckStatus.Stopped; }
        }

        public bool IsReadyToAdvance
        {
            get { return IsWslReady && IsDockerInstalled; }
        }

        public bool HasExecutablePendingSteps
        {
            get { return !IsWslReady || (!IsDockerInstalled && WingetAvailable); }
        }
    }

    public class SetupOperationResult
    {
        public bool Success { get; set; }
        public bool Cancelled { get; set; }
        public string HumanMessage { get; set; }
        public string TechnicalDetails { get; set; }
    }

    public enum ConnectionStatus
    {
        Disconnected,
        Connecting,
        Online,
        LoginRequired,
        Offline
    }

    public class RuntimeHealth
    {
        public string Service { get; set; }
        public string Status { get; set; }
        public string Version { get; set; }
        public string Protocol { get; set; }
        public string AcpPath { get; set; }
        public string FilesPath { get; set; }
        public bool Authenticated { get; set; }
        public int ActiveSessions { get; set; }
        public string PermissionLevel { get; set; }
        public bool TailscaleConnected { get; set; }

        public bool IsValidAukaiRuntime()
        {
            return string.Equals(Service, "aukai-runtime", StringComparison.OrdinalIgnoreCase)
                && string.Equals(Status, "ok", StringComparison.OrdinalIgnoreCase)
                && string.Equals(Protocol, "acp", StringComparison.OrdinalIgnoreCase);
        }
    }

    public class AssistantEndpoint
    {
        public string BaseUrl { get; set; }
        public string DisplayName { get; set; }
        public RuntimeOrigin Origin { get; set; }
        public RuntimeHealth Health { get; set; }

        public bool IsAuthenticated
        {
            get { return Health != null && Health.Authenticated; }
        }

        public string OriginLabel
        {
            get { return Origin == RuntimeOrigin.Local ? "Local" : "Rede privada"; }
        }

        public string StatusLabel
        {
            get
            {
                if (Health == null) return "Offline";
                return Health.Authenticated ? "Pronto" : "Login necessário";
            }
        }

        public Uri BuildWebSocketUri()
        {
            var httpUri = new Uri(BaseUrl.TrimEnd('/'));
            var scheme = string.Equals(httpUri.Scheme, "https", StringComparison.OrdinalIgnoreCase) ? "wss" : "ws";
            var acpPath = (Health != null && !string.IsNullOrEmpty(Health.AcpPath)) ? Health.AcpPath : "/acp";
            if (!acpPath.StartsWith("/"))
            {
                acpPath = "/" + acpPath;
            }
            var builder = new UriBuilder(httpUri);
            builder.Scheme = scheme;
            builder.Path = acpPath;
            return builder.Uri;
        }
    }

    public class LoginStartResult
    {
        public bool Authenticated { get; set; }
        public string Status { get; set; }
        public string LoginUrl { get; set; }
        public string Error { get; set; }
    }

    public class LoginCodeResult
    {
        public bool Authenticated { get; set; }
        public string Status { get; set; }
        public string Error { get; set; }
    }

    public class AppPreferences
    {
        public string DefaultBaseUrl { get; set; }
        public string DefaultDisplayName { get; set; }
        public string DefaultOrigin { get; set; }
    }

    public class ChatMessage
    {
        public string Role { get; set; }
        public string Content { get; set; }
        public DateTime Timestamp { get; set; }

        public ChatMessage(string role, string content)
        {
            Role = role;
            Content = content ?? string.Empty;
            Timestamp = DateTime.Now;
        }
    }

    public class LocalEnvProgress
    {
        public PreparationStage Stage { get; set; }
        public string HumanMessage { get; set; }
        public string TechnicalLine { get; set; }
        public bool CanCancel { get; set; }

        public static string StageTitle(PreparationStage stage)
        {
            switch (stage)
            {
                case PreparationStage.CheckingEnvironment:
                    return "Verificando ambiente";
                case PreparationStage.StartingDockerDesktop:
                    return "Verificando ambiente";
                case PreparationStage.PreparingAssistant:
                    return "Preparando assistente";
                case PreparationStage.Connecting:
                    return "Conectando";
                default:
                    return string.Empty;
            }
        }
    }

    public class LocalEnvResult
    {
        public bool Success { get; set; }
        public bool Cancelled { get; set; }
        public string HumanError { get; set; }
        public string TechnicalDetails { get; set; }
    }

    public enum WorkspaceFileErrorKind
    {
        None,
        NotFound,
        Forbidden,
        TooLarge,
        BinaryNotSupported,
        InvalidPath,
        Unavailable,
        UnsupportedRuntime
    }

    public class WorkspaceFileResult
    {
        public bool Success { get; set; }
        public string Path { get; set; }
        public string Name { get; set; }
        public string Extension { get; set; }
        public long SizeBytes { get; set; }
        public string Content { get; set; }
        public WorkspaceFileErrorKind ErrorKind { get; set; }
        public string HumanError { get; set; }
    }
}
