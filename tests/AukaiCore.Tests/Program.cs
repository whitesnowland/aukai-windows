using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AukaiWindowsCore;

namespace AukaiCoreTests
{
    internal class FakeProcessRunner : IProcessRunner
    {
        public bool DockerExeExists = true;
        public bool DockerCliExists = false;
        public int DockerInfoFailsRemaining = 0;
        public bool WslReady = true;
        public bool WingetAvailable = true;
        public bool WslInstallShouldFail = false;
        public bool DockerWingetInstallShouldFail = false;
        public bool RebootShouldFail = false;
        public int WslInstallDelayMs = 0;
        public int DockerInstallDelayMs = 0;
        public bool ComposeUpShouldFail = false;
        public bool LaunchedDockerDesktop = false;
        public List<string> LaunchedTargets = new List<string>();
        public List<string> InvokedCommands = new List<string>();
        public Action OnComposeUpSuccess;

        public bool FileExists(string path)
        {
            if (path != null && path.EndsWith("Docker Desktop.exe", StringComparison.OrdinalIgnoreCase))
            {
                return DockerExeExists;
            }
            if (path != null && path.EndsWith("docker-compose.yml", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return false;
        }

        public bool DirectoryExists(string path) => !string.IsNullOrEmpty(path);

        public void LaunchDetached(string filePath)
        {
            LaunchedTargets.Add(filePath);
            if (filePath != null && filePath.EndsWith("Docker Desktop.exe", StringComparison.OrdinalIgnoreCase))
            {
                LaunchedDockerDesktop = true;
            }
        }

        public async Task<ProcessResult> RunAsync(string fileName, string arguments, string workingDirectory, Action<string> onLine, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            InvokedCommands.Add(fileName + " " + arguments);

            if (fileName == "wsl" && arguments.StartsWith("--status", StringComparison.OrdinalIgnoreCase))
            {
                return WslReady
                    ? new ProcessResult { ExitCode = 0, Output = "Default Distribution: Ubuntu\r\nDefault Version: 2\r\n" }
                    : new ProcessResult { ExitCode = 1, Output = "WSL is not installed\r\n" };
            }

            if (fileName == "wsl" && arguments.StartsWith("--install", StringComparison.OrdinalIgnoreCase))
            {
                if (WslInstallDelayMs > 0)
                {
                    await Task.Delay(WslInstallDelayMs, ct).ConfigureAwait(false);
                }
                onLine?.Invoke("Instalando: Subsistema do Windows para Linux");
                if (WslInstallShouldFail)
                {
                    return new ProcessResult { ExitCode = 1, Output = "Instalando...\r\nAccess denied by UAC\r\n" };
                }
                WslReady = true;
                return new ProcessResult { ExitCode = 0, Output = "A operacao foi concluida com exito.\r\n" };
            }

            if (fileName == "winget" && arguments.StartsWith("--version", StringComparison.OrdinalIgnoreCase))
            {
                return WingetAvailable
                    ? new ProcessResult { ExitCode = 0, Output = "v1.10.340\r\n" }
                    : new ProcessResult { ExitCode = -1, Output = "winget not found\r\n" };
            }

            if (fileName == "winget" && arguments.StartsWith("install", StringComparison.OrdinalIgnoreCase))
            {
                if (DockerInstallDelayMs > 0)
                {
                    await Task.Delay(DockerInstallDelayMs, ct).ConfigureAwait(false);
                }
                onLine?.Invoke("Installing Docker.DockerDesktop");
                if (DockerWingetInstallShouldFail)
                {
                    return new ProcessResult { ExitCode = 1, Output = "Downloading...\r\nInstaller failed with code 1603\r\n" };
                }
                DockerExeExists = true;
                return new ProcessResult { ExitCode = 0, Output = "Successfully installed\r\n" };
            }

            if (fileName == "shutdown" && arguments.Contains("/r"))
            {
                return RebootShouldFail
                    ? new ProcessResult { ExitCode = 1, Output = "shutdown denied" }
                    : new ProcessResult { ExitCode = 0, Output = string.Empty };
            }

            if (fileName == "docker" && arguments.StartsWith("info", StringComparison.OrdinalIgnoreCase))
            {
                if (DockerInfoFailsRemaining > 0)
                {
                    DockerInfoFailsRemaining--;
                    return new ProcessResult { ExitCode = 1, Output = "daemon not running" };
                }
                return new ProcessResult { ExitCode = 0, Output = "29.10.2" };
            }

            if (fileName == "docker" && arguments.StartsWith("--version", StringComparison.OrdinalIgnoreCase))
            {
                return DockerCliExists
                    ? new ProcessResult { ExitCode = 0, Output = "Docker version 29.10.2" }
                    : new ProcessResult { ExitCode = -1, Output = "docker not found" };
            }

            if (fileName == "docker" && arguments.Contains("compose"))
            {
                onLine?.Invoke("Container aukai-1 Starting");
                if (ComposeUpShouldFail)
                {
                    return new ProcessResult { ExitCode = 1, Output = "compose error" };
                }
                OnComposeUpSuccess?.Invoke();
                return new ProcessResult { ExitCode = 0, Output = "Container aukai-1 Started" };
            }

            return new ProcessResult { ExitCode = 0, Output = "ok" };
        }
    }

    internal class MockReplayEvent
    {
        public string Kind { get; set; }
        public string Text { get; set; }
        public string MessageId { get; set; }
    }

    internal class MockStoredSession
    {
        public string SessionId { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
        public List<MockReplayEvent> Events { get; set; } = new List<MockReplayEvent>();
    }

    internal class InMemoryMockRuntimeServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly Task _acceptLoop;
        private readonly object _sessionsLock = new object();
        private int _sessionSeq = 0;

        public int Port { get; private set; }
        public string BaseUrl => "http://127.0.0.1:" + Port;
        public bool IsOnline = true;
        public bool Authenticated = true;
        public bool FailSessionLoad = false;
        public int ActiveSessions = 0;
        public int PeakSessions = 0;
        public string ExpectedLoginCode = "CODE-OK-777";
        public string NextReply = "Olá! Qual nome você gostaria de me dar?";
        public List<MockStoredSession> StoredSessions { get; } = new List<MockStoredSession>();
        public Dictionary<string, string> WorkspaceFiles { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> FileStatusOverrides { get; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public bool SupportFilesEndpoint { get; set; } = true;

        public InMemoryMockRuntimeServer()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
        }

        private async Task AcceptLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient client = null;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                    var captured = client;
                    _ = Task.Run(() => HandleClientAsync(captured, ct));
                }
                catch
                {
                    client?.Close();
                    break;
                }
            }
        }

        private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
        {
            using (client)
            {
                var stream = client.GetStream();
                if (!IsOnline) return;

                var reqText = await ReadHttpHeaderAsync(stream, ct).ConfigureAwait(false);
                if (string.IsNullOrEmpty(reqText)) return;

                var lines = reqText.Split(new[] { "\r\n" }, StringSplitOptions.None);
                var parts = lines[0].Split(' ');
                var method = parts[0];
                var rawTarget = parts[1];
                var qIdx = rawTarget.IndexOf('?');
                var path = qIdx >= 0 ? rawTarget.Substring(0, qIdx) : rawTarget;
                var query = qIdx >= 0 ? rawTarget.Substring(qIdx + 1) : string.Empty;

                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 1; i < lines.Length; i++)
                {
                    int sep = lines[i].IndexOf(':');
                    if (sep > 0)
                    {
                        headers[lines[i].Substring(0, sep).Trim()] = lines[i].Substring(sep + 1).Trim();
                    }
                }

                string body = string.Empty;
                if (headers.TryGetValue("Content-Length", out var lenStr) && int.TryParse(lenStr, out var contentLen) && contentLen > 0)
                {
                    var buf = new byte[contentLen];
                    int read = 0;
                    while (read < contentLen)
                    {
                        int n = await stream.ReadAsync(buf, read, contentLen - read, ct).ConfigureAwait(false);
                        if (n <= 0) break;
                        read += n;
                    }
                    body = Encoding.UTF8.GetString(buf, 0, read);
                }

                if (method == "GET" && path == "/health")
                {
                    await WriteJsonResponseAsync(stream, 200, "OK", new Dictionary<string, object>
                    {
                        { "service", "aukai-runtime" },
                        { "status", "ok" },
                        { "version", "0.3.0" },
                        { "protocol", "acp" },
                        { "acp_path", "/acp" },
                        { "files_path", SupportFilesEndpoint ? "/files" : null },
                        { "authenticated", Authenticated },
                        { "active_sessions", ActiveSessions },
                        { "permission_level", "balanced" },
                        { "tailscale_connected", false }
                    }, ct).ConfigureAwait(false);
                    return;
                }

                if (path == "/files" && SupportFilesEndpoint)
                {
                    if (method != "GET")
                    {
                        await WriteJsonResponseAsync(stream, 405, "Method Not Allowed", new Dictionary<string, object>
                        {
                            { "error", "method_not_allowed" },
                            { "message", "Only GET is allowed." }
                        }, ct).ConfigureAwait(false);
                        return;
                    }

                    string fileParam = null;
                    foreach (var kv in query.Split('&'))
                    {
                        var eq = kv.IndexOf('=');
                        if (eq > 0 && string.Equals(kv.Substring(0, eq), "path", StringComparison.OrdinalIgnoreCase))
                        {
                            fileParam = Uri.UnescapeDataString(kv.Substring(eq + 1).Replace("+", " "));
                            break;
                        }
                    }

                    if (string.IsNullOrWhiteSpace(fileParam))
                    {
                        await WriteJsonResponseAsync(stream, 400, "Bad Request", new Dictionary<string, object>
                        {
                            { "error", "invalid_path" },
                            { "message", "Missing path" }
                        }, ct).ConfigureAwait(false);
                        return;
                    }

                    if (FileStatusOverrides.TryGetValue(fileParam, out var forcedStatus))
                    {
                        var errCode = forcedStatus switch
                        {
                            403 => "forbidden",
                            413 => "file_too_large",
                            415 => "binary_not_supported",
                            400 => "invalid_path",
                            _ => "not_found"
                        };
                        await WriteJsonResponseAsync(stream, forcedStatus, "Error", new Dictionary<string, object>
                        {
                            { "error", errCode },
                            { "message", "Simulated error" }
                        }, ct).ConfigureAwait(false);
                        return;
                    }

                    var lookupKey = fileParam;
                    if (lookupKey.StartsWith("file:///home/aukai/assistant/", StringComparison.OrdinalIgnoreCase))
                    {
                        lookupKey = lookupKey.Substring("file:///home/aukai/assistant/".Length);
                    }

                    if (lookupKey.Contains("..") || lookupKey.StartsWith("/etc/", StringComparison.OrdinalIgnoreCase) || lookupKey.Contains(".gemini"))
                    {
                        await WriteJsonResponseAsync(stream, 403, "Forbidden", new Dictionary<string, object>
                        {
                            { "error", "forbidden" },
                            { "message", "Forbidden" }
                        }, ct).ConfigureAwait(false);
                        return;
                    }

                    if (WorkspaceFiles.TryGetValue(lookupKey, out var fileContent))
                    {
                        var name = Path.GetFileName(lookupKey);
                        var ext = Path.GetExtension(name).ToLowerInvariant();
                        await WriteJsonResponseAsync(stream, 200, "OK", new Dictionary<string, object>
                        {
                            { "path", lookupKey.Replace('\\', '/') },
                            { "name", name },
                            { "extension", ext },
                            { "size_bytes", Encoding.UTF8.GetByteCount(fileContent) },
                            { "encoding", "utf-8" },
                            { "content", fileContent }
                        }, ct).ConfigureAwait(false);
                        return;
                    }

                    await WriteJsonResponseAsync(stream, 404, "Not Found", new Dictionary<string, object>
                    {
                        { "error", "not_found" },
                        { "message", "File not found." }
                    }, ct).ConfigureAwait(false);
                    return;
                }

                if (method == "POST" && path == "/auth/login/start")
                {
                    await WriteJsonResponseAsync(stream, 200, "OK", new Dictionary<string, object>
                    {
                        { "authenticated", Authenticated },
                        { "status", Authenticated ? "authenticated" : "awaiting_code" },
                        { "login_url", Authenticated ? null : "https://accounts.google.com/mock-login" }
                    }, ct).ConfigureAwait(false);
                    return;
                }

                if (method == "POST" && path == "/auth/login/code")
                {
                    using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
                    var code = doc.RootElement.TryGetProperty("code", out var cEl) ? cEl.GetString() : string.Empty;
                    if (code == ExpectedLoginCode)
                    {
                        Authenticated = true;
                        await WriteJsonResponseAsync(stream, 200, "OK", new Dictionary<string, object>
                        {
                            { "authenticated", true },
                            { "status", "authenticated" }
                        }, ct).ConfigureAwait(false);
                    }
                    else
                    {
                        await WriteJsonResponseAsync(stream, 400, "Bad Request", new Dictionary<string, object>
                        {
                            { "authenticated", false },
                            { "status", "failed" },
                            { "error", "Código inválido." }
                        }, ct).ConfigureAwait(false);
                    }
                    return;
                }

                if (method == "GET" && path == "/acp" && headers.TryGetValue("Sec-WebSocket-Key", out var wsKey))
                {
                    await HandleWebSocketAsync(stream, wsKey, ct).ConfigureAwait(false);
                    return;
                }

                await WriteJsonResponseAsync(stream, 404, "Not Found", new Dictionary<string, object> { { "error", "not found" } }, ct).ConfigureAwait(false);
            }
        }

        private async Task HandleWebSocketAsync(NetworkStream stream, string wsKey, CancellationToken ct)
        {
            var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(wsKey + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            var handshake = Encoding.ASCII.GetBytes(
                "HTTP/1.1 101 Switching Protocols\r\n" +
                "Upgrade: websocket\r\n" +
                "Connection: Upgrade\r\n" +
                "Sec-WebSocket-Accept: " + accept + "\r\n\r\n");
            await stream.WriteAsync(handshake, ct).ConfigureAwait(false);

            int count = Interlocked.Increment(ref ActiveSessions);
            if (count > PeakSessions) PeakSessions = count;

            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var msg = await ReadWsFrameAsync(stream, ct).ConfigureAwait(false);
                    if (msg == null) break;

                    using var doc = JsonDocument.Parse(msg);
                    var root = doc.RootElement;
                    if (!root.TryGetProperty("method", out var methodEl)) continue;
                    var method = methodEl.GetString();
                    var id = root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number
                        ? (object)idEl.GetInt32()
                        : null;

                    if (method == "initialize")
                    {
                        await SendWsTextAsync(stream, JsonSerializer.Serialize(new Dictionary<string, object>
                        {
                            { "jsonrpc", "2.0" },
                            { "id", id },
                            { "result", new Dictionary<string, object> { { "protocolVersion", 1 } } }
                        }), ct).ConfigureAwait(false);
                    }
                    else if (method == "session/list")
                    {
                        var listed = new List<Dictionary<string, object>>();
                        lock (_sessionsLock)
                        {
                            foreach (var s in StoredSessions)
                            {
                                listed.Add(new Dictionary<string, object>
                                {
                                    { "sessionId", s.SessionId },
                                    { "cwd", "/home/aukai/assistant" },
                                    { "updatedAt", s.UpdatedAt.ToString("O") }
                                });
                            }
                        }
                        await SendWsTextAsync(stream, JsonSerializer.Serialize(new Dictionary<string, object>
                        {
                            { "jsonrpc", "2.0" },
                            { "id", id },
                            { "result", new Dictionary<string, object> { { "sessions", listed } } }
                        }), ct).ConfigureAwait(false);
                    }
                    else if (method == "session/load")
                    {
                        string reqSid = null;
                        if (root.TryGetProperty("params", out var lp) && lp.ValueKind == JsonValueKind.Object
                            && lp.TryGetProperty("sessionId", out var sidEl) && sidEl.ValueKind == JsonValueKind.String)
                        {
                            reqSid = sidEl.GetString();
                        }

                        MockStoredSession target = null;
                        lock (_sessionsLock)
                        {
                            target = StoredSessions.Find(s => s.SessionId == reqSid);
                        }

                        if (FailSessionLoad || target == null)
                        {
                            await SendWsTextAsync(stream, JsonSerializer.Serialize(new Dictionary<string, object>
                            {
                                { "jsonrpc", "2.0" },
                                { "id", id },
                                { "error", new Dictionary<string, object> { { "code", -32000 }, { "message", "Session not found" } } }
                            }), ct).ConfigureAwait(false);
                        }
                        else
                        {
                            List<MockReplayEvent> snapshot;
                            lock (_sessionsLock)
                            {
                                snapshot = new List<MockReplayEvent>(target.Events);
                            }

                            foreach (var ev in snapshot)
                            {
                                var upd = new Dictionary<string, object>
                                {
                                    { "sessionUpdate", ev.Kind },
                                    { "content", new Dictionary<string, object> { { "type", "text" }, { "text", ev.Text } } }
                                };
                                if (!string.IsNullOrEmpty(ev.MessageId))
                                {
                                    upd["messageId"] = ev.MessageId;
                                }
                                await SendWsTextAsync(stream, JsonSerializer.Serialize(new Dictionary<string, object>
                                {
                                    { "jsonrpc", "2.0" },
                                    { "method", "session/update" },
                                    { "params", new Dictionary<string, object> { { "update", upd } } }
                                }), ct).ConfigureAwait(false);
                            }

                            await SendWsTextAsync(stream, JsonSerializer.Serialize(new Dictionary<string, object>
                            {
                                { "jsonrpc", "2.0" },
                                { "id", id },
                                { "result", new Dictionary<string, object> { { "sessionId", target.SessionId } } }
                            }), ct).ConfigureAwait(false);
                        }
                    }
                    else if (method == "session/new")
                    {
                        var newId = "sess-" + Interlocked.Increment(ref _sessionSeq);
                        lock (_sessionsLock)
                        {
                            StoredSessions.Add(new MockStoredSession
                            {
                                SessionId = newId,
                                UpdatedAt = DateTimeOffset.UtcNow.AddSeconds(_sessionSeq)
                            });
                        }
                        await SendWsTextAsync(stream, JsonSerializer.Serialize(new Dictionary<string, object>
                        {
                            { "jsonrpc", "2.0" },
                            { "id", id },
                            { "result", new Dictionary<string, object> { { "sessionId", newId } } }
                        }), ct).ConfigureAwait(false);
                    }
                    else if (method == "session/prompt")
                    {
                        string promptSid = null;
                        string promptText = null;
                        if (root.TryGetProperty("params", out var pp) && pp.ValueKind == JsonValueKind.Object)
                        {
                            if (pp.TryGetProperty("sessionId", out var pSidEl) && pSidEl.ValueKind == JsonValueKind.String)
                            {
                                promptSid = pSidEl.GetString();
                            }
                            if (pp.TryGetProperty("prompt", out var pArr) && pArr.ValueKind == JsonValueKind.Array && pArr.GetArrayLength() > 0)
                            {
                                var first = pArr[0];
                                if (first.TryGetProperty("text", out var tEl) && tEl.ValueKind == JsonValueKind.String)
                                {
                                    promptText = tEl.GetString();
                                }
                            }
                        }

                        lock (_sessionsLock)
                        {
                            var sess = StoredSessions.Find(s => s.SessionId == promptSid);
                            if (sess != null)
                            {
                                if (!string.IsNullOrEmpty(promptText))
                                {
                                    sess.Events.Add(new MockReplayEvent { Kind = "user_message_chunk", Text = promptText });
                                }
                                sess.Events.Add(new MockReplayEvent { Kind = "agent_message_chunk", Text = NextReply, MessageId = "msg-" + sess.Events.Count });
                                sess.UpdatedAt = DateTimeOffset.UtcNow.AddSeconds(Interlocked.Increment(ref _sessionSeq));
                            }
                        }
                        // Internal thought chunk must NOT leak into visible response
                        await SendWsTextAsync(stream, JsonSerializer.Serialize(new Dictionary<string, object>
                        {
                            { "jsonrpc", "2.0" },
                            { "method", "session/update" },
                            {
                                "params",
                                new Dictionary<string, object>
                                {
                                    {
                                        "update",
                                        new Dictionary<string, object>
                                        {
                                            { "sessionUpdate", "agent_thought_chunk" },
                                            { "content", new Dictionary<string, object> { { "text", "[THOUGHT_SECRET]" } } }
                                        }
                                    }
                                }
                            }
                        }), ct).ConfigureAwait(false);

                        // Visible assistant message chunk
                        await SendWsTextAsync(stream, JsonSerializer.Serialize(new Dictionary<string, object>
                        {
                            { "jsonrpc", "2.0" },
                            { "method", "session/update" },
                            {
                                "params",
                                new Dictionary<string, object>
                                {
                                    {
                                        "update",
                                        new Dictionary<string, object>
                                        {
                                            { "sessionUpdate", "agent_message_chunk" },
                                            { "content", new Dictionary<string, object> { { "text", NextReply } } }
                                        }
                                    }
                                }
                            }
                        }), ct).ConfigureAwait(false);

                        await SendWsTextAsync(stream, JsonSerializer.Serialize(new Dictionary<string, object>
                        {
                            { "jsonrpc", "2.0" },
                            { "id", id },
                            { "result", new Dictionary<string, object> { { "stopReason", "end_turn" } } }
                        }), ct).ConfigureAwait(false);
                    }
                }
            }
            catch
            {
                // Client disconnected
            }
            finally
            {
                Interlocked.Decrement(ref ActiveSessions);
            }
        }

        private static async Task<string> ReadHttpHeaderAsync(NetworkStream stream, CancellationToken ct)
        {
            var sb = new StringBuilder();
            var buf = new byte[1];
            while (sb.Length < 16384)
            {
                int n = await stream.ReadAsync(buf, 0, 1, ct).ConfigureAwait(false);
                if (n <= 0) return null;
                sb.Append((char)buf[0]);
                if (sb.Length >= 4 && sb.ToString(sb.Length - 4, 4) == "\r\n\r\n")
                {
                    return sb.ToString(0, sb.Length - 4);
                }
            }
            return null;
        }

        private static async Task WriteJsonResponseAsync(NetworkStream stream, int code, string status, Dictionary<string, object> payload, CancellationToken ct)
        {
            var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
            var head = Encoding.ASCII.GetBytes(
                $"HTTP/1.1 {code} {status}\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(head, ct).ConfigureAwait(false);
            await stream.WriteAsync(body, ct).ConfigureAwait(false);
        }

        private static async Task<string> ReadWsFrameAsync(NetworkStream stream, CancellationToken ct)
        {
            var head = new byte[2];
            if (!await ReadExactAsync(stream, head, 2, ct).ConfigureAwait(false)) return null;
            int opcode = head[0] & 0x0F;
            bool masked = (head[1] & 0x80) != 0;
            int len = head[1] & 0x7F;
            if (len == 126)
            {
                var ext = new byte[2];
                if (!await ReadExactAsync(stream, ext, 2, ct).ConfigureAwait(false)) return null;
                len = (ext[0] << 8) | ext[1];
            }
            var mask = new byte[4];
            if (masked && !await ReadExactAsync(stream, mask, 4, ct).ConfigureAwait(false)) return null;
            var payload = new byte[len];
            if (len > 0 && !await ReadExactAsync(stream, payload, len, ct).ConfigureAwait(false)) return null;
            if (masked)
            {
                for (int i = 0; i < len; i++) payload[i] = (byte)(payload[i] ^ mask[i & 3]);
            }
            if (opcode == 0x8) return null;
            return Encoding.UTF8.GetString(payload);
        }

        private static async Task SendWsTextAsync(NetworkStream stream, string text, CancellationToken ct)
        {
            var data = Encoding.UTF8.GetBytes(text);
            var header = new List<byte> { 0x81 };
            if (data.Length < 126)
            {
                header.Add((byte)data.Length);
            }
            else
            {
                header.Add(126);
                header.Add((byte)((data.Length >> 8) & 0xFF));
                header.Add((byte)(data.Length & 0xFF));
            }
            var frame = new byte[header.Count + data.Length];
            header.CopyTo(frame, 0);
            Buffer.BlockCopy(data, 0, frame, header.Count, data.Length);
            await stream.WriteAsync(frame, ct).ConfigureAwait(false);
        }

        private static async Task<bool> ReadExactAsync(NetworkStream stream, byte[] buf, int count, CancellationToken ct)
        {
            int read = 0;
            while (read < count)
            {
                int n = await stream.ReadAsync(buf, read, count - read, ct).ConfigureAwait(false);
                if (n <= 0) return false;
                read += n;
            }
            return true;
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _listener.Stop(); } catch { }
            try { _acceptLoop.Wait(500); } catch { }
            _cts.Dispose();
        }
    }

    internal static class Program
    {
        private static int _passed;
        private static int _failed;

        private static void Assert(bool cond, string label)
        {
            if (cond)
            {
                _passed++;
                Console.WriteLine("PASS: " + label);
            }
            else
            {
                _failed++;
                Console.Error.WriteLine("FAIL: " + label);
            }
        }

        public static async Task<int> Main()
        {
            TestMarkdownParser();
            TestPreferencesStoreNeverStoresTokens();
            await TestScenario1And2And3LocalEnvAndDockerAutoStartAsync();
            await TestScenario4RemotePriorityWithoutStartingLocalAsync();
            await TestScenario5GuidedLoginFlowAsync();
            await TestScenario6MultipleAssistantsAsync();
            await TestScenario7And8And9And10DailyChatOfflineAndRestartAsync();
            await TestScenario11And12ConcurrentInterfacesAndGracefulShutdownAsync();
            await TestDesktopOnboardingScenariosAsync();
            await TestContinuousAssistantSessionScenariosAsync();
            TestChatTextRenderingScenarios();
            await TestInternalFileViewerScenariosAsync();

            Console.WriteLine($"\nResultado AukaiCore.Tests: {_passed} passou, {_failed} falhou.");
            return _failed == 0 ? 0 : 1;
        }

        private static void TestMarkdownParser()
        {
            var blocks = MarkdownParser.ParseBlocks("# Titulo\n\nTexto **forte** e `codigo`.\n\n- Item A\n1. Passo 1\n```\nline1\n```");
            Assert(blocks.Count == 5, "MarkdownParser reconhece 5 blocos (heading, paragraph, bullet, numbered, code)");
            Assert(blocks[0].Kind == MarkdownBlockKind.Heading && blocks[0].Level == 1, "MarkdownParser extrai heading H1");
            Assert(blocks[1].Inlines.Count >= 4, "MarkdownParser extrai spans negrito e codigo inline");
            Assert(blocks[4].Kind == MarkdownBlockKind.CodeBlock && blocks[4].RawText.Contains("line1"), "MarkdownParser extrai bloco de codigo cercado");
        }

        private static void TestPreferencesStoreNeverStoresTokens()
        {
            var tmpPath = Path.Combine(Path.GetTempPath(), "aukai-prefs-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var store = new PreferencesStore(tmpPath);
                store.Save(new AppPreferences
                {
                    DefaultBaseUrl = "http://127.0.0.1:47821",
                    DefaultDisplayName = "Aukai (Este computador)",
                    DefaultOrigin = RuntimeOrigin.Local.ToString()
                });
                var loaded = store.Load();
                var raw = File.ReadAllText(tmpPath);
                Assert(loaded != null && loaded.DefaultBaseUrl == "http://127.0.0.1:47821", "PreferencesStore persiste e recarrega endpoint padrao");
                Assert(!raw.Contains("token") && !raw.Contains("password"), "PreferencesStore nao grava campos de token ou senha");
            }
            finally
            {
                if (File.Exists(tmpPath)) File.Delete(tmpPath);
            }
        }

        private static async Task TestScenario1And2And3LocalEnvAndDockerAutoStartAsync()
        {
            using var runtimeClient = new RuntimeClient();
            using var mockServer = new InMemoryMockRuntimeServer { IsOnline = false, Authenticated = true };

            var runner = new FakeProcessRunner
            {
                DockerExeExists = true,
                DockerInfoFailsRemaining = 2,
                OnComposeUpSuccess = () => mockServer.IsOnline = true
            };
            var stages = new List<string>();
            var env = new LocalEnvironmentManager(
                runner, runtimeClient, runtimeDir: "C:\\fake\\aukai-runtime",
                dockerStartTimeout: TimeSpan.FromSeconds(5), pollInterval: TimeSpan.FromMilliseconds(50), port: mockServer.Port);

            var res = await env.EnsureLocalAssistantReadyAsync(false, p =>
            {
                var title = LocalEnvProgress.StageTitle(p.Stage);
                if (!stages.Contains(title)) stages.Add(title);
            }, CancellationToken.None);

            Assert(res.Success, "Scenario 1 & 2: preparo local concluido com sucesso apos auto-start do Docker Desktop");
            Assert(runner.LaunchedDockerDesktop, "Scenario 2: Docker Desktop parado foi iniciado automaticamente");
            Assert(stages.Contains("Verificando ambiente") && stages.Contains("Preparando assistente") && stages.Contains("Conectando"),
                "Scenario 1: etapas em linguagem humana emitidas na ordem esperada");

            var missingRunner = new FakeProcessRunner { DockerExeExists = false, DockerInfoFailsRemaining = 5 };
            var missingEnv = new LocalEnvironmentManager(
                missingRunner, runtimeClient, runtimeDir: "C:\\fake\\aukai-runtime",
                dockerStartTimeout: TimeSpan.FromSeconds(1), pollInterval: TimeSpan.FromMilliseconds(50), port: mockServer.Port);
            var missingRes = await missingEnv.EnsureLocalAssistantReadyAsync(false, null, CancellationToken.None);
            Assert(!missingRes.Success && missingRes.HumanError.Contains("Docker Desktop"),
                "Scenario 3: falha clara quando Docker Desktop nao esta instalado");

            var slowRunner = new FakeProcessRunner { DockerExeExists = true, DockerInfoFailsRemaining = 100 };
            var slowEnv = new LocalEnvironmentManager(
                slowRunner, runtimeClient, runtimeDir: "C:\\fake\\aukai-runtime",
                dockerStartTimeout: TimeSpan.FromSeconds(5), pollInterval: TimeSpan.FromMilliseconds(50), port: mockServer.Port);
            using (var cancelCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(120)))
            {
                var cancelRes = await slowEnv.EnsureLocalAssistantReadyAsync(false, null, cancelCts.Token);
                Assert(!cancelRes.Success && cancelRes.Cancelled,
                    "Scenario 2 (cancelamento): cancelar durante inicializacao do Docker Desktop encerra limpo");
            }

            var timeoutRunner = new FakeProcessRunner { DockerExeExists = true, DockerInfoFailsRemaining = 100 };
            var timeoutEnv = new LocalEnvironmentManager(
                timeoutRunner, runtimeClient, runtimeDir: "C:\\fake\\aukai-runtime",
                dockerStartTimeout: TimeSpan.FromMilliseconds(150), pollInterval: TimeSpan.FromMilliseconds(40), port: mockServer.Port);
            var timeoutRes = await timeoutEnv.EnsureLocalAssistantReadyAsync(false, null, CancellationToken.None);
            Assert(!timeoutRes.Success && !timeoutRes.Cancelled && timeoutRes.HumanError.Contains("demorou"),
                "Scenario 3 (timeout): informa erro acionavel quando Docker Desktop excede o tempo limite");
        }

        private static async Task TestScenario4RemotePriorityWithoutStartingLocalAsync()
        {
            var tmpPrefs = Path.Combine(Path.GetTempPath(), "aukai-s4-" + Guid.NewGuid().ToString("N") + ".json");
            using (var runtimeClient = new RuntimeClient())
            using (var remoteServer = new InMemoryMockRuntimeServer { Authenticated = true })
            {
                var runner = new FakeProcessRunner();
                var env = new LocalEnvironmentManager(runner, runtimeClient, runtimeDir: "C:\\fake", port: 59991);
                var discovery = new DiscoveryService(runtimeClient, new[]
                {
                    new DiscoveryCandidate("http://127.0.0.1:59991", "Aukai (Local)", RuntimeOrigin.Local),
                    new DiscoveryCandidate(remoteServer.BaseUrl, "aukai (Rede privada)", RuntimeOrigin.PrivateNetwork)
                }, TimeSpan.FromMilliseconds(500));

                var ctrl = new AppController(new PreferencesStore(tmpPrefs), runtimeClient, discovery, env);
                await ctrl.StartupAsync();

                Assert(ctrl.CurrentScreen == AppScreenState.RemoteSuggested, "Scenario 4: sugere conectar diretamente ao assistente da rede privada");
                Assert(!runner.LaunchedDockerDesktop && runner.InvokedCommands.Count == 0, "Scenario 4: nao inicia Docker local quando ha assistente na rede privada");
                await ctrl.ShutdownAsync();
            }
            if (File.Exists(tmpPrefs)) File.Delete(tmpPrefs);
        }

        private static async Task TestScenario5GuidedLoginFlowAsync()
        {
            var tmpPrefs = Path.Combine(Path.GetTempPath(), "aukai-s5-" + Guid.NewGuid().ToString("N") + ".json");
            using (var runtimeClient = new RuntimeClient())
            using (var server = new InMemoryMockRuntimeServer { Authenticated = false })
            {
                var discovery = new DiscoveryService(runtimeClient, new[]
                {
                    new DiscoveryCandidate(server.BaseUrl, "Aukai (Este computador)", RuntimeOrigin.Local)
                }, TimeSpan.FromSeconds(1));
                var env = new LocalEnvironmentManager(new FakeProcessRunner(), runtimeClient, port: server.Port);
                var ctrl = new AppController(new PreferencesStore(tmpPrefs), runtimeClient, discovery, env);

                await ctrl.StartupAsync();
                Assert(ctrl.DiscoveredEndpoints.Count == 1 && !ctrl.DiscoveredEndpoints[0].IsAuthenticated, "Scenario 5: identifica assistente com Login necessario");

                await ctrl.ConnectToEndpointAsync(ctrl.DiscoveredEndpoints[0]);
                Assert(ctrl.CurrentScreen == AppScreenState.LoginRequired, "Scenario 5: abre tela de Login necessario ao selecionar assistente nao autenticado");

                var startRes = await ctrl.StartGuidedLoginAsync();
                Assert(!string.IsNullOrEmpty(startRes.LoginUrl) && startRes.LoginUrl.StartsWith("https://"), "Scenario 5: obtem URL oficial de login");

                var codeRes = await ctrl.SubmitLoginCodeAsync("CODE-OK-777");
                Assert(codeRes.Authenticated && ctrl.CurrentScreen == AppScreenState.Chat, "Scenario 5: conclui login oficial e entra direto na conversa");

                var savedJson = File.ReadAllText(tmpPrefs);
                Assert(!savedJson.Contains("CODE-OK-777"), "Scenario 5: codigo de autorizacao nunca e persistido em disco");
                await ctrl.ShutdownAsync();
            }
            if (File.Exists(tmpPrefs)) File.Delete(tmpPrefs);
        }

        private static async Task TestScenario6MultipleAssistantsAsync()
        {
            var tmpPrefs = Path.Combine(Path.GetTempPath(), "aukai-s6-" + Guid.NewGuid().ToString("N") + ".json");
            using (var runtimeClient = new RuntimeClient())
            using (var localSrv = new InMemoryMockRuntimeServer { Authenticated = true })
            using (var remoteSrv = new InMemoryMockRuntimeServer { Authenticated = false })
            {
                var discovery = new DiscoveryService(runtimeClient, new[]
                {
                    new DiscoveryCandidate(localSrv.BaseUrl, "Aukai (Este computador)", RuntimeOrigin.Local),
                    new DiscoveryCandidate(remoteSrv.BaseUrl, "aukai (Rede privada)", RuntimeOrigin.PrivateNetwork)
                }, TimeSpan.FromSeconds(1));
                var env = new LocalEnvironmentManager(new FakeProcessRunner(), runtimeClient, port: localSrv.Port);
                var ctrl = new AppController(new PreferencesStore(tmpPrefs), runtimeClient, discovery, env);

                await ctrl.StartupAsync();
                Assert(ctrl.CurrentScreen == AppScreenState.MultipleAssistants && ctrl.DiscoveredEndpoints.Count == 2,
                    "Scenario 6: lista multiplos assistentes com origem e status distintos");
                await ctrl.ShutdownAsync();
            }
            if (File.Exists(tmpPrefs)) File.Delete(tmpPrefs);
        }

        private static async Task TestScenario7And8And9And10DailyChatOfflineAndRestartAsync()
        {
            var tmpPrefs = Path.Combine(Path.GetTempPath(), "aukai-s7-" + Guid.NewGuid().ToString("N") + ".json");
            using (var runtimeClient = new RuntimeClient())
            using (var server = new InMemoryMockRuntimeServer { Authenticated = true, NextReply = "Olá! Qual nome você quer me dar?" })
            {
                var prefs = new PreferencesStore(tmpPrefs);
                prefs.Save(new AppPreferences
                {
                    DefaultBaseUrl = server.BaseUrl,
                    DefaultDisplayName = "Aukai (Este computador)",
                    DefaultOrigin = RuntimeOrigin.Local.ToString()
                });

                var discovery = new DiscoveryService(runtimeClient, new[]
                {
                    new DiscoveryCandidate(server.BaseUrl, "Aukai (Este computador)", RuntimeOrigin.Local)
                }, TimeSpan.FromSeconds(1));
                var env = new LocalEnvironmentManager(new FakeProcessRunner(), runtimeClient, port: server.Port);
                var ctrl = new AppController(prefs, runtimeClient, discovery, env);

                await ctrl.StartupAsync();
                Assert(ctrl.CurrentScreen == AppScreenState.Chat && ctrl.Status == ConnectionStatus.Online, "Scenario 7: conecta diretamente ao assistente padrao online");

                var reply = await ctrl.SendChatMessageAsync("Oi!");
                Assert(reply.Contains("Qual nome") && !reply.Contains("THOUGHT_SECRET"), "Scenario 8: troca mensagem de onboarding via ACP sem vazar thought chunks");

                await ctrl.RestartSessionAsync();
                Assert(ctrl.CurrentScreen == AppScreenState.Chat && ctrl.Status == ConnectionStatus.Online, "Scenario 10: reinicia sessao mantendo conexao ativa");
                await ctrl.ShutdownAsync();

                server.IsOnline = false;
                var remotePrefs = new PreferencesStore(tmpPrefs);
                remotePrefs.Save(new AppPreferences
                {
                    DefaultBaseUrl = server.BaseUrl,
                    DefaultDisplayName = "aukai (Rede privada)",
                    DefaultOrigin = RuntimeOrigin.PrivateNetwork.ToString()
                });
                var runner = new FakeProcessRunner();
                var envCheck = new LocalEnvironmentManager(runner, runtimeClient, port: server.Port);
                var ctrlOffline = new AppController(remotePrefs, runtimeClient, discovery, envCheck);
                await ctrlOffline.StartupAsync();
                Assert(ctrlOffline.CurrentScreen == AppScreenState.DefaultOffline && ctrlOffline.Status == ConnectionStatus.Offline,
                    "Scenario 9: apresenta tela de fallback quando assistente padrao remoto esta offline");
                Assert(!runner.LaunchedDockerDesktop, "Scenario 9: nao liga Docker local ao falhar assistente remoto");

                await ctrlOffline.ConnectToManualAddressAsync("http://127.0.0.1:59998");
                await ctrlOffline.RetryLastActionAsync();
                Assert(!runner.LaunchedDockerDesktop, "BR-11: Tentar novamente apos erro remoto nao aciona Docker Desktop local");
                await ctrlOffline.ShutdownAsync();
            }
            if (File.Exists(tmpPrefs)) File.Delete(tmpPrefs);
        }

        private static async Task TestScenario11And12ConcurrentInterfacesAndGracefulShutdownAsync()
        {
            var tmpPrefs1 = Path.Combine(Path.GetTempPath(), "aukai-s11a-" + Guid.NewGuid().ToString("N") + ".json");
            var tmpPrefs2 = Path.Combine(Path.GetTempPath(), "aukai-s11b-" + Guid.NewGuid().ToString("N") + ".json");
            using (var runtimeClient = new RuntimeClient())
            using (var server = new InMemoryMockRuntimeServer { Authenticated = true, NextReply = "Resposta OK" })
            {
                var ep = new AssistantEndpoint
                {
                    BaseUrl = server.BaseUrl,
                    DisplayName = "aukai (Rede privada)",
                    Origin = RuntimeOrigin.PrivateNetwork
                };
                var discovery = new DiscoveryService(runtimeClient, new[] { new DiscoveryCandidate(server.BaseUrl, "aukai", RuntimeOrigin.PrivateNetwork) });
                var env = new LocalEnvironmentManager(new FakeProcessRunner(), runtimeClient, port: server.Port);

                var c1 = new AppController(new PreferencesStore(tmpPrefs1), runtimeClient, discovery, env);
                var c2 = new AppController(new PreferencesStore(tmpPrefs2), runtimeClient, discovery, env);

                await c1.ConnectToEndpointAsync(ep);
                await c2.ConnectToEndpointAsync(ep);
                Assert(server.PeakSessions == 2 && server.ActiveSessions == 2, "Scenario 11: duas interfaces conectadas simultaneamente ao mesmo assistente");

                await c1.ShutdownAsync();
                await Task.Delay(150);
                Assert(server.ActiveSessions == 1, "Scenario 11 & 12: encerramento de uma interface libera sua sessao sem derrubar a outra");

                var r2 = await c2.SendChatMessageAsync("Ainda conectado?");
                Assert(r2 == "Resposta OK", "Scenario 11: segunda interface continua operando normalmente");

                await c2.ShutdownAsync();
                await Task.Delay(150);
                Assert(server.ActiveSessions == 0, "Scenario 12: encerramento limpo finaliza todas as sessoes sem orfaos");
            }
            if (File.Exists(tmpPrefs1)) File.Delete(tmpPrefs1);
            if (File.Exists(tmpPrefs2)) File.Delete(tmpPrefs2);
        }

        private static async Task TestDesktopOnboardingScenariosAsync()
        {
            var tmpPrefs = Path.Combine(Path.GetTempPath(), "aukai-onb-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                // Desktop Onboarding Scenario 1: Local container already running -> offers explicit connect WITHOUT auto-connecting
                using (var runtimeClient = new RuntimeClient())
                using (var localSrv = new InMemoryMockRuntimeServer { Authenticated = true })
                {
                    var runner = new FakeProcessRunner();
                    var localEnv = new LocalEnvironmentManager(runner, runtimeClient, port: localSrv.Port);
                    var desktopEnv = new DesktopEnvironmentService(runner);
                    var discovery = new DiscoveryService(runtimeClient, Array.Empty<DiscoveryCandidate>());
                    var ctrl = new AppController(new PreferencesStore(tmpPrefs), runtimeClient, discovery, localEnv, null, desktopEnv);

                    await ctrl.StartOnboardingAsync();
                    Assert(ctrl.CurrentScreen == AppScreenState.Onboarding && ctrl.LocalOnboardingEndpoint != null && ctrl.Status == ConnectionStatus.Disconnected,
                        "Desktop Onboarding Scenario 1: identifica container local sem conectar automaticamente");

                    await ctrl.ConnectToLocalOnboardingAsync();
                    Assert(ctrl.CurrentScreen == AppScreenState.Chat && ctrl.Status == ConnectionStatus.Online,
                        "Desktop Onboarding Scenario 1: conecta ao ambiente local apenas apos clique explicito");
                    await ctrl.ShutdownAsync();
                }

                if (File.Exists(tmpPrefs)) File.Delete(tmpPrefs);

                // Desktop Onboarding Scenario 2 & 3 & 4 & 5: No local container -> New Environment Setup -> Manual step-by-step
                using (var runtimeClient = new RuntimeClient())
                {
                    var runner = new FakeProcessRunner
                    {
                        WslReady = false,
                        DockerExeExists = false,
                        DockerInfoFailsRemaining = 10,
                        WingetAvailable = true
                    };
                    var localEnv = new LocalEnvironmentManager(runner, runtimeClient, port: 59992);
                    var desktopEnv = new DesktopEnvironmentService(runner);
                    var discovery = new DiscoveryService(runtimeClient, Array.Empty<DiscoveryCandidate>());
                    var ctrl = new AppController(new PreferencesStore(tmpPrefs), runtimeClient, discovery, localEnv, null, desktopEnv);

                    await ctrl.StartOnboardingAsync();
                    Assert(ctrl.CurrentScreen == AppScreenState.Onboarding && ctrl.LocalOnboardingEndpoint == null && runner.InvokedCommands.Count == 0,
                        "Desktop Onboarding Scenario 2: sem container local exibe onboarding sem disparar instalacoes");

                    await ctrl.OpenNewEnvironmentSetupAsync();
                    Assert(ctrl.CurrentScreen == AppScreenState.NewEnvironmentSetup
                        && ctrl.EnvironmentReport != null
                        && ctrl.EnvironmentReport.WslStatus == RuntimeCheckStatus.Missing
                        && ctrl.EnvironmentReport.DockerStatus == RuntimeCheckStatus.Missing
                        && ctrl.EnvironmentReport.WingetAvailable
                        && ctrl.EnvironmentReport.WingetDetail.Contains("v1.10.340")
                        && ctrl.EnvironmentReport.HasExecutablePendingSteps
                        && !ctrl.EnvironmentReport.IsReadyToAdvance,
                        "Desktop Onboarding Scenario 3: diagnostica WSL/Docker ausentes e preserva versao winget com CRLF");

                    // Scenario 4: Clicking only WSL runs ONLY WSL (never auto-triggers Docker and never tells user to reboot mid-flow)
                    runner.InvokedCommands.Clear();
                    await ctrl.RunWslInstallAsync();
                    Assert(runner.InvokedCommands.Exists(c => c.StartsWith("wsl --install"))
                        && !runner.InvokedCommands.Exists(c => c.StartsWith("winget install")),
                        "Desktop Onboarding Scenario 4: executar WSL roda apenas WSL sem disparar Docker automaticamente");
                    Assert(!string.IsNullOrEmpty(ctrl.SetupStatusMessage) && !ctrl.SetupStatusMessage.Contains("reinicie"),
                        "Desktop Onboarding Scenario 4: conclusao do WSL nao exige reinicializacao no meio do fluxo");

                    // Scenario 5a: Official Docker website
                    ctrl.OpenDockerOfficialSite();
                    Assert(runner.LaunchedTargets.Contains(DesktopEnvironmentService.DockerOfficialDownloadUrl),
                        "Desktop Onboarding Scenario 5: botao do site oficial abre pagina oficial do Docker");

                    // Scenario 5b & 8: Install Docker via winget -> becomes ready -> preserves state on Voltar -> RebootComputer
                    runner.InvokedCommands.Clear();
                    await ctrl.RunDockerWingetInstallAsync();
                    Assert(runner.InvokedCommands.Exists(c => c.Contains("Docker.DockerDesktop")),
                        "Desktop Onboarding Scenario 5: instalar via winget aciona Docker.DockerDesktop");
                    Assert(ctrl.IsSetupCompleteAwaitingReboot && ctrl.EnvironmentReport.IsReadyToAdvance,
                        "Desktop Onboarding Scenario 8: reconhece ambiente pronto e trava aguardando reinicio");

                    // Navigate back to Onboarding and return -> state must be preserved without re-running check commands
                    runner.InvokedCommands.Clear();
                    await ctrl.StartOnboardingAsync();
                    Assert(ctrl.CurrentScreen == AppScreenState.Onboarding && ctrl.IsSetupCompleteAwaitingReboot,
                        "Desktop Onboarding Scenario 8: Voltar para onboarding preserva estado concluido");

                    await ctrl.OpenNewEnvironmentSetupAsync();
                    Assert(ctrl.CurrentScreen == AppScreenState.NewEnvironmentSetup
                        && ctrl.IsSetupCompleteAwaitingReboot
                        && runner.InvokedCommands.Count == 0,
                        "Desktop Onboarding Scenario 8: retornar a tela de configuracao mantem estado sem reverificar");

                    await ctrl.RefreshEnvironmentCheckAsync();
                    Assert(runner.InvokedCommands.Count == 0,
                        "Desktop Onboarding Scenario 8: RefreshEnvironmentCheckAsync e no-op quando ja esta pronto aguardando reinicio");

                    await ctrl.RebootComputerAsync();
                    Assert(runner.InvokedCommands.Exists(c => c == "shutdown /r /t 0"),
                        "Desktop Onboarding Scenario 8: acao explicita de reiniciar executa shutdown /r /t 0");
                }

                // Desktop Onboarding Scenario 8b: Manual external Docker install + RefreshEnvironmentCheckAsync -> ready
                using (var runtimeClient = new RuntimeClient())
                {
                    var runner = new FakeProcessRunner
                    {
                        WslReady = true,
                        DockerExeExists = false,
                        DockerInfoFailsRemaining = 10,
                        WingetAvailable = true
                    };
                    var localEnv = new LocalEnvironmentManager(runner, runtimeClient, port: 59996);
                    var desktopEnv = new DesktopEnvironmentService(runner);
                    var discovery = new DiscoveryService(runtimeClient, Array.Empty<DiscoveryCandidate>());
                    var ctrl = new AppController(new PreferencesStore(tmpPrefs), runtimeClient, discovery, localEnv, null, desktopEnv);

                    await ctrl.OpenNewEnvironmentSetupAsync();
                    Assert(!ctrl.IsSetupCompleteAwaitingReboot && !ctrl.EnvironmentReport.IsDockerInstalled,
                        "Desktop Onboarding Scenario 8b: Docker pendente antes de instalacao manual");

                    // Simulate user installing Docker Desktop via official website then clicking Verificar novamente
                    runner.DockerExeExists = true;
                    await ctrl.RefreshEnvironmentCheckAsync();
                    Assert(ctrl.IsSetupCompleteAwaitingReboot && ctrl.EnvironmentReport.IsReadyToAdvance,
                        "Desktop Onboarding Scenario 8b: Verificar novamente detecta instalacao manual e habilita reinicio");
                }

                // Desktop Onboarding Scenario 8c: Machine ALREADY has WSL + Docker ready -> NEVER asks for reboot, creates new assistant directly
                using (var runtimeClient = new RuntimeClient())
                using (var localSrv = new InMemoryMockRuntimeServer { IsOnline = false, Authenticated = true })
                {
                    var readyRunner = new FakeProcessRunner
                    {
                        WslReady = true,
                        DockerExeExists = true,
                        DockerInfoFailsRemaining = 0,
                        WingetAvailable = true,
                        OnComposeUpSuccess = () => localSrv.IsOnline = true
                    };
                    var localEnv = new LocalEnvironmentManager(readyRunner, runtimeClient, runtimeDir: "C:\\fake\\aukai-runtime", port: localSrv.Port);
                    var desktopEnv = new DesktopEnvironmentService(readyRunner);
                    var discovery = new DiscoveryService(runtimeClient, Array.Empty<DiscoveryCandidate>());
                    var ctrl = new AppController(new PreferencesStore(tmpPrefs), runtimeClient, discovery, localEnv, null, desktopEnv);

                    await ctrl.OpenNewEnvironmentSetupAsync();
                    Assert(!ctrl.IsSetupCompleteAwaitingReboot && ctrl.EnvironmentReport.IsReadyToAdvance,
                        "Desktop Onboarding Scenario 8c: maquina ja com WSL e Docker prontos nao exige reinicio");

                    await ctrl.CreateLocalAssistantFromSetupAsync();
                    Assert(ctrl.CurrentScreen == AppScreenState.Chat && ctrl.Status == ConnectionStatus.Online,
                        "Desktop Onboarding Scenario 8c: Criar novo assistente prepara container local e conecta");
                    await ctrl.ShutdownAsync();
                }

                // Desktop Onboarding Scenario 6 & 7b: Partial failure in RunAll (WSL succeeds, Docker fails) still refreshes WSL to Ready AND preserves error
                using (var runtimeClient = new RuntimeClient())
                {
                    var partialRunner = new FakeProcessRunner
                    {
                        WslReady = false,
                        DockerExeExists = false,
                        DockerInfoFailsRemaining = 10,
                        WingetAvailable = true,
                        DockerWingetInstallShouldFail = true
                    };
                    var localEnv = new LocalEnvironmentManager(partialRunner, runtimeClient, port: 59997);
                    var desktopEnv = new DesktopEnvironmentService(partialRunner);
                    var discovery = new DiscoveryService(runtimeClient, Array.Empty<DiscoveryCandidate>());
                    var ctrl = new AppController(new PreferencesStore(tmpPrefs), runtimeClient, discovery, localEnv, null, desktopEnv);

                    await ctrl.OpenNewEnvironmentSetupAsync();
                    await ctrl.RunAllSetupConfirmedAsync();
                    Assert(ctrl.EnvironmentReport.IsWslReady && !ctrl.EnvironmentReport.IsDockerInstalled,
                        "Desktop Onboarding Scenario 6: falha parcial no Executar tudo atualiza WSL para Pronto no relatorio");
                    Assert(!string.IsNullOrEmpty(ctrl.SetupErrorMessage) && ctrl.SetupErrorMessage.Contains("1603"),
                        "Desktop Onboarding Scenario 7: falha parcial no Executar tudo preserva erro do Docker apos refresh");
                }

                // Desktop Onboarding Scenario 6: RunAll runs strictly WSL -> Docker in order and stops on WSL failure
                using (var runtimeClient = new RuntimeClient())
                {
                    var runner = new FakeProcessRunner
                    {
                        WslReady = false,
                        DockerExeExists = false,
                        DockerInfoFailsRemaining = 10,
                        WingetAvailable = true
                    };
                    var localEnv = new LocalEnvironmentManager(runner, runtimeClient, port: 59993);
                    var desktopEnv = new DesktopEnvironmentService(runner);
                    var discovery = new DiscoveryService(runtimeClient, Array.Empty<DiscoveryCandidate>());
                    var ctrl = new AppController(new PreferencesStore(tmpPrefs), runtimeClient, discovery, localEnv, null, desktopEnv);

                    await ctrl.OpenNewEnvironmentSetupAsync();
                    runner.InvokedCommands.Clear();
                    await ctrl.RunAllSetupConfirmedAsync();
                    int wslIdx = runner.InvokedCommands.FindIndex(c => c.StartsWith("wsl --install"));
                    int dockerIdx = runner.InvokedCommands.FindIndex(c => c.StartsWith("winget install"));
                    Assert(wslIdx >= 0 && dockerIdx > wslIdx && ctrl.IsSetupCompleteAwaitingReboot,
                        "Desktop Onboarding Scenario 6: Executar tudo roda WSL antes de Docker Desktop na ordem correta");
                }

                // Desktop Onboarding Scenario 6b & 7: WSL failure stops RunAll, error message is preserved after refresh, and winget unavailable handled cleanly
                using (var runtimeClient = new RuntimeClient())
                {
                    var failRunner = new FakeProcessRunner
                    {
                        WslReady = false,
                        WslInstallShouldFail = true,
                        DockerExeExists = false,
                        DockerInfoFailsRemaining = 10,
                        WingetAvailable = false
                    };
                    var localEnv = new LocalEnvironmentManager(failRunner, runtimeClient, port: 59994);
                    var desktopEnv = new DesktopEnvironmentService(failRunner);
                    var discovery = new DiscoveryService(runtimeClient, Array.Empty<DiscoveryCandidate>());
                    var ctrl = new AppController(new PreferencesStore(tmpPrefs), runtimeClient, discovery, localEnv, null, desktopEnv);

                    await ctrl.OpenNewEnvironmentSetupAsync();
                    failRunner.InvokedCommands.Clear();
                    await ctrl.RunAllSetupConfirmedAsync();
                    Assert(!failRunner.InvokedCommands.Exists(c => c.StartsWith("winget install")),
                        "Desktop Onboarding Scenario 6: falha no WSL interrompe Executar tudo sem tentar Docker");
                    Assert(!string.IsNullOrEmpty(ctrl.SetupErrorMessage) && ctrl.SetupErrorMessage.Contains("Access denied"),
                        "Desktop Onboarding Scenario 7: erro da etapa e preservado apos refresh automatico do ambiente");

                    await ctrl.RunDockerWingetInstallAsync();
                    Assert(!string.IsNullOrEmpty(ctrl.SetupErrorMessage) && ctrl.SetupErrorMessage.Contains("winget"),
                        "Desktop Onboarding Scenario 7: winget indisponivel informa erro claro mantendo site oficial disponivel");
                }

                // Desktop Onboarding Scenario 6c: Cancellation during install stops cleanly
                using (var runtimeClient = new RuntimeClient())
                {
                    var slowRunner = new FakeProcessRunner
                    {
                        WslReady = false,
                        WslInstallDelayMs = 2000,
                        DockerExeExists = false,
                        DockerInfoFailsRemaining = 10,
                        WingetAvailable = true
                    };
                    var localEnv = new LocalEnvironmentManager(slowRunner, runtimeClient, port: 59995);
                    var desktopEnv = new DesktopEnvironmentService(slowRunner);
                    var discovery = new DiscoveryService(runtimeClient, Array.Empty<DiscoveryCandidate>());
                    var ctrl = new AppController(new PreferencesStore(tmpPrefs), runtimeClient, discovery, localEnv, null, desktopEnv);

                    await ctrl.OpenNewEnvironmentSetupAsync();
                    var installTask = ctrl.RunWslInstallAsync();
                    await Task.Delay(80);
                    ctrl.CancelPendingSetupOperation();
                    await installTask;
                    Assert(!string.IsNullOrEmpty(ctrl.SetupErrorMessage) && ctrl.SetupErrorMessage.Contains("cancelada"),
                        "Desktop Onboarding Scenario 7: cancelamento durante instalacao do WSL encerra limpo com feedback");
                }
            }
            finally
            {
                if (File.Exists(tmpPrefs)) File.Delete(tmpPrefs);
            }
        }

        private static async Task TestContinuousAssistantSessionScenariosAsync()
        {
            var tmpPrefs = Path.Combine(Path.GetTempPath(), "aukai-cont-" + Guid.NewGuid().ToString("N") + ".json");
            var tmpPrefsOtherClient = Path.Combine(Path.GetTempPath(), "aukai-cont-b-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                // Scenario 1, 2, 3, 4 & 8: First run -> onboarding saves prefs -> reopen skips onboarding,
                // resumes latest session with 25 real msgs + internal tool/thought noise, loads 10 -> 20 -> 25 on scroll,
                // and second client loads the same latest conversation.
                using (var runtimeClient = new RuntimeClient())
                using (var server = new InMemoryMockRuntimeServer { Authenticated = true })
                {
                    var olderSession = new MockStoredSession
                    {
                        SessionId = "sess-older",
                        UpdatedAt = DateTimeOffset.UtcNow.AddHours(-2)
                    };
                    olderSession.Events.Add(new MockReplayEvent { Kind = "user_message_chunk", Text = "Mensagem antiga" });
                    olderSession.Events.Add(new MockReplayEvent { Kind = "agent_message_chunk", Text = "Resposta antiga", MessageId = "old-1" });

                    var latestSession = new MockStoredSession
                    {
                        SessionId = "sess-latest",
                        UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-1)
                    };
                    // 25 real messages (13 user + 12 assistant) interspersed with tool_call, tool_call_update,
                    // agent_thought_chunk noise, AND multi-chunk message streaming (with and without messageId)
                    for (int i = 1; i <= 25; i++)
                    {
                        latestSession.Events.Add(new MockReplayEvent { Kind = "tool_call", Text = "read_file soul.md #" + i });
                        latestSession.Events.Add(new MockReplayEvent { Kind = "tool_call_update", Text = "completed soul.md #" + i });
                        latestSession.Events.Add(new MockReplayEvent { Kind = "agent_thought_chunk", Text = "[SECRET_THOUGHT_" + i + "]" });
                        if (i == 25)
                        {
                            // Multi-chunk user message with same messageId -> must aggregate into a single "Msg-25"
                            latestSession.Events.Add(new MockReplayEvent { Kind = "user_message_chunk", Text = "Msg-", MessageId = "u-25" });
                            latestSession.Events.Add(new MockReplayEvent { Kind = "user_message_chunk", Text = "25", MessageId = "u-25" });
                        }
                        else if (i == 24)
                        {
                            // Multi-chunk assistant message WITHOUT messageId -> must aggregate into a single "Msg-24"
                            latestSession.Events.Add(new MockReplayEvent { Kind = "agent_message_chunk", Text = "Msg-" });
                            latestSession.Events.Add(new MockReplayEvent { Kind = "agent_message_chunk", Text = "24" });
                        }
                        else if (i == 22)
                        {
                            // Multi-chunk assistant message WITH matching messageId -> must aggregate into a single "Msg-22"
                            latestSession.Events.Add(new MockReplayEvent { Kind = "agent_message_chunk", Text = "Msg-", MessageId = "m-22" });
                            latestSession.Events.Add(new MockReplayEvent { Kind = "agent_message_chunk", Text = "22", MessageId = "m-22" });
                        }
                        else if (i % 2 == 1)
                        {
                            latestSession.Events.Add(new MockReplayEvent { Kind = "user_message_chunk", Text = "Msg-" + i });
                        }
                        else
                        {
                            latestSession.Events.Add(new MockReplayEvent { Kind = "agent_message_chunk", Text = "Msg-" + i, MessageId = "m-" + i });
                        }
                    }

                    // Put older first to ensure client sorts by updatedAt (not blindly taking index 0)
                    server.StoredSessions.Add(olderSession);
                    server.StoredSessions.Add(latestSession);

                    var runner = new FakeProcessRunner();
                    var localEnv = new LocalEnvironmentManager(runner, runtimeClient, port: server.Port);
                    var desktopEnv = new DesktopEnvironmentService(runner);
                    var discovery = new DiscoveryService(runtimeClient, Array.Empty<DiscoveryCandidate>());

                    // Scenario 1: First run without saved prefs -> stays in Onboarding without auto-connecting
                    var firstCtrl = new AppController(new PreferencesStore(tmpPrefs), runtimeClient, discovery, localEnv, null, desktopEnv);
                    await firstCtrl.StartOnboardingAsync();
                    Assert(firstCtrl.CurrentScreen == AppScreenState.Onboarding && firstCtrl.LocalOnboardingEndpoint != null && firstCtrl.Status == ConnectionStatus.Disconnected,
                        "Continuous Session Scenario 1: primeira abertura sem prefs permanece no onboarding sem conectar");

                    await firstCtrl.ConnectToLocalOnboardingAsync();
                    Assert(firstCtrl.CurrentScreen == AppScreenState.Chat && File.Exists(tmpPrefs),
                        "Continuous Session Scenario 1: conexao explicita salva preferencia de conexao");
                    await firstCtrl.ShutdownAsync();

                    // Scenario 2 & 8: Reopen with saved prefs -> skips onboarding, loads latest session, only 10 real messages visible, 0 live deltas during replay
                    int replayLiveDeltas = 0;
                    var reopenedCtrl = new AppController(new PreferencesStore(tmpPrefs), runtimeClient, discovery, localEnv, null, desktopEnv);
                    reopenedCtrl.AssistantChunkReceived += _ => Interlocked.Increment(ref replayLiveDeltas);
                    await reopenedCtrl.StartOnboardingAsync();
                    Assert(reopenedCtrl.CurrentScreen == AppScreenState.Chat && reopenedCtrl.Status == ConnectionStatus.Online,
                        "Continuous Session Scenario 2: reabertura com preferencia salva pula onboarding e abre direto no chat");
                    Assert(replayLiveDeltas == 0,
                        "Continuous Session Scenario 8: replay de session/load nao dispara AssistantChunkReceived ao vivo");
                    Assert(reopenedCtrl.TotalHistoryCount == 25 && reopenedCtrl.Messages.Count == 10 && reopenedCtrl.HasMoreHistory,
                        "Continuous Session Scenario 2 & 8: carrega 25 mensagens reais agregadas filtrando tool/thought e exibe apenas as 10 ultimas");
                    Assert(reopenedCtrl.Messages[0].Content == "Msg-16"
                        && reopenedCtrl.Messages[6].Content == "Msg-22"
                        && reopenedCtrl.Messages[8].Content == "Msg-24"
                        && reopenedCtrl.Messages[9].Content == "Msg-25",
                        "Continuous Session Scenario 2: janela inicial mostra Msg-16 ate Msg-25 com chunks multi-parte agregados");
                    Assert(!reopenedCtrl.Messages.Exists(m => m.Content.Contains("SECRET_THOUGHT") || m.Content.Contains("read_file") || m.Content.Contains("completed soul.md")),
                        "Continuous Session Scenario 8: eventos internos (tool_call, tool_call_update, thought) nunca aparecem");

                    // Send a new message while HasMoreHistory == true, then paginate older messages -> chronological order with zero duplicates
                    server.NextReply = "Resposta-27";
                    await reopenedCtrl.SendChatMessageAsync("Msg-26");
                    Assert(reopenedCtrl.TotalHistoryCount == 27 && reopenedCtrl.Messages.Count == 12 && reopenedCtrl.Messages[11].Content == "Resposta-27",
                        "Continuous Session Scenario 3: enviar nova mensagem com historico paginado mantem contagem sincronizada");

                    // Scenario 3: Pagination on scroll up (12 -> 22 -> 27 -> no-op)
                    var page1 = reopenedCtrl.LoadOlderMessages();
                    Assert(page1.Count == 10 && reopenedCtrl.Messages.Count == 22 && reopenedCtrl.Messages[0].Content == "Msg-6" && reopenedCtrl.Messages[21].Content == "Resposta-27" && reopenedCtrl.HasMoreHistory,
                        "Continuous Session Scenario 3: primeiro scroll carrega mais 10 mensagens (total 22, iniciando em Msg-6)");

                    var page2 = reopenedCtrl.LoadOlderMessages();
                    Assert(page2.Count == 5 && reopenedCtrl.Messages.Count == 27 && reopenedCtrl.Messages[0].Content == "Msg-1" && !reopenedCtrl.HasMoreHistory,
                        "Continuous Session Scenario 3: segundo scroll carrega as 5 restantes (total 27, inicio da conversa)");

                    var page3 = reopenedCtrl.LoadOlderMessages();
                    Assert(page3.Count == 0 && reopenedCtrl.Messages.Count == 27,
                        "Continuous Session Scenario 3: scroll adicional apos inicio nao carrega duplicatas");

                    // forceOnboarding: true must stay in Onboarding even with saved prefs
                    await reopenedCtrl.StartOnboardingAsync(forceOnboarding: true);
                    Assert(reopenedCtrl.CurrentScreen == AppScreenState.Onboarding,
                        "Continuous Session BR-01: forceOnboarding=true abre Onboarding mesmo com preferencia salva");

                    await reopenedCtrl.ShutdownAsync();

                    // Scenario 4: Second distinct client connects to same assistant -> loads same latest conversation (now 27 msgs)
                    var otherPrefs = new PreferencesStore(tmpPrefsOtherClient);
                    otherPrefs.Save(new AppPreferences
                    {
                        DefaultBaseUrl = server.BaseUrl,
                        DefaultDisplayName = "Aukai (Outro cliente)",
                        DefaultOrigin = RuntimeOrigin.Local.ToString()
                    });
                    var secondClient = new AppController(otherPrefs, runtimeClient, discovery, localEnv, null, desktopEnv);
                    await secondClient.StartOnboardingAsync();
                    Assert(secondClient.CurrentScreen == AppScreenState.Chat
                        && secondClient.Messages.Count == 10
                        && secondClient.Messages[9].Content == "Resposta-27",
                        "Continuous Session Scenario 4: outro cliente carrega automaticamente a mesma conversa mais recente");

                    // Scenario 6 & MAJOR-01 regression: RestartSession -> send message -> RetryLastActionAsync resumes (does NOT wipe!)
                    server.NextReply = "Nova conversa iniciada!";
                    await secondClient.RestartSessionAsync();
                    Assert(secondClient.CurrentScreen == AppScreenState.Chat && secondClient.Messages.Count == 0,
                        "Continuous Session Scenario 6: Reiniciar sessao inicia nova conversa limpa");
                    await secondClient.SendChatMessageAsync("Ola na nova sessao");

                    await secondClient.RetryLastActionAsync();
                    Assert(secondClient.CurrentScreen == AppScreenState.Chat
                        && secondClient.Messages.Count == 2
                        && secondClient.Messages[0].Content == "Ola na nova sessao"
                        && secondClient.Messages[1].Content == "Nova conversa iniciada!",
                        "Continuous Session MAJOR-01: Tentar novamente apos Reiniciar sessao retoma a conversa sem apaga-la");
                    await secondClient.ShutdownAsync();

                    var afterRestartCtrl = new AppController(new PreferencesStore(tmpPrefs), runtimeClient, discovery, localEnv, null, desktopEnv);
                    await afterRestartCtrl.StartOnboardingAsync();
                    Assert(afterRestartCtrl.CurrentScreen == AppScreenState.Chat
                        && afterRestartCtrl.Messages.Count == 2
                        && afterRestartCtrl.Messages[0].Content == "Ola na nova sessao"
                        && afterRestartCtrl.Messages[1].Content == "Nova conversa iniciada!",
                        "Continuous Session Scenario 6: reabertura apos Reiniciar sessao carrega a nova sessao como mais recente");
                    await afterRestartCtrl.ShutdownAsync();

                    // BR-02: Saved assistant online but unauthenticated -> LoginRequired -> login -> resumes latest session
                    server.Authenticated = false;
                    var unauthCtrl = new AppController(new PreferencesStore(tmpPrefs), runtimeClient, discovery, localEnv, null, desktopEnv);
                    await unauthCtrl.StartOnboardingAsync();
                    Assert(unauthCtrl.CurrentScreen == AppScreenState.LoginRequired && unauthCtrl.Status == ConnectionStatus.LoginRequired,
                        "Continuous Session BR-02: assistente salvo sem autenticacao direciona ao login oficial");
                    var loginRes = await unauthCtrl.SubmitLoginCodeAsync("CODE-OK-777");
                    Assert(loginRes.Authenticated && unauthCtrl.CurrentScreen == AppScreenState.Chat && unauthCtrl.Messages.Count == 2,
                        "Continuous Session BR-02: apos login oficial retoma automaticamente a ultima conversa");
                    await unauthCtrl.ShutdownAsync();

                    // Resilience: session/load error falls back cleanly to session/new without crashing
                    server.FailSessionLoad = true;
                    var fallbackCtrl = new AppController(new PreferencesStore(tmpPrefs), runtimeClient, discovery, localEnv, null, desktopEnv);
                    await fallbackCtrl.StartOnboardingAsync();
                    Assert(fallbackCtrl.CurrentScreen == AppScreenState.Chat && fallbackCtrl.Status == ConnectionStatus.Online,
                        "Continuous Session Resilience: falha em session/load faz fallback limpo para session/new");
                    await fallbackCtrl.ShutdownAsync();
                    server.FailSessionLoad = false;

                    // Scenario 7: Saved assistant offline on reopen -> DefaultOffline with retry
                    server.IsOnline = false;
                    var offlineCtrl = new AppController(new PreferencesStore(tmpPrefs), runtimeClient, discovery, localEnv, null, desktopEnv);
                    await offlineCtrl.StartOnboardingAsync();
                    Assert(offlineCtrl.CurrentScreen == AppScreenState.DefaultOffline && offlineCtrl.Status == ConnectionStatus.Offline,
                        "Continuous Session Scenario 7: assistente salvo offline informa indisponibilidade sem travar");

                    server.IsOnline = true;
                    await offlineCtrl.RetryLastActionAsync();
                    Assert(offlineCtrl.CurrentScreen == AppScreenState.Chat && offlineCtrl.Status == ConnectionStatus.Online,
                        "Continuous Session Scenario 7: Tentar novamente reconecta assim que assistente volta online");
                    await offlineCtrl.ShutdownAsync();
                }

                // Scenario 5: First conversation ever (server has 0 prior sessions -> creates session/new cleanly)
                using (var runtimeClient = new RuntimeClient())
                using (var emptyServer = new InMemoryMockRuntimeServer { Authenticated = true })
                {
                    var freshPrefsPath = Path.Combine(Path.GetTempPath(), "aukai-cont-empty-" + Guid.NewGuid().ToString("N") + ".json");
                    try
                    {
                        var runner = new FakeProcessRunner();
                        var localEnv = new LocalEnvironmentManager(runner, runtimeClient, port: emptyServer.Port);
                        var desktopEnv = new DesktopEnvironmentService(runner);
                        var discovery = new DiscoveryService(runtimeClient, Array.Empty<DiscoveryCandidate>());
                        var prefs = new PreferencesStore(freshPrefsPath);
                        prefs.Save(new AppPreferences
                        {
                            DefaultBaseUrl = emptyServer.BaseUrl,
                            DefaultDisplayName = "Aukai (Novo)",
                            DefaultOrigin = RuntimeOrigin.Local.ToString()
                        });

                        var ctrl = new AppController(prefs, runtimeClient, discovery, localEnv, null, desktopEnv);
                        await ctrl.StartOnboardingAsync();
                        Assert(ctrl.CurrentScreen == AppScreenState.Chat
                            && ctrl.Status == ConnectionStatus.Online
                            && ctrl.Messages.Count == 0
                            && !ctrl.HasMoreHistory,
                            "Continuous Session Scenario 5: primeiro uso sem sessoes anteriores inicia primeira conversa normalmente");
                        await ctrl.ShutdownAsync();
                    }
                    finally
                    {
                        if (File.Exists(freshPrefsPath)) File.Delete(freshPrefsPath);
                    }
                }
            }
            finally
            {
                if (File.Exists(tmpPrefs)) File.Delete(tmpPrefs);
                if (File.Exists(tmpPrefsOtherClient)) File.Delete(tmpPrefsOtherClient);
            }
        }

        private static void TestChatTextRenderingScenarios()
        {
            // Scenario 1: Headings H1-H6, bold, italic, bold+italic, strikethrough, inline code, snake_case, ordered/nested lists, checklists, blockquotes, dividers
            var md1 = string.Join("\n", new[]
            {
                "# H1",
                "###### H6",
                "Texto **negrito**, *italico*, ***ambos***, ~~tachado~~, `code` e snake_case_ok.",
                "- Item raiz",
                "  - Subitem aninhado",
                "1. Primeiro",
                "2. Segundo",
                "- [ ] Pendente",
                "- [x] Concluido",
                "> Primeira linha citada",
                "> Segunda linha com **destaque**",
                "---"
            });
            var b1 = MarkdownParser.ParseBlocks(md1);
            Assert(b1.Exists(b => b.Kind == MarkdownBlockKind.Heading && b.Level == 1)
                && b1.Exists(b => b.Kind == MarkdownBlockKind.Heading && b.Level == 6),
                "Chat Text Scenario 1: reconhece hierarquia de titulos H1 ate H6");

            var para = b1.Find(b => b.Kind == MarkdownBlockKind.Paragraph);
            Assert(para != null
                && para.Inlines.Exists(s => s.Kind == MarkdownInlineKind.Bold && s.Text == "negrito")
                && para.Inlines.Exists(s => s.Kind == MarkdownInlineKind.Italic && s.Text == "italico")
                && para.Inlines.Exists(s => s.Kind == MarkdownInlineKind.BoldItalic && s.Text == "ambos")
                && para.Inlines.Exists(s => s.Kind == MarkdownInlineKind.Strikethrough && s.Text == "tachado")
                && para.Inlines.Exists(s => s.Kind == MarkdownInlineKind.Code && s.Text == "code")
                && para.Inlines.Exists(s => s.Kind == MarkdownInlineKind.Plain && s.Text.Contains("snake_case_ok")),
                "Chat Text Scenario 1: parseia enfases inline preservando snake_case");

            Assert(b1.Exists(b => b.Kind == MarkdownBlockKind.BulletItem && b.IndentLevel == 0)
                && b1.Exists(b => b.Kind == MarkdownBlockKind.BulletItem && b.IndentLevel == 1),
                "Chat Text Scenario 1: preserva recuo em listas aninhadas");

            var numItems = b1.FindAll(b => b.Kind == MarkdownBlockKind.NumberedItem);
            Assert(numItems.Count == 2 && numItems[0].NumberLabel == "1." && numItems[1].NumberLabel == "2.",
                "Chat Text Scenario 1: preserva numeracao real em listas ordenadas");

            var checks = b1.FindAll(b => b.Kind == MarkdownBlockKind.ChecklistItem);
            Assert(checks.Count == 2 && !checks[0].IsChecked && checks[1].IsChecked,
                "Chat Text Scenario 1: reconhece checklists marcados e desmarcados");

            var quote = b1.Find(b => b.Kind == MarkdownBlockKind.Blockquote);
            Assert(quote != null && quote.RawText.Contains("Primeira linha") && quote.Inlines.Exists(s => s.Kind == MarkdownInlineKind.Bold && s.Text == "destaque"),
                "Chat Text Scenario 1: agrupa citacoes em bloco com formatacao inline");
            Assert(b1.Exists(b => b.Kind == MarkdownBlockKind.HorizontalRule),
                "Chat Text Scenario 1: reconhece linha divisoria horizontal");

            // Scenario 2: Structured Markdown table with alignments, inline formatting, and malformed fallback
            var mdTable = string.Join("\n", new[]
            {
                "| Nome | Tipo | Link |",
                "| :--- | :---: | ---: |",
                "| **Aukai** | `core` | [Docs](https://example.com) |",
                "| [soul.md](file:///home/aukai/assistant/soul.md) | `md` | ok |"
            });
            var tbBlocks = MarkdownParser.ParseBlocks(mdTable);
            Assert(tbBlocks.Count == 1 && tbBlocks[0].Kind == MarkdownBlockKind.Table
                && tbBlocks[0].TableHeaders.Count == 3
                && tbBlocks[0].TableRows.Count == 2
                && tbBlocks[0].TableAlignments[1] == MarkdownTableAlignment.Center
                && tbBlocks[0].TableAlignments[2] == MarkdownTableAlignment.Right,
                "Chat Text Scenario 2: parseia tabela estruturada com cabecalho, linhas e alinhamentos");
            Assert(tbBlocks[0].TableRows[0][0].Exists(s => s.Kind == MarkdownInlineKind.Bold && s.Text == "Aukai")
                && tbBlocks[0].TableRows[0][2].Exists(s => s.Kind == MarkdownInlineKind.WebLink && s.Url == "https://example.com")
                && tbBlocks[0].TableRows[1][0].Exists(s => s.Kind == MarkdownInlineKind.FileReference && s.Text == "soul.md" && s.Url == null),
                "Chat Text Scenario 2: celulas da tabela preservam formatacao inline e classificacao segura de links");

            // Malformed/incomplete table degrades safely as paragraph
            var partialTable = "| Col A | Col B |\n| sem separador | ainda |";
            var ptBlocks = MarkdownParser.ParseBlocks(partialTable);
            Assert(ptBlocks.Count == 1 && ptBlocks[0].Kind == MarkdownBlockKind.Paragraph && ptBlocks[0].RawText.Contains("Col A"),
                "Chat Text Scenario 6: tabela incompleta degrada com seguranca sem travar nem esconder texto");

            // Scenario 3: Code blocks with language, exact indentation, unclosed streaming fallback, and SyntaxHighlighter
            var mdCode = "```python\n# comentario\ndef hello(n):\n    return \"oi \" + str(42)\n```";
            var codeBlocks = MarkdownParser.ParseBlocks(mdCode);
            Assert(codeBlocks.Count == 1
                && codeBlocks[0].Kind == MarkdownBlockKind.CodeBlock
                && codeBlocks[0].Language == "python"
                && codeBlocks[0].RawText.Contains("    return \"oi \" + str(42)"),
                "Chat Text Scenario 3: extrai linguagem e preserva indentacao exata em blocos de codigo");

            var pyTokens = SyntaxHighlighter.Tokenize(codeBlocks[0].RawText, "python");
            var pyJoined = string.Concat(pyTokens.ConvertAll(t => t.Text));
            Assert(pyJoined == codeBlocks[0].RawText
                && pyTokens.Exists(t => t.Kind == SyntaxTokenKind.Comment)
                && pyTokens.Exists(t => t.Kind == SyntaxTokenKind.Keyword && t.Text == "def")
                && pyTokens.Exists(t => t.Kind == SyntaxTokenKind.String && t.Text == "\"oi \"")
                && pyTokens.Exists(t => t.Kind == SyntaxTokenKind.Number && t.Text == "42"),
                "Chat Text Scenario 3: SyntaxHighlighter tokeniza Python com reconstrucao 100% fiel");

            var jsonSample = "{\"ok\": true, \"count\": 10}";
            var jsonTokens = SyntaxHighlighter.Tokenize(jsonSample, "json");
            Assert(string.Concat(jsonTokens.ConvertAll(t => t.Text)) == jsonSample
                && jsonTokens.Exists(t => t.Kind == SyntaxTokenKind.TypeOrIdentifier && t.Text == "\"ok\"")
                && jsonTokens.Exists(t => t.Kind == SyntaxTokenKind.Keyword && t.Text == "true")
                && jsonTokens.Exists(t => t.Kind == SyntaxTokenKind.Number && t.Text == "10"),
                "Chat Text Scenario 3: SyntaxHighlighter tokeniza chaves, booleanos e numeros em JSON");

            var csSample = "public class App { // note\n int x = 7; }";
            var csTokens = SyntaxHighlighter.Tokenize(csSample, "csharp");
            Assert(string.Concat(csTokens.ConvertAll(t => t.Text)) == csSample
                && csTokens.Exists(t => t.Kind == SyntaxTokenKind.Keyword && t.Text == "public")
                && csTokens.Exists(t => t.Kind == SyntaxTokenKind.TypeOrIdentifier && t.Text == "App")
                && csTokens.Exists(t => t.Kind == SyntaxTokenKind.Comment),
                "Chat Text Scenario 3: SyntaxHighlighter tokeniza C# corretamente");

            var unknownTokens = SyntaxHighlighter.Tokenize("raw text 123", "unknownlang");
            Assert(unknownTokens.Count == 1 && unknownTokens[0].Kind == SyntaxTokenKind.Plain && unknownTokens[0].Text == "raw text 123",
                "Chat Text Scenario 3: linguagem desconhecida degrada para texto simples");

            // Scenario 4 & 5: Web links vs internal file references vs unsafe schemes
            var linkInlines = MarkdownParser.ParseInlines(
                "Veja [Documentacao](https://example.com/docs) ou https://github.com/whitesnowland/aukai. Arquivo [soul.md](file:///home/aukai/assistant/soul.md) e [unsafe](javascript:alert(1)) e [bad](cmd:calc).");
            Assert(linkInlines.Exists(s => s.Kind == MarkdownInlineKind.WebLink && s.Text == "Documentacao" && s.Url == "https://example.com/docs"),
                "Chat Text Scenario 4: link Markdown https vira WebLink clicavel");
            Assert(linkInlines.Exists(s => s.Kind == MarkdownInlineKind.WebLink && s.Url == "https://github.com/whitesnowland/aukai"),
                "Chat Text Scenario 4: URL direta https sem ponto final vira WebLink clicavel");
            Assert(linkInlines.Exists(s => s.Kind == MarkdownInlineKind.FileReference && s.Text == "soul.md" && s.Url == null)
                && !linkInlines.Exists(s => (s.Text ?? string.Empty).Contains("file:///")),
                "Chat Text Scenario 4: referencia file:// vira FileReference neutro sem expor caminho bruto");
            Assert(!linkInlines.Exists(s => s.Kind == MarkdownInlineKind.WebLink && ((s.Url ?? string.Empty).Contains("javascript") || (s.Url ?? string.Empty).Contains("cmd")))
                && linkInlines.Exists(s => s.Kind == MarkdownInlineKind.Plain && s.Text == "unsafe")
                && linkInlines.Exists(s => s.Kind == MarkdownInlineKind.Plain && s.Text == "bad"),
                "Chat Text Scenario 5: esquemas inseguros (javascript:, cmd:) permanecem inertes");

            // Scenario 6: Unclosed code block during streaming degrades cleanly
            var streamingCode = "Texto inicial\n```csharp\nvar x = 1;";
            var streamBlocks = MarkdownParser.ParseBlocks(streamingCode);
            Assert(streamBlocks.Count == 2
                && streamBlocks[1].Kind == MarkdownBlockKind.CodeBlock
                && streamBlocks[1].Language == "csharp"
                && streamBlocks[1].RawText == "var x = 1;",
                "Chat Text Scenario 6: bloco de codigo ainda aberto durante streaming renderiza sem perda");

            // Extra edge cases (SQL, Bash, XML, escaped/code pipes in tables, balanced URL parens, angle-bracket URL, extra unsafe schemes)
            var sqlSample = "-- query\nSELECT * FROM users WHERE id = 10;";
            var sqlTokens = SyntaxHighlighter.Tokenize(sqlSample, "sql");
            Assert(string.Concat(sqlTokens.ConvertAll(t => t.Text)) == sqlSample
                && sqlTokens.Exists(t => t.Kind == SyntaxTokenKind.Comment)
                && sqlTokens.Exists(t => t.Kind == SyntaxTokenKind.Keyword && t.Text == "SELECT")
                && sqlTokens.Exists(t => t.Kind == SyntaxTokenKind.Number && t.Text == "10"),
                "Chat Text Scenario 3: SyntaxHighlighter tokeniza SQL com reconstrucao fiel");

            var bashSample = "# deploy\necho \"ok\" && exit 0";
            var bashTokens = SyntaxHighlighter.Tokenize(bashSample, "bash");
            Assert(string.Concat(bashTokens.ConvertAll(t => t.Text)) == bashSample
                && bashTokens.Exists(t => t.Kind == SyntaxTokenKind.Comment)
                && bashTokens.Exists(t => t.Kind == SyntaxTokenKind.Keyword && t.Text == "echo")
                && bashTokens.Exists(t => t.Kind == SyntaxTokenKind.String && t.Text == "\"ok\""),
                "Chat Text Scenario 3: SyntaxHighlighter tokeniza Bash com reconstrucao fiel");

            var xmlSample = "<!-- c --><Border CornerRadius=\"8\" />";
            var xmlTokens = SyntaxHighlighter.Tokenize(xmlSample, "xaml");
            Assert(string.Concat(xmlTokens.ConvertAll(t => t.Text)) == xmlSample
                && xmlTokens.Exists(t => t.Kind == SyntaxTokenKind.Comment)
                && xmlTokens.Exists(t => t.Kind == SyntaxTokenKind.Keyword && t.Text == "Border")
                && xmlTokens.Exists(t => t.Kind == SyntaxTokenKind.String && t.Text == "\"8\""),
                "Chat Text Scenario 3: SyntaxHighlighter tokeniza XAML/XML com reconstrucao fiel");

            var pipeTable = "| Expr | Nota |\n| --- | --- |\n| `a | b` | x \\| y |";
            var pipeBlocks = MarkdownParser.ParseBlocks(pipeTable);
            Assert(pipeBlocks.Count == 1 && pipeBlocks[0].Kind == MarkdownBlockKind.Table
                && pipeBlocks[0].TableRows[0][0].Exists(s => s.Kind == MarkdownInlineKind.Code && s.Text == "a | b")
                && pipeBlocks[0].TableRows[0][1].Exists(s => s.Text.Contains("x | y")),
                "Chat Text Scenario 2: pipes em codigo inline e escapados nao quebram colunas da tabela");

            var extraLinks = MarkdownParser.ParseInlines(
                "Wiki [C](https://en.wikipedia.org/wiki/C_(programming_language)), <https://example.org/a> e [d](data:text/html,hi) [v](vbscript:x) [m](ms-settings:home)");
            Assert(extraLinks.Exists(s => s.Kind == MarkdownInlineKind.WebLink && s.Url == "https://en.wikipedia.org/wiki/C_(programming_language)")
                && extraLinks.Exists(s => s.Kind == MarkdownInlineKind.WebLink && s.Url == "https://example.org/a")
                && !extraLinks.Exists(s => s.Kind == MarkdownInlineKind.WebLink && ((s.Url ?? string.Empty).StartsWith("data:") || (s.Url ?? string.Empty).StartsWith("vbscript:") || (s.Url ?? string.Empty).StartsWith("ms-settings:"))),
                "Chat Text Scenario 4 & 5: parenteses balanceados, URL entre <> e esquemas data/vbscript/ms-settings tratados com seguranca");
        }

        private static async Task TestInternalFileViewerScenariosAsync()
        {
            // Scenario 1 & 2 & 8: Parse FileTarget + #L10-L20 while preserving WebLink and blocking unsafe schemes
            var parsed = MarkdownParser.ParseInlines(
                "Editei [soul.md](file:///home/aukai/assistant/soul.md), [script.py](file:///home/aukai/assistant/src/script.py#L10-L20), [app.cs](src/app.cs#L42), [Docs](https://example.com) e [bad](javascript:alert(1)).");

            var soulSpan = parsed.Find(s => s.Kind == MarkdownInlineKind.FileReference && s.Text == "soul.md");
            Assert(soulSpan != null && soulSpan.Url == null && soulSpan.FileTarget == "file:///home/aukai/assistant/soul.md" && !soulSpan.StartLine.HasValue,
                "Internal Viewer Scenario 1: FileReference preserva FileTarget sem vazar em Url");

            var pySpan = parsed.Find(s => s.Kind == MarkdownInlineKind.FileReference && s.Text == "script.py");
            Assert(pySpan != null && pySpan.Url == null && pySpan.FileTarget == "file:///home/aukai/assistant/src/script.py" && pySpan.StartLine == 10 && pySpan.EndLine == 20,
                "Internal Viewer Scenario 2: FileReference extrai intervalo #L10-L20");

            var csSpan = parsed.Find(s => s.Kind == MarkdownInlineKind.FileReference && s.Text == "app.cs");
            Assert(csSpan != null && csSpan.FileTarget == "src/app.cs" && csSpan.StartLine == 42 && csSpan.EndLine == 42,
                "Internal Viewer Scenario 2: FileReference extrai linha unica #L42");

            var webSpan = parsed.Find(s => s.Kind == MarkdownInlineKind.WebLink && s.Text == "Docs");
            var unsafeSpan = parsed.Find(s => s.Text == "bad");
            Assert(webSpan != null && webSpan.Url == "https://example.com" && unsafeSpan != null && unsafeSpan.Kind == MarkdownInlineKind.Plain && unsafeSpan.FileTarget == null && unsafeSpan.Url == null,
                "Internal Viewer Scenario 8: link web preservado e esquema inseguro permanece inerte");

            // Regression tests: angle-bracketed unsafe schemes, angle-bracketed web URLs, #heading anchors, and nested .md relative paths
            var edgeLinks = MarkdownParser.ParseInlines(
                "[Js](<javascript:alert(1)>) [Cmd](<cmd:calc>) [Data](<data:text/html,hi>) [OkWeb](<https://example.org/ok>) [Secao](#intro) [Spec](docs/spec.md#regras)");
            Assert(edgeLinks.Exists(s => s.Kind == MarkdownInlineKind.Plain && s.Text == "Js" && s.FileTarget == null && s.Url == null)
                && edgeLinks.Exists(s => s.Kind == MarkdownInlineKind.Plain && s.Text == "Cmd" && s.FileTarget == null && s.Url == null)
                && edgeLinks.Exists(s => s.Kind == MarkdownInlineKind.Plain && s.Text == "Data" && s.FileTarget == null && s.Url == null),
                "Internal Viewer Security: esquemas inseguros entre <> permanecem Plain inertes");
            Assert(edgeLinks.Exists(s => s.Kind == MarkdownInlineKind.WebLink && s.Text == "OkWeb" && s.Url == "https://example.org/ok")
                && edgeLinks.Exists(s => s.Kind == MarkdownInlineKind.Plain && s.Text == "Secao" && s.FileTarget == null)
                && edgeLinks.Exists(s => s.Kind == MarkdownInlineKind.FileReference && s.Text == "Spec" && s.FileTarget == "docs/spec.md" && !s.StartLine.HasValue),
                "Internal Viewer BR-03: link web entre <>, ancora #intro inerte e fragmento #heading removido");
            Assert(MarkdownParser.ResolveRelativeFileTarget("docs/specs/internal-file-viewer.md", "chat-text-rendering.md") == "docs/specs/chat-text-rendering.md"
                && MarkdownParser.ResolveRelativeFileTarget("memory/sub/notas.md", "../../soul.md") == "soul.md",
                "Internal Viewer BR-03: caminhos relativos em documentos Markdown resolvem a partir da pasta do documento aberto");

            // End-to-end against in-memory HTTP runtime server (local & remote endpoints)
            var tmpPrefs = Path.Combine(Path.GetTempPath(), "aukai-viewer-" + Guid.NewGuid().ToString("N") + ".json");
            using (var runtimeClient = new RuntimeClient())
            using (var mockServer = new InMemoryMockRuntimeServer { Authenticated = true })
            {
                mockServer.WorkspaceFiles["soul.md"] = "# Soul\nIdentidade do assistente.";
                mockServer.WorkspaceFiles["src/script.py"] = "def run():\n    return 42\n";
                mockServer.FileStatusOverrides["huge.log"] = 413;
                mockServer.FileStatusOverrides["photo.png"] = 415;

                var health = await runtimeClient.CheckHealthAsync(mockServer.BaseUrl, TimeSpan.FromSeconds(2), CancellationToken.None);
                Assert(health != null && health.FilesPath == "/files",
                    "Internal Viewer: RuntimeClient identifica files_path em /health");

                var prefs = new PreferencesStore(tmpPrefs);
                var runner = new FakeProcessRunner();
                var env = new LocalEnvironmentManager(runner, runtimeClient, runtimeDir: "C:\\fake", port: mockServer.Port);
                var discovery = new DiscoveryService(runtimeClient, Array.Empty<DiscoveryCandidate>());
                var ctrl = new AppController(prefs, runtimeClient, discovery, env);

                try
                {
                    // Connect to remote-like endpoint (Scenario 7 consistency)
                    var ep = new AssistantEndpoint
                    {
                        BaseUrl = mockServer.BaseUrl,
                        DisplayName = "Aukai (Remoto)",
                        Origin = RuntimeOrigin.PrivateNetwork,
                        Health = health
                    };
                    await ctrl.ConnectToEndpointAsync(ep);
                    await ctrl.SendChatMessageAsync("Ola");
                    int msgCountBefore = ctrl.GetMessagesSnapshot().Count;

                    // Scenario 1: Open Markdown file via file:// target
                    var mdRes = await ctrl.ReadWorkspaceFileAsync(soulSpan.FileTarget);
                    Assert(mdRes.Success && mdRes.Name == "soul.md" && mdRes.Extension == ".md" && mdRes.Content.Contains("Identidade"),
                        "Internal Viewer Scenario 1: leitura de soul.md retorna Markdown completo");

                    // Scenario 3: Switch to second file without losing chat messages or connection
                    var pyRes = await ctrl.ReadWorkspaceFileAsync(pySpan.FileTarget);
                    Assert(pyRes.Success && pyRes.Name == "script.py" && pyRes.Extension == ".py" && ctrl.GetMessagesSnapshot().Count == msgCountBefore && ctrl.Status == ConnectionStatus.Online,
                        "Internal Viewer Scenario 3 & 7: trocar arquivo preserva conversa, historico e sessao ativa");

                    // Scenario 4: Missing file
                    var missingRes = await ctrl.ReadWorkspaceFileAsync("memory/removido.md");
                    Assert(!missingRes.Success && missingRes.ErrorKind == WorkspaceFileErrorKind.NotFound && !string.IsNullOrWhiteSpace(missingRes.HumanError),
                        "Internal Viewer Scenario 4: arquivo inexistente retorna NotFound com mensagem clara");

                    // Scenario 5: Access outside workspace blocked
                    var forbiddenRes = await ctrl.ReadWorkspaceFileAsync("../etc/passwd");
                    Assert(!forbiddenRes.Success && forbiddenRes.ErrorKind == WorkspaceFileErrorKind.Forbidden && !forbiddenRes.HumanError.Contains("/etc/passwd"),
                        "Internal Viewer Scenario 5: tentativa fora da area autorizada retorna Forbidden sem vazar caminho");

                    // Scenario 6: Oversized and binary files
                    var bigRes = await ctrl.ReadWorkspaceFileAsync("huge.log");
                    var binRes = await ctrl.ReadWorkspaceFileAsync("photo.png");
                    Assert(!bigRes.Success && bigRes.ErrorKind == WorkspaceFileErrorKind.TooLarge
                        && !binRes.Success && binRes.ErrorKind == WorkspaceFileErrorKind.BinaryNotSupported,
                        "Internal Viewer Scenario 6: arquivo acima do limite (413) e binario (415) tratados com clareza");

                    // Unsupported older runtime fallback (endpoint /files returns generic 404)
                    mockServer.SupportFilesEndpoint = false;
                    var oldRes = await ctrl.ReadWorkspaceFileAsync("soul.md");
                    Assert(!oldRes.Success && oldRes.ErrorKind == WorkspaceFileErrorKind.UnsupportedRuntime,
                        "Internal Viewer: runtime antiga sem /files informa necessidade de atualizacao");

                    await ctrl.ShutdownAsync();
                }
                finally
                {
                    if (File.Exists(tmpPrefs)) File.Delete(tmpPrefs);
                }
            }
        }
    }
}
