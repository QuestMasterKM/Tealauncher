using System.IO.Compression;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Tealauncher.Core.Content;

public sealed class LocalMeta
{
    public string? Name { get; set; }
    public string? Version { get; set; }
    public string? Authors { get; set; }
    public string? Description { get; set; }
    public byte[]? Icon { get; set; }
}

public static partial class LocalContent
{
    public static LocalMeta ReadMod(string path)
    {
        var meta = new LocalMeta();
        try
        {
            using var zip = ZipFile.OpenRead(path);
            if (Text(zip, "fabric.mod.json") is { } fabric && Parse(fabric) is JsonObject f)
            {
                meta.Name = f.Str("name") ?? f.Str("id");
                meta.Version = f.Str("version");
                meta.Description = f.Str("description");
                meta.Authors = People(f["authors"]);
                meta.Icon = Bytes(zip, IconPath(f["icon"]));
            }
            else if (Text(zip, "quilt.mod.json") is { } quilt && Parse(quilt)?["quilt_loader"] is JsonObject q)
            {
                var m = q.Obj("metadata");
                meta.Name = m.Str("name") ?? q.Str("id");
                meta.Version = q.Str("version");
                meta.Description = m.Str("description");
                meta.Authors = m?["contributors"] is JsonObject c ? string.Join(", ", c.Select(kv => kv.Key)) : null;
                meta.Icon = Bytes(zip, IconPath(m?["icon"]));
            }
            else if ((Text(zip, "META-INF/neoforge.mods.toml") ?? Text(zip, "META-INF/mods.toml")) is { } toml)
            {
                var mods = toml.IndexOf("[[mods]]", StringComparison.Ordinal);
                var section = mods >= 0 ? toml[mods..] : toml;
                var next = section.IndexOf("[[", 8, StringComparison.Ordinal);
                if (next > 0) section = section[..next];
                meta.Name = TomlValue(section, "displayName") ?? TomlValue(section, "modId");
                meta.Version = TomlValue(section, "version");
                meta.Authors = TomlValue(section, "authors") ?? TomlValue(toml, "authors");
                meta.Description = TomlValue(section, "description");
                if (meta.Version?.Contains("${") == true)
                    meta.Version = ManifestVersion(zip) ?? meta.Version;
                var logo = TomlValue(section, "logoFile") ?? TomlValue(toml, "logoFile");
                meta.Icon = Bytes(zip, logo);
            }
            else if (Text(zip, "mcmod.info") is { } info && Parse(info) is { } node)
            {
                var m = node is JsonArray arr ? arr.FirstOrDefault() : node["modList"] is JsonArray list ? list.FirstOrDefault() : node;
                meta.Name = m.Str("name") ?? m.Str("modid");
                meta.Version = m.Str("version");
                meta.Description = m.Str("description");
                meta.Authors = People(m?["authorList"] ?? m?["authors"]);
                meta.Icon = Bytes(zip, m.Str("logoFile"));
            }
            meta.Icon ??= Bytes(zip, "pack.png") ?? Bytes(zip, "icon.png");
        }
        catch (Exception)
        {
        }
        return meta;
    }

    public static LocalMeta ReadPack(string path)
    {
        var meta = new LocalMeta();
        try
        {
            if (Directory.Exists(path))
            {
                var png = Path.Combine(path, "pack.png");
                if (File.Exists(png)) meta.Icon = File.ReadAllBytes(png);
                var mcmeta = Path.Combine(path, "pack.mcmeta");
                if (File.Exists(mcmeta)) meta.Description = PackDescription(File.ReadAllText(mcmeta));
            }
            else if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".zip.disabled", StringComparison.OrdinalIgnoreCase))
            {
                using var zip = ZipFile.OpenRead(path);
                meta.Icon = Bytes(zip, "pack.png");
                if (Text(zip, "pack.mcmeta") is { } mcmeta) meta.Description = PackDescription(mcmeta);
            }
        }
        catch (Exception)
        {
        }
        return meta;
    }

    public sealed record WorldInfo(string Name, int GameType, bool Hardcore, DateTime? LastPlayed, string? Version);

    public static WorldInfo? ReadWorld(string dir)
    {
        var file = Path.Combine(dir, "level.dat");
        if (!File.Exists(file)) return null;
        try
        {
            using var stream = new GZipStream(File.OpenRead(file), CompressionMode.Decompress);
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            ms.Position = 0;
            var root = Nbt.Read(ms);
            if (root["Data"] is not NbtCompound data) return null;
            var lastPlayed = data["LastPlayed"] is NbtValue { Value: long ms2 } && ms2 > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(ms2).LocalDateTime : (DateTime?)null;
            var version = data["Version"] is NbtCompound v ? v.GetString("Name") : null;
            return new WorldInfo(
                data.GetString("LevelName") ?? Path.GetFileName(dir),
                data["GameType"] is NbtValue { Value: int gt } ? gt : 0,
                data["hardcore"] is NbtValue { Value: byte hc } && hc != 0,
                lastPlayed,
                version);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static long DirectorySize(string dir)
    {
        try
        {
            return new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    public sealed record PingResult(int Online, int Max, string Motd, string? Version, byte[]? Favicon, long Ping);

    public static async Task<PingResult?> PingAsync(string address, CancellationToken ct)
    {
        var (host, port) = SplitAddress(address);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, timeout.Token);
            var stream = client.GetStream();
            var handshake = new MemoryStream();
            WriteVarInt(handshake, 0);
            WriteVarInt(handshake, 767);
            var hostBytes = Encoding.UTF8.GetBytes(host);
            WriteVarInt(handshake, hostBytes.Length);
            handshake.Write(hostBytes);
            handshake.WriteByte((byte)(port >> 8));
            handshake.WriteByte((byte)port);
            WriteVarInt(handshake, 1);
            await SendPacket(stream, handshake.ToArray(), timeout.Token);
            await SendPacket(stream, [0], timeout.Token);
            await ReadVarInt(stream, timeout.Token);
            await ReadVarInt(stream, timeout.Token);
            var len = await ReadVarInt(stream, timeout.Token);
            var buf = new byte[len];
            await stream.ReadExactlyAsync(buf, timeout.Token);
            var json = JsonNode.Parse(Encoding.UTF8.GetString(buf));

            var pingPacket = new MemoryStream();
            WriteVarInt(pingPacket, 1);
            pingPacket.Write(new byte[8]);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            long ping = -1;
            try
            {
                await SendPacket(stream, pingPacket.ToArray(), timeout.Token);
                await ReadVarInt(stream, timeout.Token);
                ping = sw.ElapsedMilliseconds;
            }
            catch (Exception)
            {
            }

            var players = json.Obj("players");
            byte[]? favicon = null;
            if (json.Str("favicon") is { } fav && fav.IndexOf("base64,", StringComparison.Ordinal) is var i and >= 0)
                favicon = Convert.FromBase64String(fav[(i + 7)..].Replace("\n", ""));
            return new PingResult(
                (int)(players?["online"]?.GetValue<long>() ?? 0),
                (int)(players?["max"]?.GetValue<long>() ?? 0),
                ChatText(json?["description"]),
                json.Obj("version").Str("name"),
                favicon,
                ping);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static (string Host, int Port) SplitAddress(string address)
    {
        address = address.Trim();
        var colon = address.LastIndexOf(':');
        if (colon > 0 && !address.EndsWith(']') && int.TryParse(address[(colon + 1)..], out var p)) return (address[..colon].Trim('[', ']'), p);
        return (address.Trim('[', ']'), 25565);
    }

    static string ChatText(JsonNode? node)
    {
        if (node == null) return "";
        if (node is JsonValue v) return StripFormatting(v.ToString());
        if (node is JsonArray arr) return string.Concat(arr.Select(ChatText));
        var sb = new StringBuilder(node.Str("text") ?? "");
        if (node["extra"] is JsonArray extra) foreach (var e in extra) sb.Append(ChatText(e));
        return StripFormatting(sb.ToString());
    }

    static string StripFormatting(string s) => FormattingRegex().Replace(s, "");

    [GeneratedRegex("§.")]
    private static partial Regex FormattingRegex();

    static async Task SendPacket(NetworkStream stream, byte[] data, CancellationToken ct)
    {
        var ms = new MemoryStream();
        WriteVarInt(ms, data.Length);
        ms.Write(data);
        await stream.WriteAsync(ms.ToArray(), ct);
    }

    static void WriteVarInt(Stream s, int value)
    {
        var v = (uint)value;
        while (true)
        {
            if ((v & ~0x7Fu) == 0)
            {
                s.WriteByte((byte)v);
                return;
            }
            s.WriteByte((byte)((v & 0x7F) | 0x80));
            v >>= 7;
        }
    }

    static async Task<int> ReadVarInt(NetworkStream s, CancellationToken ct)
    {
        int value = 0, shift = 0;
        var b = new byte[1];
        while (true)
        {
            await s.ReadExactlyAsync(b, ct);
            value |= (b[0] & 0x7F) << shift;
            if ((b[0] & 0x80) == 0) return value;
            shift += 7;
            if (shift > 35) throw new InvalidDataException("VarInt too big");
        }
    }

    static string? Text(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name);
        if (entry == null || entry.Length > 1024 * 1024) return null;
        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd();
    }

    static byte[]? Bytes(ZipArchive zip, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var entry = zip.GetEntry(name.TrimStart('/', '.').TrimStart('/'));
        if (entry == null || entry.Length > 4 * 1024 * 1024) return null;
        using var s = entry.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    static JsonNode? Parse(string json)
    {
        try
        {
            return JsonNode.Parse(json, documentOptions: new System.Text.Json.JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = System.Text.Json.JsonCommentHandling.Skip });
        }
        catch (Exception)
        {
            return null;
        }
    }

    static string? IconPath(JsonNode? icon)
    {
        if (icon is JsonValue v && v.TryGetValue<string>(out var s)) return s;
        if (icon is JsonObject o) return o.OrderByDescending(kv => int.TryParse(kv.Key, out var size) ? Math.Min(size, 128) : 0).Select(kv => kv.Value?.ToString()).FirstOrDefault();
        return null;
    }

    static string? People(JsonNode? node)
    {
        if (node is JsonArray arr)
        {
            var names = arr.Select(a => a is JsonObject o ? o.Str("name") : a is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).OfType<string>().ToList();
            return names.Count > 0 ? string.Join(", ", names) : null;
        }
        return node is JsonValue value && value.TryGetValue<string>(out var single) ? single : null;
    }

    static string? TomlValue(string toml, string key)
    {
        var m = Regex.Match(toml, @"(?m)^\s*" + Regex.Escape(key) + @"\s*=\s*(?:""""""(?<v>[\s\S]*?)""""""|""(?<v>(?:[^""\\]|\\.)*)""|'(?<v>[^']*)'|\[(?<v>[^\]]*)\])");
        if (!m.Success) return null;
        var value = m.Groups["v"].Value.Trim();
        if (m.Value.TrimEnd().EndsWith(']')) value = string.Join(", ", Regex.Matches(value, @"""([^""]*)""").Select(x => x.Groups[1].Value));
        return value.Length == 0 ? null : value;
    }

    static string? ManifestVersion(ZipArchive zip)
    {
        var mf = Text(zip, "META-INF/MANIFEST.MF");
        var m = mf == null ? null : Regex.Match(mf, @"(?m)^Implementation-Version:\s*(.+)$");
        return m is { Success: true } ? m.Groups[1].Value.Trim() : null;
    }

    static string? PackDescription(string mcmeta)
    {
        var node = Parse(mcmeta)?["pack"]?["description"];
        var text = ChatText(node);
        return text.Length == 0 ? null : text;
    }
}
