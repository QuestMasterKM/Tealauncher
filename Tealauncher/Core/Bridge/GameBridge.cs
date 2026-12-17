using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Tealauncher.Core.Bridge;

public sealed class GameBridge : IDisposable
{
    readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    readonly CancellationTokenSource _cts = new();
    readonly SemaphoreSlim _writeLock = new(1, 1);
    TcpClient? _client;
    StreamWriter? _writer;

    public GameBridge()
    {
        Token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptLoopAsync();
    }

    public int Port { get; }
    public string Token { get; }
    public bool Connected => _writer != null;
    public string? ModVersion { get; private set; }

    public event Action? Hello;
    public event Action<JsonObject>? Message;
    public event Action? Disconnected;

    public IEnumerable<string> JvmArgs(string language) =>
    [
        "-Dtealauncher.bridge=127.0.0.1:" + Port,
        "-Dtealauncher.token=" + Token,
        "-Dtealauncher.lang=" + language
    ];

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
            _ = HandleAsync(client);
        }
    }

    async Task HandleAsync(TcpClient client)
    {
        client.NoDelay = true;
        var stream = client.GetStream();
        var reader = new StreamReader(stream, new UTF8Encoding(false));
        var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        var authorized = false;
        try
        {
            using var helloTimeout = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            helloTimeout.CancelAfter(TimeSpan.FromSeconds(10));
            var first = await ReadLineAsync(reader, helloTimeout.Token);
            if (first == null || JsonNode.Parse(first) is not JsonObject hello || hello.Str("type") != "hello"
                || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(hello.Str("token") ?? ""), Encoding.UTF8.GetBytes(Token)))
            {
                client.Close();
                return;
            }
            authorized = true;
            _client?.Close();
            _client = client;
            _writer = writer;
            ModVersion = hello.Str("mod");
            Hello?.Invoke();
            while (!_cts.IsCancellationRequested)
            {
                var line = await ReadLineAsync(reader, _cts.Token);
                if (line == null) break;
                if (line.Length == 0) continue;
                JsonNode? node;
                try
                {
                    node = JsonNode.Parse(line);
                }
                catch (Exception)
                {
                    continue;
                }
                if (node is JsonObject message) Message?.Invoke(message);
            }
        }
        catch (Exception)
        {
        }
        finally
        {
            if (authorized && _client == client)
            {
                _client = null;
                _writer = null;
                Disconnected?.Invoke();
            }
            client.Close();
        }
    }

    static async Task<string?> ReadLineAsync(StreamReader reader, CancellationToken ct)
    {
        var line = await reader.ReadLineAsync(ct);
        if (line != null && line.Length > 256 * 1024) throw new InvalidDataException("line too long");
        return line;
    }

    public async Task SendAsync(JsonObject message)
    {
        var writer = _writer;
        if (writer == null) return;
        await _writeLock.WaitAsync();
        try
        {
            await writer.WriteLineAsync(message.ToJsonString());
        }
        catch (Exception)
        {
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
        _client?.Close();
    }
}
