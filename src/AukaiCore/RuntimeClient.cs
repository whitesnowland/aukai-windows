using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AukaiWindowsCore
{
    public interface IRuntimeClient
    {
        Task<RuntimeHealth> CheckHealthAsync(string baseUrl, TimeSpan timeout, CancellationToken ct);
        Task<LoginStartResult> StartLoginAsync(string baseUrl, CancellationToken ct);
        Task<LoginCodeResult> SubmitLoginCodeAsync(string baseUrl, string code, CancellationToken ct);
        Task CancelLoginAsync(string baseUrl, CancellationToken ct);
        Task<WorkspaceFileResult> ReadFileAsync(string baseUrl, string path, CancellationToken ct);
    }

    public class RuntimeClient : IRuntimeClient, IDisposable
    {
        private readonly HttpClient _http;

        public RuntimeClient()
        {
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        }

        public async Task<RuntimeHealth> CheckHealthAsync(string baseUrl, TimeSpan timeout, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(baseUrl)) return null;

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            try
            {
                var url = baseUrl.TrimEnd('/') + "/health";
                var resp = await _http.GetAsync(url, cts.Token).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return null;

                var body = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) return null;

                var health = new RuntimeHealth
                {
                    Service = GetString(root, "service"),
                    Status = GetString(root, "status"),
                    Version = GetString(root, "version"),
                    Protocol = GetString(root, "protocol"),
                    AcpPath = GetString(root, "acp_path"),
                    FilesPath = GetString(root, "files_path"),
                    Authenticated = GetBool(root, "authenticated"),
                    ActiveSessions = GetInt(root, "active_sessions"),
                    PermissionLevel = GetString(root, "permission_level"),
                    TailscaleConnected = GetBool(root, "tailscale_connected")
                };
                return health.IsValidAukaiRuntime() ? health : null;
            }
            catch
            {
                return null;
            }
        }

        public async Task<LoginStartResult> StartLoginAsync(string baseUrl, CancellationToken ct)
        {
            try
            {
                var url = baseUrl.TrimEnd('/') + "/auth/login/start";
                using var content = new StringContent("{}", Encoding.UTF8, "application/json");
                var resp = await _http.PostAsync(url, content, ct).ConfigureAwait(false);
                var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
                var root = doc.RootElement;
                return new LoginStartResult
                {
                    Authenticated = GetBool(root, "authenticated"),
                    Status = GetString(root, "status"),
                    LoginUrl = GetString(root, "login_url"),
                    Error = GetString(root, "error")
                };
            }
            catch (Exception ex)
            {
                return new LoginStartResult
                {
                    Authenticated = false,
                    Status = "error",
                    Error = "Não foi possível iniciar o fluxo oficial de login: " + ex.Message
                };
            }
        }

        public async Task<LoginCodeResult> SubmitLoginCodeAsync(string baseUrl, string code, CancellationToken ct)
        {
            try
            {
                var url = baseUrl.TrimEnd('/') + "/auth/login/code";
                var payload = JsonSerializer.Serialize(new Dictionary<string, string> { { "code", code ?? string.Empty } });
                using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                var resp = await _http.PostAsync(url, content, ct).ConfigureAwait(false);
                var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
                var root = doc.RootElement;
                return new LoginCodeResult
                {
                    Authenticated = GetBool(root, "authenticated"),
                    Status = GetString(root, "status"),
                    Error = GetString(root, "error")
                };
            }
            catch (Exception ex)
            {
                return new LoginCodeResult
                {
                    Authenticated = false,
                    Status = "error",
                    Error = "Não foi possível concluir o login oficial: " + ex.Message
                };
            }
        }

        public async Task CancelLoginAsync(string baseUrl, CancellationToken ct)
        {
            try
            {
                var url = baseUrl.TrimEnd('/') + "/auth/login/cancel";
                using var content = new StringContent("{}", Encoding.UTF8, "application/json");
                await _http.PostAsync(url, content, ct).ConfigureAwait(false);
            }
            catch
            {
                // Best-effort cancellation
            }
        }

        public async Task<WorkspaceFileResult> ReadFileAsync(string baseUrl, string path, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                return new WorkspaceFileResult
                {
                    Success = false,
                    ErrorKind = WorkspaceFileErrorKind.Unavailable,
                    HumanError = "Não há um assistente conectado para abrir este arquivo."
                };
            }

            if (string.IsNullOrWhiteSpace(path))
            {
                return new WorkspaceFileResult
                {
                    Success = false,
                    ErrorKind = WorkspaceFileErrorKind.InvalidPath,
                    HumanError = "Referência de arquivo inválida."
                };
            }

            try
            {
                var url = baseUrl.TrimEnd('/') + "/files?path=" + Uri.EscapeDataString(path.Trim());
                using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
                var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

                JsonDocument doc = null;
                try
                {
                    if (!string.IsNullOrWhiteSpace(body))
                    {
                        doc = JsonDocument.Parse(body);
                    }
                }
                catch
                {
                    doc = null;
                }

                using (doc)
                {
                    var root = doc != null ? doc.RootElement : default(JsonElement);
                    var errorCode = doc != null ? GetString(root, "error") : null;

                    if (resp.IsSuccessStatusCode && doc != null && root.ValueKind == JsonValueKind.Object)
                    {
                        return new WorkspaceFileResult
                        {
                            Success = true,
                            Path = GetString(root, "path") ?? path.Trim(),
                            Name = GetString(root, "name") ?? path.Trim(),
                            Extension = GetString(root, "extension") ?? string.Empty,
                            SizeBytes = GetLong(root, "size_bytes"),
                            Content = GetString(root, "content") ?? string.Empty,
                            ErrorKind = WorkspaceFileErrorKind.None
                        };
                    }

                    int statusCode = (int)resp.StatusCode;
                    if (statusCode == 403)
                    {
                        return new WorkspaceFileResult
                        {
                            Success = false,
                            ErrorKind = WorkspaceFileErrorKind.Forbidden,
                            HumanError = "Este arquivo está fora da área autorizada do assistente e não pode ser visualizado."
                        };
                    }

                    if (statusCode == 404)
                    {
                        if (string.Equals(errorCode, "not_found", StringComparison.OrdinalIgnoreCase))
                        {
                            return new WorkspaceFileResult
                            {
                                Success = false,
                                ErrorKind = WorkspaceFileErrorKind.NotFound,
                                HumanError = "Arquivo não encontrado. Ele pode ter sido renomeado ou removido."
                            };
                        }

                        return new WorkspaceFileResult
                        {
                            Success = false,
                            ErrorKind = WorkspaceFileErrorKind.UnsupportedRuntime,
                            HumanError = "A versão atual da runtime do assistente ainda não suporta visualização de arquivos internos."
                        };
                    }

                    if (statusCode == 413)
                    {
                        return new WorkspaceFileResult
                        {
                            Success = false,
                            ErrorKind = WorkspaceFileErrorKind.TooLarge,
                            HumanError = "Este arquivo ultrapassa o limite seguro para visualização direta."
                        };
                    }

                    if (statusCode == 415)
                    {
                        return new WorkspaceFileResult
                        {
                            Success = false,
                            ErrorKind = WorkspaceFileErrorKind.BinaryNotSupported,
                            HumanError = "Este tipo de arquivo não é textual e não pode ser exibido diretamente."
                        };
                    }

                    if (statusCode == 400)
                    {
                        return new WorkspaceFileResult
                        {
                            Success = false,
                            ErrorKind = WorkspaceFileErrorKind.InvalidPath,
                            HumanError = "Referência de arquivo inválida."
                        };
                    }

                    return new WorkspaceFileResult
                    {
                        Success = false,
                        ErrorKind = WorkspaceFileErrorKind.Unavailable,
                        HumanError = "Não foi possível carregar o arquivo no momento."
                    };
                }
            }
            catch (OperationCanceledException)
            {
                if (ct.IsCancellationRequested) throw;
                return new WorkspaceFileResult
                {
                    Success = false,
                    ErrorKind = WorkspaceFileErrorKind.Unavailable,
                    HumanError = "O assistente demorou muito para responder ao carregar o arquivo."
                };
            }
            catch
            {
                return new WorkspaceFileResult
                {
                    Success = false,
                    ErrorKind = WorkspaceFileErrorKind.Unavailable,
                    HumanError = "Não foi possível carregar o arquivo porque o assistente está indisponível no momento."
                };
            }
        }

        private static long GetLong(JsonElement root, string key)
        {
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(key, out var val))
            {
                if (val.ValueKind == JsonValueKind.Number && val.TryGetInt64(out var num)) return num;
                if (val.ValueKind == JsonValueKind.String && long.TryParse(val.GetString(), out var parsed)) return parsed;
            }
            return 0;
        }

        private static string GetString(JsonElement root, string key)
        {
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(key, out var val))
            {
                if (val.ValueKind == JsonValueKind.String) return val.GetString();
                if (val.ValueKind != JsonValueKind.Null && val.ValueKind != JsonValueKind.Undefined) return val.ToString();
            }
            return null;
        }

        private static bool GetBool(JsonElement root, string key)
        {
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(key, out var val))
            {
                if (val.ValueKind == JsonValueKind.True) return true;
                if (val.ValueKind == JsonValueKind.False) return false;
                if (val.ValueKind == JsonValueKind.String && bool.TryParse(val.GetString(), out var parsed)) return parsed;
            }
            return false;
        }

        private static int GetInt(JsonElement root, string key)
        {
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(key, out var val))
            {
                if (val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out var num)) return num;
                if (val.ValueKind == JsonValueKind.String && int.TryParse(val.GetString(), out var parsed)) return parsed;
            }
            return 0;
        }

        public void Dispose()
        {
            _http.Dispose();
        }
    }
}
