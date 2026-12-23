using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PassionLedShow;

public sealed class WebSocketHub : IDisposable
{
    private sealed class ClientConn
    {
        public string Id { get; init; } = "";
        public string Role { get; init; } = "player";
        public WebSocket Socket { get; init; } = null!;
        public SemaphoreSlim SendLock { get; } = new(1, 1);
    }

    private readonly ConcurrentDictionary<string, ClientConn> _clients = new();
    private readonly System.Threading.Timer _pingTimer;

    public event Action<int>? ClientCountChanged;

    public int ConnectedCount => _clients.Count;

    public WebSocketHub()
    {
        _pingTimer = new System.Threading.Timer(_ => _ = BroadcastRawAsync("{\"type\":\"ping\"}"), null, TimeSpan.FromSeconds(25), TimeSpan.FromSeconds(25));
    }

    public async Task HandleConnectionAsync(WebSocket ws, string clientId, string role, JsonObject? initialConfig, CancellationToken ct)
    {
        var key = $"{clientId}_{Guid.NewGuid():N}";
        var conn = new ClientConn { Id = clientId, Role = role, Socket = ws };
        _clients[key] = conn;
        ClientCountChanged?.Invoke(_clients.Count);

        try
        {
            if (initialConfig is not null && initialConfig.Count > 0)
            {
                var initMsg = new JsonObject
                {
                    ["type"] = "config",
                    ["data"] = initialConfig.DeepClone()
                }.ToJsonString();
                await SendToClientAsync(conn, initMsg, ct);
            }

            var buf = new byte[4096];
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var res = await ws.ReceiveAsync(new ArraySegment<byte>(buf), ct);
                if (res.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }
            }
        }
        catch { }
        finally
        {
            _clients.TryRemove(key, out _);
            ClientCountChanged?.Invoke(_clients.Count);
            try
            {
                if (ws.State == WebSocketState.Open || ws.State == WebSocketState.CloseReceived)
                {
                    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
                }
            }
            catch { }
            ws.Dispose();
            conn.SendLock.Dispose();
        }
    }

    public Task BroadcastConfigAsync(JsonObject cfg, string? excludeSender = null)
    {
        var payload = new JsonObject
        {
            ["type"] = "config",
            ["data"] = cfg.DeepClone()
        }.ToJsonString();
        return BroadcastRawAsync(payload, excludeSender);
    }

    public Task BroadcastCommandAsync(string type, string? value = null)
    {
        var obj = new JsonObject { ["type"] = type };
        if (value is not null) obj["value"] = value;
        return BroadcastRawAsync(obj.ToJsonString());
    }

    private async Task BroadcastRawAsync(string text, string? excludeClientId = null)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var tasks = new List<Task>();

        foreach (var kv in _clients)
        {
            var c = kv.Value;
            if (!string.IsNullOrEmpty(excludeClientId) && c.Id == excludeClientId && c.Role == "control")
                continue;

            tasks.Add(SendBytesSafeAsync(kv.Key, c, bytes));
        }

        if (tasks.Count > 0)
        {
            await Task.WhenAll(tasks);
        }
    }

    private async Task SendToClientAsync(ClientConn conn, string text, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        await conn.SendLock.WaitAsync(ct);
        try
        {
            if (conn.Socket.State == WebSocketState.Open)
            {
                await conn.Socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
            }
        }
        finally
        {
            conn.SendLock.Release();
        }
    }

    private async Task SendBytesSafeAsync(string key, ClientConn conn, byte[] bytes)
    {
        try
        {
            await conn.SendLock.WaitAsync(TimeSpan.FromSeconds(3));
            try
            {
                if (conn.Socket.State == WebSocketState.Open)
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                    await conn.Socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cts.Token);
                }
                else
                {
                    _clients.TryRemove(key, out _);
                }
            }
            finally
            {
                conn.SendLock.Release();
            }
        }
        catch
        {
            _clients.TryRemove(key, out _);
        }
    }

    public void Dispose()
    {
        _pingTimer.Dispose();
    }
}
