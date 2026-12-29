using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace AukaiWindowsCore
{
    public interface IDesktopEnvironmentService
    {
        Task<DesktopEnvironmentReport> CheckEnvironmentAsync(CancellationToken ct);
        Task<SetupOperationResult> InstallWslAsync(Action<string> onOutput, CancellationToken ct);
        Task<SetupOperationResult> InstallDockerViaWingetAsync(Action<string> onOutput, CancellationToken ct);
        void OpenDockerOfficialSite();
        Task<SetupOperationResult> RebootComputerAsync(CancellationToken ct);
    }

    public class DesktopEnvironmentService : IDesktopEnvironmentService
    {
        public const string DockerOfficialDownloadUrl = "https://www.docker.com/products/docker-desktop/";

        private readonly IProcessRunner _runner;

        public DesktopEnvironmentService(IProcessRunner runner)
        {
            _runner = runner ?? new SystemProcessRunner();
        }

        private static readonly Regex AnsiEscapeRegex = new Regex(@"\x1B\[[0-9;?]*[ -/]*[@-~]", RegexOptions.Compiled);

        private static string CleanLine(string line)
        {
            if (string.IsNullOrEmpty(line)) return string.Empty;
            var cleaned = line.Replace("\0", string.Empty);
            cleaned = AnsiEscapeRegex.Replace(cleaned, string.Empty);
            var lastCr = cleaned.LastIndexOf('\r');
            if (lastCr >= 0)
            {
                cleaned = lastCr + 1 < cleaned.Length
                    ? cleaned.Substring(lastCr + 1)
                    : string.Empty;
            }
            cleaned = cleaned.Trim();
            if (cleaned.Length <= 1 && (cleaned == "-" || cleaned == "\\" || cleaned == "|" || cleaned == "/"))
            {
                return string.Empty;
            }
            return cleaned;
        }

        private static string CleanOutput(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var normalized = text.Replace("\0", string.Empty).Replace("\r\n", "\n");
            var rawLines = normalized.Split('\n');
            var sb = new StringBuilder();
            for (int i = 0; i < rawLines.Length; i++)
            {
                var line = CleanLine(rawLines[i]);
                if (!string.IsNullOrEmpty(line))
                {
                    if (sb.Length > 0) sb.AppendLine();
                    sb.Append(line);
                }
            }
            return sb.ToString().Trim();
        }

        private static string ExtractLastReason(string fullOutput)
        {
            if (string.IsNullOrWhiteSpace(fullOutput)) return string.Empty;
            var lines = fullOutput.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                var line = CleanOutput(lines[i]);
                if (!string.IsNullOrWhiteSpace(line) && line.Length >= 4)
                {
                    return line.Length > 180 ? line.Substring(0, 180) + "..." : line;
                }
            }
            return string.Empty;
        }

        private string FindDockerDesktopExecutable()
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var candidates = new[]
            {
                Path.Combine(localAppData, "Programs", "DockerDesktop", "Docker Desktop.exe"),
                Path.Combine(programFiles, "Docker", "Docker", "Docker Desktop.exe")
            };

            for (int i = 0; i < candidates.Length; i++)
            {
                if (_runner.FileExists(candidates[i]))
                {
                    return candidates[i];
                }
            }
            return null;
        }

        public async Task<DesktopEnvironmentReport> CheckEnvironmentAsync(CancellationToken ct)
        {
            var log = new StringBuilder();
            var report = new DesktopEnvironmentReport
            {
                WslStatus = RuntimeCheckStatus.Unknown,
                DockerStatus = RuntimeCheckStatus.Unknown
            };

            // 1. WSL
            var wslRes = await _runner.RunAsync("wsl", "--status", null, null, ct).ConfigureAwait(false);
            var wslOut = CleanOutput(wslRes.Output);
            log.AppendLine("[wsl --status] exit=" + wslRes.ExitCode);
            if (!string.IsNullOrEmpty(wslOut)) log.AppendLine(wslOut);

            if (wslRes.ExitCode == 0)
            {
                report.WslStatus = RuntimeCheckStatus.Ready;
                report.WslDetail = "WSL instalado e pronto no Windows.";
            }
            else
            {
                report.WslStatus = RuntimeCheckStatus.Missing;
                report.WslDetail = "WSL não foi detectado ou ainda não está habilitado. Instale o WSL primeiro.";
            }

            // 2. Docker Desktop
            var dockerInfo = await _runner.RunAsync("docker", "info --format \"{{.ServerVersion}}\"", null, null, ct).ConfigureAwait(false);
            var dockerInfoOut = CleanOutput(dockerInfo.Output);
            log.AppendLine("[docker info] exit=" + dockerInfo.ExitCode);
            if (!string.IsNullOrEmpty(dockerInfoOut)) log.AppendLine(dockerInfoOut);

            if (dockerInfo.ExitCode == 0)
            {
                report.DockerStatus = RuntimeCheckStatus.Ready;
                report.DockerDetail = "Docker Desktop instalado e em execução.";
            }
            else
            {
                var dockerExe = FindDockerDesktopExecutable();
                bool cliInstalled = false;
                if (string.IsNullOrEmpty(dockerExe))
                {
                    var dockerVer = await _runner.RunAsync("docker", "--version", null, null, ct).ConfigureAwait(false);
                    var verOut = CleanOutput(dockerVer.Output);
                    log.AppendLine("[docker --version] exit=" + dockerVer.ExitCode);
                    if (!string.IsNullOrEmpty(verOut)) log.AppendLine(verOut);
                    cliInstalled = dockerVer.ExitCode == 0;
                }

                if (!string.IsNullOrEmpty(dockerExe) || cliInstalled)
                {
                    report.DockerStatus = RuntimeCheckStatus.Stopped;
                    report.DockerDetail = "Docker Desktop está instalado, mas fechado no momento.";
                }
                else
                {
                    report.DockerStatus = RuntimeCheckStatus.Missing;
                    report.DockerDetail = "Docker Desktop não está instalado neste computador.";
                }
            }

            // 3. winget
            var wingetRes = await _runner.RunAsync("winget", "--version", null, null, ct).ConfigureAwait(false);
            var wingetOut = CleanOutput(wingetRes.Output);
            log.AppendLine("[winget --version] exit=" + wingetRes.ExitCode);
            if (!string.IsNullOrEmpty(wingetOut)) log.AppendLine(wingetOut);

            if (wingetRes.ExitCode == 0)
            {
                report.WingetAvailable = true;
                report.WingetDetail = string.IsNullOrEmpty(wingetOut)
                    ? "winget disponível neste computador."
                    : "winget disponível (" + wingetOut + ").";
            }
            else
            {
                report.WingetAvailable = false;
                report.WingetDetail = "O winget não está disponível neste computador. Use a opção de baixar pelo site oficial.";
            }

            report.TechnicalDetails = log.ToString().Trim();
            return report;
        }

        public async Task<SetupOperationResult> InstallWslAsync(Action<string> onOutput, CancellationToken ct)
        {
            var log = new StringBuilder();
            try
            {
                var res = await _runner.RunAsync(
                    "wsl",
                    "--install --no-distribution",
                    null,
                    delegate(string line)
                    {
                        var clean = CleanOutput(line);
                        if (!string.IsNullOrEmpty(clean))
                        {
                            log.AppendLine(clean);
                            if (onOutput != null) onOutput(clean);
                        }
                    },
                    ct).ConfigureAwait(false);

                var finalOut = CleanOutput(res.Output);
                if (!string.IsNullOrEmpty(finalOut) && !log.ToString().Contains(finalOut))
                {
                    log.AppendLine(finalOut);
                }

                if (res.ExitCode == 0)
                {
                    return new SetupOperationResult
                    {
                        Success = true,
                        HumanMessage = "WSL instalado. Agora você já pode instalar o Docker Desktop.",
                        TechnicalDetails = log.ToString().Trim()
                    };
                }

                var reason = ExtractLastReason(!string.IsNullOrEmpty(finalOut) ? finalOut : log.ToString());
                var errMsg = "Não foi possível instalar o WSL automaticamente. Confirme a permissão de administrador do Windows e tente novamente.";
                if (!string.IsNullOrEmpty(reason))
                {
                    errMsg += " (" + reason + ")";
                }

                return new SetupOperationResult
                {
                    Success = false,
                    HumanMessage = errMsg,
                    TechnicalDetails = log.ToString().Trim()
                };
            }
            catch (OperationCanceledException)
            {
                return new SetupOperationResult
                {
                    Success = false,
                    Cancelled = true,
                    HumanMessage = "Instalação do WSL cancelada pelo usuário.",
                    TechnicalDetails = log.ToString().Trim()
                };
            }
        }

        public async Task<SetupOperationResult> InstallDockerViaWingetAsync(Action<string> onOutput, CancellationToken ct)
        {
            var log = new StringBuilder();
            try
            {
                var res = await _runner.RunAsync(
                    "winget",
                    "install --id Docker.DockerDesktop -e --source winget --accept-package-agreements --accept-source-agreements",
                    null,
                    delegate(string line)
                    {
                        var clean = CleanOutput(line);
                        if (!string.IsNullOrEmpty(clean))
                        {
                            log.AppendLine(clean);
                            if (onOutput != null) onOutput(clean);
                        }
                    },
                    ct).ConfigureAwait(false);

                var finalOut = CleanOutput(res.Output);
                if (!string.IsNullOrEmpty(finalOut) && !log.ToString().Contains(finalOut))
                {
                    log.AppendLine(finalOut);
                }

                if (res.ExitCode == 0)
                {
                    return new SetupOperationResult
                    {
                        Success = true,
                        HumanMessage = "Docker Desktop instalado via winget. Clique em Verificar novamente para confirmar.",
                        TechnicalDetails = log.ToString().Trim()
                    };
                }

                var reason = ExtractLastReason(!string.IsNullOrEmpty(finalOut) ? finalOut : log.ToString());
                var errMsg = "Não foi possível instalar o Docker Desktop via winget. Você pode tentar novamente ou baixar pelo site oficial.";
                if (!string.IsNullOrEmpty(reason))
                {
                    errMsg += " (" + reason + ")";
                }

                return new SetupOperationResult
                {
                    Success = false,
                    HumanMessage = errMsg,
                    TechnicalDetails = log.ToString().Trim()
                };
            }
            catch (OperationCanceledException)
            {
                return new SetupOperationResult
                {
                    Success = false,
                    Cancelled = true,
                    HumanMessage = "Instalação do Docker Desktop cancelada pelo usuário.",
                    TechnicalDetails = log.ToString().Trim()
                };
            }
        }

        public void OpenDockerOfficialSite()
        {
            _runner.LaunchDetached(DockerOfficialDownloadUrl);
        }

        public async Task<SetupOperationResult> RebootComputerAsync(CancellationToken ct)
        {
            try
            {
                var res = await _runner.RunAsync("shutdown", "/r /t 0", null, null, ct).ConfigureAwait(false);
                if (res.ExitCode == 0)
                {
                    return new SetupOperationResult
                    {
                        Success = true,
                        HumanMessage = "Reiniciando o computador..."
                    };
                }

                return new SetupOperationResult
                {
                    Success = false,
                    HumanMessage = "Não foi possível reiniciar o computador automaticamente. Reinicie pelo menu Iniciar do Windows.",
                    TechnicalDetails = CleanOutput(res.Output)
                };
            }
            catch (Exception ex)
            {
                return new SetupOperationResult
                {
                    Success = false,
                    HumanMessage = "Não foi possível reiniciar o computador automaticamente. Reinicie pelo menu Iniciar do Windows.",
                    TechnicalDetails = ex.Message
                };
            }
        }
    }
}
