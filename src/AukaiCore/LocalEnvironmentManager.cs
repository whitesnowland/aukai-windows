using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AukaiWindowsCore
{
    public class ProcessResult
    {
        public int ExitCode { get; set; }
        public string Output { get; set; }
    }

    public interface IProcessRunner
    {
        bool FileExists(string path);
        bool DirectoryExists(string path);
        void LaunchDetached(string filePath);
        Task<ProcessResult> RunAsync(string fileName, string arguments, string workingDirectory, Action<string> onLine, CancellationToken ct);
    }

    public class SystemProcessRunner : IProcessRunner
    {
        public bool FileExists(string path)
        {
            return !string.IsNullOrEmpty(path) && File.Exists(path);
        }

        public bool DirectoryExists(string path)
        {
            return !string.IsNullOrEmpty(path) && Directory.Exists(path);
        }

        public void LaunchDetached(string filePath)
        {
            var psi = new ProcessStartInfo
            {
                FileName = filePath,
                UseShellExecute = true
            };
            Process.Start(psi);
        }

        public Task<ProcessResult> RunAsync(string fileName, string arguments, string workingDirectory, Action<string> onLine, CancellationToken ct)
        {
            return Task.Run(delegate
            {
                var output = new StringBuilder();
                var safeWorkDir = workingDirectory;
                if (string.IsNullOrWhiteSpace(safeWorkDir))
                {
                    var curDir = Environment.CurrentDirectory;
                    safeWorkDir = (!string.IsNullOrEmpty(curDir) && !curDir.StartsWith(@"\\", StringComparison.Ordinal))
                        ? curDir
                        : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                }

                var psi = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments ?? string.Empty,
                    WorkingDirectory = safeWorkDir,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using (var proc = new Process { StartInfo = psi })
                {
                    proc.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data != null)
                        {
                            output.AppendLine(e.Data);
                            if (onLine != null) onLine(e.Data);
                        }
                    };
                    proc.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data != null)
                        {
                            output.AppendLine(e.Data);
                            if (onLine != null) onLine(e.Data);
                        }
                    };

                    try
                    {
                        proc.Start();
                    }
                    catch (Exception ex)
                    {
                        return new ProcessResult { ExitCode = -1, Output = ex.Message };
                    }

                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();

                    while (!proc.WaitForExit(150))
                    {
                        if (ct.IsCancellationRequested)
                        {
                            try { proc.Kill(); } catch { }
                            ct.ThrowIfCancellationRequested();
                        }
                    }

                    proc.WaitForExit();
                    return new ProcessResult { ExitCode = proc.ExitCode, Output = output.ToString() };
                }
            }, ct);
        }
    }

    public interface ILocalEnvironmentManager
    {
        string LocalBaseUrl { get; }
        Task<LocalEnvResult> EnsureLocalAssistantReadyAsync(bool forceRebuild, Action<LocalEnvProgress> onProgress, CancellationToken ct);
    }

    public class LocalEnvironmentManager : ILocalEnvironmentManager
    {
        private readonly IProcessRunner _runner;
        private readonly IRuntimeClient _runtimeClient;
        private readonly string _runtimeDir;
        private readonly TimeSpan _dockerStartTimeout;
        private readonly TimeSpan _pollInterval;
        private readonly int _port;

        public LocalEnvironmentManager(
            IProcessRunner runner,
            IRuntimeClient runtimeClient,
            string runtimeDir = null,
            TimeSpan? dockerStartTimeout = null,
            TimeSpan? pollInterval = null,
            int port = DiscoveryService.DefaultPort)
        {
            _runner = runner;
            _runtimeClient = runtimeClient;
            _runtimeDir = runtimeDir;
            _dockerStartTimeout = dockerStartTimeout.HasValue ? dockerStartTimeout.Value : TimeSpan.FromSeconds(90);
            _pollInterval = pollInterval.HasValue ? pollInterval.Value : TimeSpan.FromSeconds(2);
            _port = port;
        }

        public string LocalBaseUrl
        {
            get { return string.Format("http://127.0.0.1:{0}", _port); }
        }

        public string FindDockerDesktopExecutable()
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

        public string ResolveRuntimeDirectory()
        {
            if (!string.IsNullOrWhiteSpace(_runtimeDir) && _runner.DirectoryExists(_runtimeDir))
            {
                return _runtimeDir;
            }

            var envDir = Environment.GetEnvironmentVariable("AUKAI_RUNTIME_DIR");
            if (!string.IsNullOrWhiteSpace(envDir) && _runner.DirectoryExists(envDir))
            {
                return envDir;
            }

            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            var candidates = new[]
            {
                Path.GetFullPath(Path.Combine(baseDir, "runtime")),
                Path.GetFullPath(Path.Combine(baseDir, "..", "aukai-runtime")),
                Path.GetFullPath(Path.Combine(baseDir, "..", "..", "aukai-runtime")),
                Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "..", "aukai-runtime")),
                Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "aukai-runtime"))
            };

            for (int i = 0; i < candidates.Length; i++)
            {
                if (_runner.FileExists(Path.Combine(candidates[i], "docker-compose.yml")))
                {
                    return candidates[i];
                }
            }

            return null;
        }

        public async Task<LocalEnvResult> EnsureLocalAssistantReadyAsync(
            bool forceRebuild, Action<LocalEnvProgress> onProgress, CancellationToken ct)
        {
            var techLog = new StringBuilder();

            Action<PreparationStage, string, string, bool> emit = delegate(PreparationStage stage, string msg, string line, bool canCancel)
            {
                if (!string.IsNullOrEmpty(line))
                {
                    techLog.AppendLine(line);
                }
                if (onProgress != null)
                {
                    onProgress(new LocalEnvProgress
                    {
                        Stage = stage,
                        HumanMessage = msg,
                        TechnicalLine = line,
                        CanCancel = canCancel
                    });
                }
            };

            try
            {
                // Stage 1: Verificando ambiente (Docker Desktop instalado / rodando)
                emit(PreparationStage.CheckingEnvironment, "Verificando o ambiente local...", "Verificando Docker Desktop (docker info)...", true);

                var infoRes = await _runner.RunAsync("docker", "info --format \"{{.ServerVersion}}\"", null, null, ct).ConfigureAwait(false);
                if (infoRes.ExitCode != 0)
                {
                    techLog.AppendLine(infoRes.Output);
                    var dockerExe = FindDockerDesktopExecutable();
                    if (string.IsNullOrEmpty(dockerExe))
                    {
                        return new LocalEnvResult
                        {
                            Success = false,
                            HumanError = "O Docker Desktop não foi encontrado neste computador. Instale ou abra o Docker Desktop e tente novamente, ou conecte-se a um assistente em outro dispositivo.",
                            TechnicalDetails = techLog.ToString()
                        };
                    }

                    emit(
                        PreparationStage.StartingDockerDesktop,
                        "O Docker Desktop está fechado. Iniciando automaticamente e aguardando ficar pronto...",
                        "Iniciando: " + dockerExe,
                        true);

                    try
                    {
                        _runner.LaunchDetached(dockerExe);
                    }
                    catch (Exception ex)
                    {
                        techLog.AppendLine(ex.ToString());
                        return new LocalEnvResult
                        {
                            Success = false,
                            HumanError = "Não foi possível abrir o Docker Desktop automaticamente. Abra-o manualmente e clique em Tentar novamente.",
                            TechnicalDetails = techLog.ToString()
                        };
                    }

                    var deadline = DateTime.UtcNow + _dockerStartTimeout;
                    bool dockerReady = false;
                    while (DateTime.UtcNow < deadline)
                    {
                        ct.ThrowIfCancellationRequested();
                        await Task.Delay(_pollInterval, ct).ConfigureAwait(false);
                        var probe = await _runner.RunAsync("docker", "info --format \"{{.ServerVersion}}\"", null, null, ct).ConfigureAwait(false);
                        if (probe.ExitCode == 0)
                        {
                            techLog.AppendLine("Docker Desktop pronto (versão " + probe.Output.Trim() + ").");
                            dockerReady = true;
                            break;
                        }
                    }

                    if (!dockerReady)
                    {
                        return new LocalEnvResult
                        {
                            Success = false,
                            HumanError = "O Docker Desktop demorou mais do que o esperado para iniciar. Verifique se ele abriu corretamente e clique em Tentar novamente.",
                            TechnicalDetails = techLog.ToString()
                        };
                    }
                }
                else
                {
                    techLog.AppendLine("Docker Desktop ativo (versão " + infoRes.Output.Trim() + ").");
                }

                // Stage 2: Preparando assistente
                var runtimeDir = ResolveRuntimeDirectory();
                if (string.IsNullOrEmpty(runtimeDir))
                {
                    return new LocalEnvResult
                    {
                        Success = false,
                        HumanError = "Os arquivos de preparação do ambiente local do Aukai não foram encontrados. Verifique a instalação e tente novamente.",
                        TechnicalDetails = "Diretório aukai-runtime não localizado."
                    };
                }

                emit(
                    PreparationStage.PreparingAssistant,
                    forceRebuild ? "Atualizando seu assistente preservando persona e memórias..." : "Preparando seu assistente neste computador...",
                    "Diretório do runtime: " + runtimeDir,
                    true);

                if (forceRebuild)
                {
                    var buildRes = await _runner.RunAsync(
                        "docker",
                        "compose -f docker-compose.yml -f docker-compose.server.yml build --no-cache",
                        runtimeDir,
                        line => emit(PreparationStage.PreparingAssistant, "Atualizando seu assistente preservando persona e memórias...", line, true),
                        ct).ConfigureAwait(false);

                    if (buildRes.ExitCode != 0)
                    {
                        return new LocalEnvResult
                        {
                            Success = false,
                            HumanError = "Não foi possível atualizar o assistente. Verifique sua conexão com a internet e tente novamente.",
                            TechnicalDetails = techLog.ToString()
                        };
                    }
                }

                var upArgs = forceRebuild
                    ? "compose -f docker-compose.yml -f docker-compose.server.yml up -d --force-recreate"
                    : "compose -f docker-compose.yml -f docker-compose.server.yml up -d --build";

                var upRes = await _runner.RunAsync(
                    "docker",
                    upArgs,
                    runtimeDir,
                    line => emit(PreparationStage.PreparingAssistant, "Preparando seu assistente neste computador...", line, true),
                    ct).ConfigureAwait(false);

                if (upRes.ExitCode != 0)
                {
                    return new LocalEnvResult
                    {
                        Success = false,
                        HumanError = "Não foi possível preparar o ambiente do assistente neste computador. Confira os detalhes técnicos ou tente novamente.",
                        TechnicalDetails = techLog.ToString()
                    };
                }

                // Stage 3: Conectando
                emit(PreparationStage.Connecting, "Conectando ao seu assistente...", "Aguardando disponibilidade em " + LocalBaseUrl + "/health", true);

                var healthDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
                while (DateTime.UtcNow < healthDeadline)
                {
                    ct.ThrowIfCancellationRequested();
                    var health = await _runtimeClient.CheckHealthAsync(LocalBaseUrl, TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
                    if (health != null)
                    {
                        techLog.AppendLine("Assistente pronto e respondendo.");
                        return new LocalEnvResult
                        {
                            Success = true,
                            TechnicalDetails = techLog.ToString()
                        };
                    }
                    await Task.Delay(TimeSpan.FromMilliseconds(500), ct).ConfigureAwait(false);
                }

                return new LocalEnvResult
                {
                    Success = false,
                    HumanError = "O assistente foi preparado, mas não respondeu a tempo. Clique em Tentar novamente.",
                    TechnicalDetails = techLog.ToString()
                };
            }
            catch (OperationCanceledException)
            {
                return new LocalEnvResult
                {
                    Success = false,
                    Cancelled = true,
                    HumanError = "Operação cancelada pelo usuário.",
                    TechnicalDetails = techLog.ToString()
                };
            }
            catch (Exception ex)
            {
                techLog.AppendLine(ex.ToString());
                return new LocalEnvResult
                {
                    Success = false,
                    HumanError = "Ocorreu um erro ao preparar o ambiente local. Verifique se o computador precisa ser reiniciado após instalar o WSL/Docker e tente novamente.",
                    TechnicalDetails = techLog.ToString()
                };
            }
        }
    }
}
