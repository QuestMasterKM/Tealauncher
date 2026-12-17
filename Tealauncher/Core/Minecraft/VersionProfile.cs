using System.Text.Json.Nodes;

namespace Tealauncher.Core.Minecraft;

public sealed class VersionProfile
{
    public required string Id { get; init; }
    public required string BaseVersionId { get; init; }
    public string MainClass { get; private set; } = "";
    public string Type { get; private set; } = "release";
    public string? AssetsId { get; private set; }
    public JsonObject? AssetIndex { get; private set; }
    public JsonObject? ClientDownload { get; private set; }
    public JsonObject? Logging { get; private set; }
    public string? MinecraftArguments { get; private set; }
    public string? JavaComponent { get; private set; }
    public int JavaMajor { get; private set; }
    public List<JsonObject> Libraries { get; } = [];
    public List<JsonNode> GameArguments { get; } = [];
    public List<JsonNode> JvmArguments { get; } = [];

    public static string JsonPath(string id) => Path.Combine(AppPaths.Versions, id, id + ".json");
    public static string JarPath(string id) => Path.Combine(AppPaths.Versions, id, id + ".jar");

    public static VersionProfile Load(string id)
    {
        var chain = new List<JsonObject>();
        string? current = id;
        while (current != null)
        {
            if (chain.Count > 8) throw new InvalidDataException("inheritsFrom loop: " + id);
            var path = JsonPath(current);
            if (!File.Exists(path)) throw new FileNotFoundException(Loc.T("error.versionNotInstalled", current), path);
            var obj = JsonUtil.ReadObject(path);
            chain.Add(obj);
            current = obj.Str("inheritsFrom");
        }
        chain.Reverse();

        var profile = new VersionProfile { Id = id, BaseVersionId = chain[0].Str("id") ?? id };
        foreach (var obj in chain) profile.Apply(obj);
        return profile;
    }

    void Apply(JsonObject obj)
    {
        if (obj.Str("mainClass") is { } mainClass) MainClass = mainClass;
        if (obj.Str("type") is { } type) Type = type;
        if (obj.Str("assets") is { } assets) AssetsId = assets;
        if (obj.Obj("assetIndex") is { } assetIndex) AssetIndex = assetIndex;
        if (obj.Obj("downloads")?.Obj("client") is { } client) ClientDownload = client;
        if (obj.Obj("logging")?.Obj("client") is { } logging) Logging = logging;
        if (obj.Str("minecraftArguments") is { } mcArgs) MinecraftArguments = mcArgs;
        if (obj.Obj("javaVersion") is { } java)
        {
            JavaComponent = java.Str("component") ?? JavaComponent;
            var major = (int)java.Long("majorVersion");
            if (major > 0) JavaMajor = major;
        }
        if (obj.Obj("arguments") is { } args)
        {
            foreach (var a in args.Arr("game") ?? []) if (a != null) GameArguments.Add(a.DeepClone());
            foreach (var a in args.Arr("jvm") ?? []) if (a != null) JvmArguments.Add(a.DeepClone());
        }

        var childLibs = (obj.Arr("libraries") ?? []).OfType<JsonObject>().Select(l => (JsonObject)l.DeepClone()).ToList();
        if (childLibs.Count == 0) return;
        var childKeys = childLibs.Select(l => l.Str("name")).Where(n => n != null).Select(n => Maven.Key(n!)).ToHashSet();
        var merged = new List<JsonObject>(childLibs);
        merged.AddRange(Libraries.Where(l => l.Str("name") is not { } n || !childKeys.Contains(Maven.Key(n))));
        Libraries.Clear();
        Libraries.AddRange(merged);
    }
}
