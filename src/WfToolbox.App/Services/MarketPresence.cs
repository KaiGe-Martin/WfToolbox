using System.IO;
using System.Net.WebSockets;
using System.Text.Json;

namespace WfToolbox.App.Services;

internal sealed class MarketPresence : IDisposable
{
    private const string SignIn = "@wfm|cmd/auth/signIn";
    private const string Set = "@wfm|cmd/status/set";
    private readonly ClientWebSocket _socket = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private (string Id, TaskCompletionSource Reply)? _pending;

    public string? Status { get; private set; }
    public event Action? Changed;
    public event Action? ConnectionLost;

    public MarketPresence()
    {
        _socket.Options.AddSubProtocol("wfm");
        _socket.Options.SetRequestHeader("User-Agent", "WfToolbox/" + Models.AppPaths.AppVersion.TrimStart('v'));
    }

    public async Task ConnectAsync(string token)
    {
        _ = ListenAsync(token);
        await _ready.Task.WaitAsync(TimeSpan.FromSeconds(12), _lifetime.Token);
    }

    public async Task SetAsync(string status)
    {
        if (status is not ("online" or "ingame" or "invisible") || Status == null)
            throw new InvalidOperationException("Market 状态连接尚未就绪。");
        var id = Guid.NewGuid().ToString("N");
        var reply = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending = (id, reply);
        try
        {
            await SendAsync(Set, id, new { status, duration = (int?)null }, _lifetime.Token);
            await reply.Task.WaitAsync(TimeSpan.FromSeconds(12), _lifetime.Token);
        }
        finally { _pending = null; }
    }

    private async Task ListenAsync(string jwt)
    {
        var token = _lifetime.Token;
        try
        {
            await _socket.ConnectAsync(new Uri("wss://ws.warframe.market/socket"), token);
            await SendAsync(SignIn, Guid.NewGuid().ToString("N"), new { token = jwt }, token);
            var buffer = new byte[8192];
            while (!token.IsCancellationRequested)
            {
                using var payload = new MemoryStream();
                WebSocketReceiveResult frame;
                do
                {
                    frame = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                    if (frame.MessageType == WebSocketMessageType.Close || payload.Length + frame.Count > 1048576)
                        throw new IOException("Market 状态连接已断开。");
                    payload.Write(buffer, 0, frame.Count);
                } while (!frame.EndOfMessage);

                using var doc = JsonDocument.Parse(payload.ToArray());
                var message = doc.RootElement;
                if (!message.TryGetProperty("route", out var route)) continue;
                string? name = route.GetString();
                if (name == SignIn + ":error" || name == "@wfm|protect/error")
                    throw new InvalidOperationException("Market 状态连接未通过验证。");
                if (name is "@wfm|event/status/set" or Set + ":ok" &&
                    message.TryGetProperty("payload", out var data) && data.TryGetProperty("status", out var state))
                {
                    Status = state.GetString();
                    _ready.TrySetResult();
                    Changed?.Invoke();
                }

                if (_pending is { } pending && message.TryGetProperty("id", out var responseId) &&
                    responseId.GetString() == pending.Id)
                {
                    if (name == Set + ":ok") pending.Reply.TrySetResult();
                    if (name == Set + ":error") pending.Reply.TrySetException(new InvalidOperationException("Market 拒绝更新在线状态。"));
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            if (!token.IsCancellationRequested)
            {
                Status = null;
                _ready.TrySetException(ex);
                _pending?.Reply.TrySetException(ex);
                ConnectionLost?.Invoke();
            }
        }
    }

    private Task SendAsync(string route, string id, object payload, CancellationToken token) =>
        _socket.SendAsync(new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(new { route, id, payload })),
            WebSocketMessageType.Text, true, token);

    public void Dispose()
    {
        _lifetime.Cancel();
        _socket.Dispose();
        _lifetime.Dispose();
    }
}
