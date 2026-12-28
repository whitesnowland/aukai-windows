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
