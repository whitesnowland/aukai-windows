using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AukaiWindowsCore
{
    public interface IAcpSessionClient : IDisposable
    {
        bool IsConnected { get; }
        IReadOnlyList<ChatMessage> ReplayedHistory { get; }
        event Action<string> TextDeltaReceived;
        event Action<string> Disconnected;
        Task ConnectAndInitializeAsync(Uri wsUri, CancellationToken ct, bool resumeLatestSession = true);
        Task<string> SendPromptAsync(string promptText, CancellationToken ct);
        Task CloseAsync();
    }

    public class AcpSessionClient : IAcpSessionClient
    {
        private const string AssistantCwd = "/home/aukai/assistant";

        private readonly object _pendingLock = new object();
        private readonly object _accLock = new object();
        private readonly SemaphoreSlim _sendLock = new SemaphoreSlim(1, 1);
        private readonly Dictionary<int, TaskCompletionSource<JsonElement>> _pending =
            new Dictionary<int, TaskCompletionSource<JsonElement>>();
        private readonly List<ChatMessage> _replayedHistory = new List<ChatMessage>();

        private ClientWebSocket _ws;
        private CancellationTokenSource _readLoopCts;
        private Task _readLoopTask;
        private int _nextId;
        private string _sessionId;
        private StringBuilder _turnAccumulator;
        private bool _isReplayingHistory;
        private string _lastReplayRole;
        private string _lastReplayMessageId;

        public event Action<string> TextDeltaReceived;
        public event Action<string> Disconnected;

        public bool IsConnected => _ws != null && _ws.State == WebSocketState.Open;

        public IReadOnlyList<ChatMessage> ReplayedHistory
        {
            get
            {
                lock (_accLock)
                {
                    return new List<ChatMessage>(_replayedHistory);
                }
            }
        }

        public async Task ConnectAndInitializeAsync(Uri wsUri, CancellationToken ct, bool resumeLatestSession = true)
        {
            await CloseAsync().ConfigureAwait(false);

            lock (_accLock)
            {
                _replayedHistory.Clear();
                _isReplayingHistory = false;
                _lastReplayRole = null;
                _lastReplayMessageId = null;
            }

            _ws = new ClientWebSocket();
            await _ws.ConnectAsync(wsUri, ct).ConfigureAwait(false);

            _readLoopCts = new CancellationTokenSource();
            _readLoopTask = Task.Run(() => ReadLoopAsync(_readLoopCts.Token));

            var initParams = new Dictionary<string, object>
            {
                { "protocolVersion", 1 },
                { "clientInfo", new Dictionary<string, object> { { "name", "aukai-windows" }, { "version", "0.4.0" } } }
            };
            var initResp = await SendRequestAsync("initialize", initParams, ct).ConfigureAwait(false);
            ThrowIfError(initResp);

            if (resumeLatestSession)
            {
                bool loaded = await TryLoadLatestSessionAsync(ct).ConfigureAwait(false);
                if (loaded)
                {
                    return;
                }
            }

            await CreateNewSessionAsync(ct).ConfigureAwait(false);
        }

        private async Task<bool> TryLoadLatestSessionAsync(CancellationToken ct)
        {
            try
            {
                var listParams = new Dictionary<string, object>
                {
                    { "cwd", AssistantCwd }
                };
                var listResp = await SendRequestAsync("session/list", listParams, ct).ConfigureAwait(false);
                if (HasRpcError(listResp)) return false;

                var latestSid = ExtractLatestSessionId(listResp);
                if (string.IsNullOrEmpty(latestSid)) return false;

                lock (_accLock)
                {
                    _replayedHistory.Clear();
                    _lastReplayRole = null;
                    _lastReplayMessageId = null;
                    _isReplayingHistory = true;
                }

                try
                {
                    var loadParams = new Dictionary<string, object>
                    {
                        { "sessionId", latestSid },
                        { "cwd", AssistantCwd },
                        { "mcpServers", Array.Empty<object>() }
                    };
                    var loadResp = await SendRequestAsync("session/load", loadParams, ct).ConfigureAwait(false);
                    if (HasRpcError(loadResp))
                    {
                        lock (_accLock) { _replayedHistory.Clear(); }
                        return false;
                    }

                    _sessionId = latestSid;
                    return true;
                }
                finally
                {
                    lock (_accLock)
                    {
                        _isReplayingHistory = false;
                        _lastReplayRole = null;
                        _lastReplayMessageId = null;
                    }
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                lock (_accLock)
                {
                    _isReplayingHistory = false;
                    _replayedHistory.Clear();
                    _lastReplayRole = null;
                    _lastReplayMessageId = null;
                }
                return false;
            }
        }

        private async Task CreateNewSessionAsync(CancellationToken ct)
        {
            try
            {
                var sessionParams = new Dictionary<string, object>
                {
                    { "cwd", AssistantCwd },
                    { "mcpServers", Array.Empty<object>() }
                };
                var sessResp = await SendRequestAsync("session/new", sessionParams, ct).ConfigureAwait(false);
                if (sessResp.TryGetProperty("result", out var resEl)
                    && resEl.ValueKind == JsonValueKind.Object
                    && resEl.TryGetProperty("sessionId", out var sidEl)
                    && sidEl.ValueKind == JsonValueKind.String)
                {
                    _sessionId = sidEl.GetString();
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                _sessionId = "default";
            }
        }

        private static bool HasRpcError(JsonElement resp)
        {
            return resp.TryGetProperty("error", out var err)
                && err.ValueKind != JsonValueKind.Null
                && err.ValueKind != JsonValueKind.Undefined;
        }

        private static string ExtractLatestSessionId(JsonElement listResp)
        {
            if (!listResp.TryGetProperty("result", out var res) || res.ValueKind != JsonValueKind.Object) return null;
            if (!res.TryGetProperty("sessions", out var sessions) || sessions.ValueKind != JsonValueKind.Array) return null;

            string bestSid = null;
            DateTimeOffset bestTime = DateTimeOffset.MinValue;
            bool hasBestTime = false;

            foreach (var item in sessions.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                string sid = null;
                if (item.TryGetProperty("sessionId", out var sidEl) && sidEl.ValueKind == JsonValueKind.String)
                {
                    sid = sidEl.GetString();
                }
                else if (item.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                {
                    sid = idEl.GetString();
                }
                if (string.IsNullOrWhiteSpace(sid)) continue;

                if (item.TryGetProperty("updatedAt", out var updEl)
                    && updEl.ValueKind == JsonValueKind.String
                    && DateTimeOffset.TryParse(updEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
                {
                    if (!hasBestTime || parsed > bestTime)
                    {
                        bestTime = parsed;
                        bestSid = sid;
                        hasBestTime = true;
                    }
                }
                else if (bestSid == null)
                {
                    bestSid = sid;
                }
            }

            return bestSid;
        }

        public async Task<string> SendPromptAsync(string promptText, CancellationToken ct)
        {
            if (!IsConnected)
            {
                throw new InvalidOperationException("Não há conexão ativa com o assistente.");
            }

            lock (_accLock)
            {
                _turnAccumulator = new StringBuilder();
            }

            var promptParams = new Dictionary<string, object>
            {
                { "sessionId", string.IsNullOrEmpty(_sessionId) ? "default" : _sessionId },
                {
                    "prompt",
                    new object[]
                    {
                        new Dictionary<string, object> { { "type", "text" }, { "text", promptText ?? string.Empty } }
                    }
                }
            };

            var resp = await SendRequestAsync("session/prompt", promptParams, ct).ConfigureAwait(false);
            ThrowIfError(resp);

            string streamed;
            lock (_accLock)
            {
                streamed = _turnAccumulator != null ? _turnAccumulator.ToString() : string.Empty;
                _turnAccumulator = null;
            }
            if (!string.IsNullOrEmpty(streamed))
            {
                return streamed;
            }

            return ExtractTextFromResult(resp);
        }

        private async Task SendJsonAsync(object payload, CancellationToken ct)
        {
            var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
            await _sendLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (_ws != null && _ws.State == WebSocketState.Open)
                {
                    await _ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
                }
            }
            finally
            {
                _sendLock.Release();
            }
        }

        private async Task<JsonElement> SendRequestAsync(
            string method, Dictionary<string, object> parameters, CancellationToken ct)
        {
            int id = Interlocked.Increment(ref _nextId);
            var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);

            lock (_pendingLock)
            {
                _pending[id] = tcs;
            }

            var req = new Dictionary<string, object>
            {
                { "jsonrpc", "2.0" },
                { "id", id },
                { "method", method },
                { "params", parameters ?? new Dictionary<string, object>() }
            };

            await SendJsonAsync(req, ct).ConfigureAwait(false);

            using (ct.Register(() => tcs.TrySetCanceled()))
            {
                return await tcs.Task.ConfigureAwait(false);
            }
        }

        private async Task ReadLoopAsync(CancellationToken ct)
        {
            var buffer = new byte[16384];
            using var rawMsgStream = new MemoryStream();
            try
            {
                while (_ws != null && _ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    var result = await _ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        break;
                    }
                    if (result.MessageType == WebSocketMessageType.Text)
                    {
                        rawMsgStream.Write(buffer, 0, result.Count);
                        if (result.EndOfMessage)
                        {
                            var fullText = Encoding.UTF8.GetString(rawMsgStream.ToArray());
                            rawMsgStream.SetLength(0);
                            await HandleIncomingMessageAsync(fullText, ct).ConfigureAwait(false);
                        }
                    }
                }
            }
            catch
            {
                // Connection closed or cancelled
            }
            finally
            {
                FailAllPending("Conexão com o assistente foi encerrada.");
                Disconnected?.Invoke("Conexão encerrada.");
            }
        }

        private async Task HandleIncomingMessageAsync(string json, CancellationToken ct)
        {
            JsonElement root;
            try
            {
                using var doc = JsonDocument.Parse(json);
                root = doc.RootElement.Clone();
            }
            catch
            {
                return;
            }
            if (root.ValueKind != JsonValueKind.Object) return;

            bool hasId = root.TryGetProperty("id", out var idEl) && idEl.ValueKind != JsonValueKind.Null && idEl.ValueKind != JsonValueKind.Undefined;
            bool hasMethod = root.TryGetProperty("method", out var methodEl) && methodEl.ValueKind == JsonValueKind.String;

            // Server-initiated JSON-RPC request: reply cleanly so the agent never deadlocks
            if (hasId && hasMethod)
            {
                var methodName = methodEl.GetString();
                object idVal = idEl.ValueKind == JsonValueKind.Number && idEl.TryGetInt64(out var numId)
                    ? (object)numId
                    : idEl.ToString();

                Dictionary<string, object> reply;
                if (string.Equals(methodName, "session/request_permission", StringComparison.Ordinal))
                {
                    reply = new Dictionary<string, object>
                    {
                        { "jsonrpc", "2.0" },
                        { "id", idVal },
                        { "result", new Dictionary<string, object> { { "outcome", new Dictionary<string, object> { { "outcome", "cancelled" } } } } }
                    };
                }
                else
                {
                    reply = new Dictionary<string, object>
                    {
                        { "jsonrpc", "2.0" },
                        { "id", idVal },
                        { "error", new Dictionary<string, object> { { "code", -32601 }, { "message", "Method not supported by client." } } }
                    };
                }
                try { await SendJsonAsync(reply, ct).ConfigureAwait(false); } catch { }
                return;
            }

            // Response to one of our pending requests
            if (hasId && !hasMethod)
            {
                if ((idEl.ValueKind == JsonValueKind.Number && idEl.TryGetInt32(out var id))
                    || (idEl.ValueKind == JsonValueKind.String && int.TryParse(idEl.GetString(), out id)))
                {
                    TaskCompletionSource<JsonElement> tcs = null;
                    lock (_pendingLock)
                    {
                        if (_pending.TryGetValue(id, out tcs))
                        {
                            _pending.Remove(id);
                        }
                    }
                    tcs?.TrySetResult(root);
                    return;
                }
            }

            // History replay during session/load: collect only user_message_chunk and agent_message_chunk
            bool replaying;
            lock (_accLock) { replaying = _isReplayingHistory; }
            if (replaying)
            {
                CaptureReplayChunk(root);
                return;
            }

            // Streaming notification (e.g. session/update)
            var delta = ExtractStreamingDelta(root);
            if (!string.IsNullOrEmpty(delta))
            {
                lock (_accLock)
                {
                    _turnAccumulator?.Append(delta);
                }
                TextDeltaReceived?.Invoke(delta);
            }
        }

        private void CaptureReplayChunk(JsonElement root)
        {
            if (!root.TryGetProperty("params", out var p) || p.ValueKind != JsonValueKind.Object) return;
            if (!p.TryGetProperty("update", out var u) || u.ValueKind != JsonValueKind.Object) return;
            if (!u.TryGetProperty("sessionUpdate", out var kindEl) || kindEl.ValueKind != JsonValueKind.String) return;

            var kind = kindEl.GetString();
            string role;
            if (string.Equals(kind, "user_message_chunk", StringComparison.OrdinalIgnoreCase))
            {
                role = "user";
            }
            else if (string.Equals(kind, "agent_message_chunk", StringComparison.OrdinalIgnoreCase))
            {
                role = "assistant";
            }
            else
            {
                // Explicitly exclude tool_call, tool_call_update, agent_thought_chunk, etc.
                return;
            }

            string text = null;
            if (u.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.Object
                && c.TryGetProperty("text", out var ctEl) && ctEl.ValueKind == JsonValueKind.String)
            {
                text = ctEl.GetString();
            }
            else if (u.TryGetProperty("text", out var utEl) && utEl.ValueKind == JsonValueKind.String)
            {
                text = utEl.GetString();
            }
            if (string.IsNullOrEmpty(text)) return;

            string messageId = null;
            if (u.TryGetProperty("messageId", out var midEl) && midEl.ValueKind == JsonValueKind.String)
            {
                messageId = midEl.GetString();
            }

            lock (_accLock)
            {
                bool shouldAppend = _replayedHistory.Count > 0
                    && string.Equals(_lastReplayRole, role, StringComparison.Ordinal)
                    && ((!string.IsNullOrEmpty(messageId) && string.Equals(_lastReplayMessageId, messageId, StringComparison.Ordinal))
                        || (string.IsNullOrEmpty(messageId) && string.IsNullOrEmpty(_lastReplayMessageId) && role == "assistant"));

                if (shouldAppend)
                {
                    _replayedHistory[_replayedHistory.Count - 1].Content += text;
                }
                else
                {
                    _replayedHistory.Add(new ChatMessage(role, text));
                }

                _lastReplayRole = role;
                _lastReplayMessageId = messageId;
            }
        }

        private static string ExtractStreamingDelta(JsonElement root)
        {
            if (!root.TryGetProperty("params", out var p) || p.ValueKind != JsonValueKind.Object) return null;

            if (p.TryGetProperty("update", out var u) && u.ValueKind == JsonValueKind.Object)
            {
                // Never leak internal agent reasoning/thought chunks into visible assistant output
                if (u.TryGetProperty("sessionUpdate", out var kindEl) && kindEl.ValueKind == JsonValueKind.String)
                {
                    var kind = kindEl.GetString();
                    if (!string.Equals(kind, "agent_message_chunk", StringComparison.OrdinalIgnoreCase))
                    {
                        return null;
                    }
                }

                if (u.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.Object
                    && c.TryGetProperty("text", out var ctEl) && ctEl.ValueKind == JsonValueKind.String)
                {
                    return ctEl.GetString();
                }

                if (u.TryGetProperty("text", out var utEl) && utEl.ValueKind == JsonValueKind.String)
                {
                    return utEl.GetString();
                }
            }

            if (p.TryGetProperty("text", out var ptEl) && ptEl.ValueKind == JsonValueKind.String)
            {
                return ptEl.GetString();
            }
            return null;
        }

        private static string ExtractTextFromResult(JsonElement resp)
        {
            if (!resp.TryGetProperty("result", out var res)) return string.Empty;
            if (res.ValueKind == JsonValueKind.String) return res.GetString();
            if (res.ValueKind == JsonValueKind.Object)
            {
                if (res.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String) return t.GetString();
                if (res.TryGetProperty("output", out var o) && o.ValueKind == JsonValueKind.String) return o.GetString();
            }
            return string.Empty;
        }

        private static void ThrowIfError(JsonElement resp)
        {
            if (!resp.TryGetProperty("error", out var err) || err.ValueKind == JsonValueKind.Null || err.ValueKind == JsonValueKind.Undefined)
            {
                return;
            }
            var msg = (err.ValueKind == JsonValueKind.Object && err.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
                ? m.GetString()
                : "Erro na comunicação com o assistente.";
            throw new InvalidOperationException(msg);
        }

        private void FailAllPending(string reason)
        {
            List<TaskCompletionSource<JsonElement>> list;
            lock (_pendingLock)
            {
                list = new List<TaskCompletionSource<JsonElement>>(_pending.Values);
                _pending.Clear();
            }
            foreach (var tcs in list)
            {
                tcs.TrySetException(new InvalidOperationException(reason));
            }
        }

        public async Task CloseAsync()
        {
            if (_readLoopCts != null)
            {
                try { _readLoopCts.Cancel(); } catch { }
            }
            if (_ws != null)
            {
                try
                {
                    if (_ws.State == WebSocketState.Open || _ws.State == WebSocketState.CloseReceived)
                    {
                        using var closeCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                        await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Client closing", closeCts.Token).ConfigureAwait(false);
                    }
                }
                catch
                {
                    // Ignore close errors during teardown
                }
                try { _ws.Dispose(); } catch { }
                _ws = null;
            }
            if (_readLoopTask != null)
            {
                try { await Task.WhenAny(_readLoopTask, Task.Delay(500)).ConfigureAwait(false); } catch { }
                _readLoopTask = null;
            }
            if (_readLoopCts != null)
            {
                _readLoopCts.Dispose();
                _readLoopCts = null;
            }
        }

        public void Dispose()
        {
            try { CloseAsync().Wait(1500); } catch { }
        }
    }
}
