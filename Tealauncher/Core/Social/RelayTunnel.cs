using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;

namespace Tealauncher.Core.Social;

public static class RelayTunnel
{
    public static async Task AcceptAsync(string token, string connId, int lanPort, Action<string>? log = null)
    {
        using var ws = SocialApi.CreateSocket(token);
        using var tcp = new TcpClient();
        try
        {
            await tcp.ConnectAsync(IPAddress.Loopback, lanPort);
            await ws.ConnectAsync(SocialApi.WsUri("/relay/accept/" + connId), CancellationToken.None);
            await BridgeAsync(tcp, ws);
        }
        catch (Exception e)
        {
            log?.Invoke("relay accept: " + e.Message);
        }
    }

    public static async Task BridgeAsync(TcpClient tcp, ClientWebSocket ws)
    {
        tcp.NoDelay = true;
        using var cts = new CancellationTokenSource();
        var stream = tcp.GetStream();
        var up = Task.Run(async () =>
        {
            var buffer = new byte[32 * 1024];
            try
            {
                while (!cts.IsCancellationRequested)
                {
                    var n = await stream.ReadAsync(buffer, cts.Token);
                    if (n == 0) break;
                    await ws.SendAsync(buffer.AsMemory(0, n), WebSocketMessageType.Binary, true, cts.Token);
                }
            }
            catch (Exception)
            {
            }
        });
        var down = Task.Run(async () =>
        {
            var buffer = new byte[32 * 1024];
            try
            {
                while (!cts.IsCancellationRequested)
                {
                    var r = await ws.ReceiveAsync(buffer, cts.Token);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    await stream.WriteAsync(buffer.AsMemory(0, r.Count), cts.Token);
                }
            }
            catch (Exception)
            {
            }
        });
        await Task.WhenAny(up, down);
        cts.Cancel();
        try
        {
            if (ws.State == WebSocketState.Open)
                await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "closed", CancellationToken.None);
        }
        catch (Exception)
        {
        }
        tcp.Close();
    }
}

public sealed class RelayJoinProxy : IDisposable
{
    const int Attempts = 4;

    readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    readonly CancellationTokenSource _cts = new();
    readonly string _token;
    readonly string _host;

    public RelayJoinProxy(string token, string host)
    {
        _token = token;
        _host = host;
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptLoopAsync();
    }

    public int Port { get; }
    public string Host => _host;
    public event Action<string>? Error;

    async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token);
            }
            catch (Exception)
            {
                return;
            }
            _ = Task.Run(async () =>
            {
                try
                {
                    using var ws = await ConnectAsync();
                    await RelayTunnel.BridgeAsync(client, ws);
                }
                catch (Exception e)
                {
                    Error?.Invoke(e.Message);
                    client.Close();
                }
            });
        }
    }

    async Task<ClientWebSocket> ConnectAsync()
    {
        for (var attempt = 1; ; attempt++)
        {
            var ws = SocialApi.CreateSocket(_token);
            try
            {
                await ws.ConnectAsync(SocialApi.WsUri("/relay/join/" + Uri.EscapeDataString(_host)), _cts.Token);
                return ws;
            }
            catch (WebSocketException) when (attempt < Attempts)
            {
                ws.Dispose();
                await Task.Delay(TimeSpan.FromSeconds(attempt), _cts.Token);
            }
            catch
            {
                ws.Dispose();
                throw;
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
    }
}
