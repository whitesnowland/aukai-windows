using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AukaiWindowsCore
{
    public class DiscoveryCandidate
    {
        public string BaseUrl { get; set; }
        public string DisplayName { get; set; }
        public RuntimeOrigin Origin { get; set; }

        public DiscoveryCandidate(string baseUrl, string displayName, RuntimeOrigin origin)
        {
            BaseUrl = baseUrl;
            DisplayName = displayName;
            Origin = origin;
        }
    }

    public interface IDiscoveryService
    {
        Task<List<AssistantEndpoint>> DiscoverAsync(CancellationToken ct);
    }

    public class DiscoveryService : IDiscoveryService
    {
        public const int DefaultPort = 47821;
        public static readonly TimeSpan DefaultScanTimeout = TimeSpan.FromSeconds(2);

        private readonly IRuntimeClient _client;
        private readonly List<DiscoveryCandidate> _customCandidates;
        private readonly TimeSpan _scanTimeout;
        private readonly int _port;

        public DiscoveryService(
            IRuntimeClient client,
            IEnumerable<DiscoveryCandidate> customCandidates = null,
            TimeSpan? scanTimeout = null)
        {
            _client = client;
            _scanTimeout = scanTimeout ?? DefaultScanTimeout;
            _port = ResolvePort();
            _customCandidates = customCandidates != null ? new List<DiscoveryCandidate>(customCandidates) : null;
        }

        private static int ResolvePort()
        {
            var raw = Environment.GetEnvironmentVariable("AUKAI_PORT");
            if (!string.IsNullOrWhiteSpace(raw) && int.TryParse(raw, out var parsed) && parsed > 0 && parsed <= 65535)
            {
                return parsed;
            }
            return DefaultPort;
        }

        public async Task<List<AssistantEndpoint>> DiscoverAsync(CancellationToken ct)
        {
            List<DiscoveryCandidate> candidates;
            if (_customCandidates != null)
            {
                candidates = _customCandidates;
            }
            else
            {
                candidates = BuildDefaultCandidates();
                var tsPeers = await QueryTailscalePeersBestEffortAsync(ct).ConfigureAwait(false);
                var existing = new HashSet<string>(candidates.Select(c => c.BaseUrl), StringComparer.OrdinalIgnoreCase);
                foreach (var peer in tsPeers)
                {
                    if (existing.Add(peer.BaseUrl))
                    {
                        candidates.Add(peer);
                    }
                }
            }

            var tasks = candidates.Select(candidate => ProbeCandidateAsync(candidate, ct)).ToArray();
            var probed = await Task.WhenAll(tasks).ConfigureAwait(false);

            var found = new List<AssistantEndpoint>();
            var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in probed)
            {
                if (item != null && seenUrls.Add(item.BaseUrl))
                {
                    found.Add(item);
                }
            }
            return found;
        }

        private List<DiscoveryCandidate> BuildDefaultCandidates()
        {
            return new List<DiscoveryCandidate>
            {
                new DiscoveryCandidate($"http://127.0.0.1:{_port}", "Aukai (Este computador)", RuntimeOrigin.Local),
                new DiscoveryCandidate($"http://aukai:{_port}", "aukai (Rede privada)", RuntimeOrigin.PrivateNetwork)
            };
        }

        private Task<List<DiscoveryCandidate>> QueryTailscalePeersBestEffortAsync(CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var peers = new List<DiscoveryCandidate>();
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = "tailscale",
                        Arguments = "status --json",
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using var proc = Process.Start(psi);
                    if (proc == null) return peers;

                    var json = proc.StandardOutput.ReadToEnd();
                    if (!proc.WaitForExit(600) || proc.ExitCode != 0 || string.IsNullOrWhiteSpace(json))
                    {
                        try { proc.Kill(); } catch { }
                        return peers;
                    }

                    using var doc = JsonDocument.Parse(json);
                    if (!doc.RootElement.TryGetProperty("Peer", out var peerMap) || peerMap.ValueKind != JsonValueKind.Object)
                    {
                        return peers;
                    }

                    foreach (var prop in peerMap.EnumerateObject())
                    {
                        if (ct.IsCancellationRequested) break;
                        var peer = prop.Value;
                        if (peer.ValueKind != JsonValueKind.Object) continue;

                        if (peer.TryGetProperty("Online", out var onlineEl) && onlineEl.ValueKind == JsonValueKind.False)
                        {
                            continue;
                        }

                        var hostName = peer.TryGetProperty("HostName", out var hnEl) && hnEl.ValueKind == JsonValueKind.String
                            ? hnEl.GetString()?.Trim()
                            : string.Empty;

                        string targetHost = null;
                        if (peer.TryGetProperty("TailscaleIPs", out var ipsEl) && ipsEl.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var ip in ipsEl.EnumerateArray())
                            {
                                if (ip.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(ip.GetString()))
                                {
                                    targetHost = ip.GetString().Trim();
                                    break;
                                }
                            }
                        }

                        if (string.IsNullOrEmpty(targetHost) && peer.TryGetProperty("DNSName", out var dnsEl) && dnsEl.ValueKind == JsonValueKind.String)
                        {
                            targetHost = dnsEl.GetString()?.Trim().TrimEnd('.');
                        }

                        if (!string.IsNullOrEmpty(targetHost))
                        {
                            var label = string.IsNullOrEmpty(hostName)
                                ? $"{targetHost} (Rede privada)"
                                : $"{hostName} (Rede privada)";
                            peers.Add(new DiscoveryCandidate(
                                $"http://{targetHost}:{_port}",
                                label,
                                RuntimeOrigin.PrivateNetwork));
                        }
                    }
                }
                catch
                {
                    // Tailscale CLI is optional on Windows host
                }
                return peers;
            }, ct);
        }

        private async Task<AssistantEndpoint> ProbeCandidateAsync(DiscoveryCandidate candidate, CancellationToken ct)
        {
            var health = await _client.CheckHealthAsync(candidate.BaseUrl, _scanTimeout, ct).ConfigureAwait(false);
            if (health == null)
            {
                return null;
            }
            return new AssistantEndpoint
            {
                BaseUrl = candidate.BaseUrl.TrimEnd('/'),
                DisplayName = candidate.DisplayName,
                Origin = candidate.Origin,
                Health = health
            };
        }
    }
}
