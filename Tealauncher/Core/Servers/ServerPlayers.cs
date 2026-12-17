using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Tealauncher.Core.Servers;

public enum ServerList
{
    Whitelist,
    Ops,
    BannedPlayers,
    BannedIps
}

public sealed record ListEntry(string Key, string? Uuid, string Detail);

public sealed record ItemStack(string Id, int Count, int Slot)
{
    public string ShortId => Id.Contains(':') ? Id[(Id.IndexOf(':') + 1)..] : Id;
}

public sealed record PlayerStats(long PlayTicks, long PlayerKills, long Deaths, long MobKills, long Mined, long Used, long WalkCm, long SprintCm, long FallCm, long TotalCm);

public sealed class PlayerDetails
{
    public double Health { get; init; }
    public double MaxHealth { get; init; } = 20;
    public int Food { get; init; }
    public int Level { get; init; }
    public double XpProgress { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    public double Z { get; init; }
    public string Dimension { get; init; } = "minecraft:overworld";
    public int GameMode { get; init; }
    public Dictionary<int, ItemStack> Inventory { get; init; } = [];
    public Dictionary<string, ItemStack> Equipment { get; init; } = [];
}

public static class ServerPlayers
{
    static string FileName(ServerList list) => list switch
    {
        ServerList.Whitelist => "whitelist.json",
        ServerList.Ops => "ops.json",
        ServerList.BannedPlayers => "banned-players.json",
        _ => "banned-ips.json"
    };

    static JsonArray ReadArray(string path)
    {
        try
        {
            if (!File.Exists(path)) return [];
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonNode.Parse(s) as JsonArray ?? [];
        }
        catch (Exception)
        {
            return [];
        }
    }

    public static List<ListEntry> Read(ServerInstance server, ServerList list) =>
        ReadArray(Path.Combine(server.GameDir, FileName(list))).OfType<JsonObject>().Select(o => list switch
        {
            ServerList.BannedIps => new ListEntry(o.Str("ip") ?? "", null, o.Str("reason") ?? ""),
            ServerList.BannedPlayers => new ListEntry(o.Str("name") ?? "", o.Str("uuid"), o.Str("reason") ?? ""),
            ServerList.Ops => new ListEntry(o.Str("name") ?? "", o.Str("uuid"), "level " + o.Long("level")),
            _ => new ListEntry(o.Str("name") ?? "", o.Str("uuid"), "")
        }).Where(e => e.Key.Length > 0).ToList();

    public static bool Contains(ServerInstance server, ServerList list, string name) =>
        Read(server, list).Any(e => string.Equals(e.Key, name, StringComparison.OrdinalIgnoreCase));

    public static string OfflineUuid(string name)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + name));
        hash[6] = (byte)(hash[6] & 0x0f | 0x30);
        hash[8] = (byte)(hash[8] & 0x3f | 0x80);
        var hex = Convert.ToHexStringLower(hash);
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }

    public static string? CachedUuid(ServerInstance server, string name) =>
        ReadArray(Path.Combine(server.GameDir, "usercache.json")).OfType<JsonObject>()
            .FirstOrDefault(o => string.Equals(o.Str("name"), name, StringComparison.OrdinalIgnoreCase)).Str("uuid");

    public static async Task<string> ResolveUuidAsync(ServerInstance server, string name, CancellationToken ct)
    {
        if (CachedUuid(server, name) is { } cached) return cached;
        if (!server.Config.OnlineMode) return OfflineUuid(name);
        var json = await Net.GetJsonAsync("https://api.mojang.com/users/profiles/minecraft/" + Uri.EscapeDataString(name), ct);
        var id = json.Str("id") ?? throw new InvalidOperationException(Loc.T("server_players_unknownName", name));
        return $"{id[..8]}-{id[8..12]}-{id[12..16]}-{id[16..20]}-{id[20..]}";
    }

    public static async Task EditFileAsync(ServerInstance server, ServerList list, string key, bool add, CancellationToken ct)
    {
        var path = Path.Combine(server.GameDir, FileName(list));
        var arr = ReadArray(path);
        var field = list == ServerList.BannedIps ? "ip" : "name";
        foreach (var existing in arr.OfType<JsonObject>().Where(o => string.Equals(o.Str(field), key, StringComparison.OrdinalIgnoreCase)).ToList())
            arr.Remove(existing);
        if (add)
        {
            var entry = new JsonObject();
            if (list == ServerList.BannedIps) entry["ip"] = key;
            else
            {
                entry["uuid"] = await ResolveUuidAsync(server, key, ct);
                entry["name"] = key;
            }
            if (list == ServerList.Ops)
            {
                entry["level"] = 4;
                entry["bypassesPlayerLimit"] = false;
            }
            if (list is ServerList.BannedPlayers or ServerList.BannedIps)
            {
                var now = DateTimeOffset.Now;
                entry["created"] = now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + " " + (now.Offset < TimeSpan.Zero ? "-" : "+") + now.Offset.ToString("hhmm", System.Globalization.CultureInfo.InvariantCulture);
                entry["source"] = "Tealauncher";
                entry["expires"] = "forever";
                entry["reason"] = "Banned by an operator.";
            }
            arr.Add(entry);
        }
        Directory.CreateDirectory(server.GameDir);
        await File.WriteAllTextAsync(path, arr.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }), ct);
    }

    public static string Command(ServerList list, string key, bool add) => list switch
    {
        ServerList.Whitelist => add ? $"whitelist add {key}" : $"whitelist remove {key}",
        ServerList.Ops => add ? $"op {key}" : $"deop {key}",
        ServerList.BannedPlayers => add ? $"ban {key}" : $"pardon {key}",
        _ => add ? $"ban-ip {key}" : $"pardon-ip {key}"
    };

    public static string WorldDir(ServerInstance server)
    {
        var level = "world";
        var props = Path.Combine(server.GameDir, "server.properties");
        if (File.Exists(props))
            foreach (var line in File.ReadAllLines(props))
                if (line.StartsWith("level-name=", StringComparison.Ordinal) && line.Length > 11) level = line[11..].Trim();
        return SafePaths.Combine(server.GameDir, level) ?? Path.Combine(server.GameDir, "world");
    }

    public static List<string> KnownPlayers(ServerInstance server)
    {
        var names = ReadArray(Path.Combine(server.GameDir, "usercache.json")).OfType<JsonObject>().Select(o => o.Str("name")).OfType<string>();
        return names.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static PlayerDetails? FromSnbt(string message)
    {
        var start = message.IndexOf('{');
        if (start < 0) return null;
        return FromMap(Nbt.ParseSnbt(message[start..]));
    }

    public static PlayerDetails? FromFile(ServerInstance server, string uuid) =>
        FromMap(Nbt.ReadFile(Path.Combine(WorldDir(server), "playerdata", uuid + ".dat")));

    static ItemStack? Stack(Dictionary<string, object?>? m, int slot)
    {
        if (m?.Text("id") is not { } id) return null;
        var count = (int)(m.Num("count", -1) is var c && c >= 0 ? c : m.Num("Count", 1));
        return new ItemStack(id, count, slot);
    }

    static PlayerDetails? FromMap(Dictionary<string, object?>? m)
    {
        if (m == null) return null;
        var pos = m.Items("Pos");
        double P(int i) => pos != null && pos.Count > i && pos[i] is double d ? d : 0;
        var inventory = new Dictionary<int, ItemStack>();
        var equipment = new Dictionary<string, ItemStack>();
        foreach (var item in m.Items("Inventory") ?? [])
        {
            if (item is not Dictionary<string, object?> im) continue;
            var slot = (int)im.Num("Slot", -1);
            if (Stack(im, slot) is not { } stack) continue;
            switch (slot)
            {
                case 100: equipment["feet"] = stack; break;
                case 101: equipment["legs"] = stack; break;
                case 102: equipment["chest"] = stack; break;
                case 103: equipment["head"] = stack; break;
                case -106: equipment["offhand"] = stack; break;
                default:
                    if (slot is >= 0 and < 36) inventory[slot] = stack;
                    break;
            }
        }
        if (m.Map("equipment") is { } eq)
            foreach (var (k, v) in eq)
                if (Stack(v as Dictionary<string, object?>, -1) is { } stack) equipment[k] = stack;
        var maxHealth = 20d;
        foreach (var a in m.Items("attributes") ?? m.Items("Attributes") ?? [])
            if (a is Dictionary<string, object?> am && (am.Text("id") ?? am.Text("Name")) is "minecraft:max_health" or "minecraft:generic.max_health" or "generic.maxHealth")
                maxHealth = am.Num("base", am.Num("Base", 20));
        return new PlayerDetails
        {
            Health = m.Num("Health", 20),
            MaxHealth = maxHealth,
            Food = (int)m.Num("foodLevel", 20),
            Level = (int)m.Num("XpLevel"),
            XpProgress = m.Num("XpP"),
            X = P(0),
            Y = P(1),
            Z = P(2),
            Dimension = m.Text("Dimension") ?? (m.Num("Dimension") switch { -1 => "minecraft:the_nether", 1 => "minecraft:the_end", _ => "minecraft:overworld" }),
            GameMode = (int)m.Num("playerGameType"),
            Inventory = inventory,
            Equipment = equipment
        };
    }

    public static PlayerStats? Stats(ServerInstance server, string uuid)
    {
        var path = Path.Combine(WorldDir(server), "stats", uuid + ".json");
        if (!File.Exists(path)) return null;
        try
        {
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var root = JsonNode.Parse(s)?["stats"] as JsonObject;
            if (root == null) return null;
            var custom = root["minecraft:custom"] as JsonObject;
            long C(string key) => custom?[key]?.GetValue<long>() ?? 0;
            long Sum(string key) => (root[key] as JsonObject)?.Sum(p => p.Value?.GetValue<long>() ?? 0) ?? 0;
            var walk = C("minecraft:walk_one_cm");
            var sprint = C("minecraft:sprint_one_cm");
            var fall = C("minecraft:fall_one_cm");
            var total = custom?.Where(p => p.Key.EndsWith("_one_cm", StringComparison.Ordinal)).Sum(p => p.Value?.GetValue<long>() ?? 0) ?? 0;
            var play = C("minecraft:play_time");
            if (play == 0) play = C("minecraft:play_one_minute");
            return new PlayerStats(play, C("minecraft:player_kills"), C("minecraft:deaths"), C("minecraft:mob_kills"),
                Sum("minecraft:mined"), Sum("minecraft:used"), walk, sprint, fall, total);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static List<string> DeleteFiles(ServerInstance server, string uuid, bool data, bool stats, bool advancements)
    {
        var world = WorldDir(server);
        var removed = new List<string>();
        void Kill(string path)
        {
            if (!File.Exists(path)) return;
            File.Delete(path);
            removed.Add(Path.GetFileName(path));
        }
        if (data)
        {
            Kill(Path.Combine(world, "playerdata", uuid + ".dat"));
            Kill(Path.Combine(world, "playerdata", uuid + ".dat_old"));
        }
        if (stats) Kill(Path.Combine(world, "stats", uuid + ".json"));
        if (advancements) Kill(Path.Combine(world, "advancements", uuid + ".json"));
        return removed;
    }
}
