using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;

namespace Tealauncher.Core.Social;

public sealed class SocialConnection : IAsyncDisposable
{
    readonly string _token;
    readonly CancellationTokenSource _cts = new();
    readonly SemaphoreSlim _sendLock = new(1, 1);
    ClientWebSocket? _socket;
    Task? _loop;

    public SocialConnection(string token)
    {
        _token = token;
    }

    public bool IsConnected => _socket?.State == WebSocketState.Open;
    public event Action<JsonObject>? MessageReceived;
    public event Action<bool>? ConnectionChanged;
    public JsonObject? LastPresence { get; private set; }

    public void Start() => _loop ??= Task.Run(LoopAsync);

    async Task LoopAsync()
    {
        var delay = 2;
        while (!_cts.IsCancellationRequested)
        {
            var socket = SocialApi.CreateSocket(_token);
            try
            {
                await socket.ConnectAsync(SocialApi.WsUri("/ws"), _cts.Token);
                _socket = socket;
                delay = 2;
                ConnectionChanged?.Invoke(true);
                if (LastPresence != null) await SendAsync(LastPresence);
                await ReceiveAsync(socket);
            }
            catch (Exception) when (!_cts.IsCancellationRequested)
            {
            }
            finally
            {
                _socket = null;
                socket.Dispose();
                ConnectionChanged?.Invoke(false);
            }
            if (_cts.IsCancellationRequested) break;
            await SocialApi.SelectServerAsync();
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(delay), _cts.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            delay = Math.Min(delay * 2, 30);
        }
    }

    async Task ReceiveAsync(ClientWebSocket socket)
    {
        var buffer = new byte[16 * 1024];
        while (socket.State == WebSocketState.Open && !_cts.IsCancellationRequested)
        {
            using var ms = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer, _cts.Token);
                if (result.MessageType == WebSocketMessageType.Close) return;
                ms.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);
            try
            {
                if (JsonNode.Parse(ms.ToArray()) is JsonObject message) MessageReceived?.Invoke(message);
            }
            catch (Exception)
            {
            }
        }
    }

    public async Task<bool> SendAsync(JsonObject message)
    {
        if (message.Str("type") == "presence") LastPresence = (JsonObject)message.DeepClone();
        var socket = _socket;
        if (socket?.State != WebSocketState.Open) return false;
        var bytes = Encoding.UTF8.GetBytes(message.ToJsonString());
        await _sendLock.WaitAsync();
        try
        {
            await socket.SendAsync(bytes, WebSocketMessageType.Text, true, _cts.Token);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try
        {
            if (_socket?.State == WebSocketState.Open)
                await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
        }
        catch (Exception)
        {
        }
        if (_loop != null)
        {
            try
            {
                await _loop;
            }
            catch (Exception)
            {
            }
        }
    }
}
