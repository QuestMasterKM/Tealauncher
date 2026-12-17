using System.Buffers.Binary;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace Tealauncher.Core.Discord;

public sealed record DiscordActivity(string Details, string State, DateTimeOffset? Start, string? LargeText, string? ButtonLabel, string? ButtonUrl);

public sealed class DiscordRpc : IDisposable
{
    readonly string _clientId;
    readonly CancellationTokenSource _cts = new();
    readonly SemaphoreSlim _signal = new(0);
    readonly object _gate = new();
    DiscordActivity? _wanted;
    bool _dirty = true;
    int _nonce;

    public DiscordRpc(string clientId)
    {
        _clientId = clientId;
        _ = Task.Run(LoopAsync);
    }

    public bool Connected { get; private set; }

    public void Set(DiscordActivity? activity)
    {
        lock (_gate)
        {
            if (Equals(activity, _wanted)) return;
            _wanted = activity;
            _dirty = true;
        }
        _signal.Release();
    }

    async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            Stream? stream = null;
            try
            {
                stream = await ConnectAsync(_cts.Token);
                if (stream == null)
                {
                    await Delay(TimeSpan.FromSeconds(20));
                    continue;
                }
                await WriteAsync(stream, 0, new JsonObject { ["v"] = 1, ["client_id"] = _clientId });
                var ready = await ReadAsync(stream);
                if (ready?["evt"]?.GetValue<string>() != "READY") throw new IOException("discord handshake");
                Connected = true;
                lock (_gate) _dirty = true;
                while (!_cts.IsCancellationRequested)
                {
                    DiscordActivity? activity;
                    bool dirty;
                    lock (_gate)
                    {
                        activity = _wanted;
                        dirty = _dirty;
                        _dirty = false;
                    }
                    if (dirty)
                    {
                        await WriteAsync(stream, 1, Command(activity));
                        await ReadAsync(stream);
                    }
                    await Delay(TimeSpan.FromSeconds(30));
                    if (!dirty)
                    {
                        await WriteAsync(stream, 3, new JsonObject { ["nonce"] = Interlocked.Increment(ref _nonce).ToString() });
                        await ReadAsync(stream);
                    }
                }
            }
            catch (Exception) when (!_cts.IsCancellationRequested)
            {
                Connected = false;
                await Delay(TimeSpan.FromSeconds(20));
            }
            finally
            {
                Connected = false;
                stream?.Dispose();
            }
        }
    }

    async Task Delay(TimeSpan time)
    {
        try
        {
            await _signal.WaitAsync(time, _cts.Token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    JsonObject Command(DiscordActivity? a)
    {
        JsonNode? activity = null;
        if (a != null)
        {
            var obj = new JsonObject
            {
                ["details"] = Clip(a.Details),
                ["state"] = Clip(a.State),
                ["assets"] = new JsonObject { ["large_image"] = "logo", ["large_text"] = Clip(a.LargeText ?? AppInfo.Name) },
                ["instance"] = false
            };
            if (a.Start is { } start) obj["timestamps"] = new JsonObject { ["start"] = start.ToUnixTimeSeconds() };
            if (a.ButtonLabel != null && a.ButtonUrl != null)
                obj["buttons"] = new JsonArray(new JsonObject { ["label"] = Clip(a.ButtonLabel, 32), ["url"] = a.ButtonUrl });
            activity = obj;
        }
        return new JsonObject
        {
            ["cmd"] = "SET_ACTIVITY",
            ["args"] = new JsonObject { ["pid"] = Environment.ProcessId, ["activity"] = activity },
            ["nonce"] = Interlocked.Increment(ref _nonce).ToString()
        };
    }

    static string Clip(string s, int max = 128)
    {
        s = s.Trim();
        if (s.Length < 2) s = s.PadRight(2, ' ');
        return s.Length > max ? s[..(max - 1)] + "…" : s;
    }

    static async Task<Stream?> ConnectAsync(CancellationToken ct)
    {
        for (var i = 0; i < 10; i++)
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    var pipe = new NamedPipeClientStream(".", "discord-ipc-" + i, PipeDirection.InOut, PipeOptions.Asynchronous);
                    try
                    {
                        await pipe.ConnectAsync(300, ct);
                        return pipe;
                    }
                    catch (Exception)
                    {
                        await pipe.DisposeAsync();
                    }
                }
                else
                {
                    foreach (var dir in new[] { Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"), Environment.GetEnvironmentVariable("TMPDIR"), "/tmp" })
                    {
                        if (string.IsNullOrEmpty(dir)) continue;
                        var path = Path.Combine(dir, "discord-ipc-" + i);
                        if (!File.Exists(path)) continue;
                        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                        await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), ct);
                        return new NetworkStream(socket, true);
                    }
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
            }
        }
        return null;
    }

    static async Task WriteAsync(Stream stream, int op, JsonObject payload)
    {
        var body = Encoding.UTF8.GetBytes(payload.ToJsonString());
        var frame = new byte[8 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, op);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), body.Length);
        body.CopyTo(frame, 8);
        await stream.WriteAsync(frame);
        await stream.FlushAsync();
    }

    static async Task<JsonNode?> ReadAsync(Stream stream)
    {
        var header = new byte[8];
        await stream.ReadExactlyAsync(header);
        var op = BinaryPrimitives.ReadInt32LittleEndian(header);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
        if (length is < 0 or > 1 << 20) throw new IOException("discord frame");
        var body = new byte[length];
        await stream.ReadExactlyAsync(body);
        if (op == 2) throw new IOException("discord closed");
        return JsonNode.Parse(body);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _signal.Release();
    }
}
