namespace Moonlithe;

// Generated from the pinned archive at build time. Only a name crosses the
// worker boundary. Files on disk, settings and subscriptions cannot add actions.
internal sealed record Strategy(string Name, string[] DomainQuic, string[] DiscordVoice,
    string[] DomainTLS, string[]? DiscordMedia, string[]? Youtube, string[]? Googlevideo, string? Zero)
{
    internal IEnumerable<string> Voice(bool stun)
    {
        foreach(string arg in DiscordVoice)
        {
            if(!stun && arg=="--payload=stun")yield break;
            yield return !stun && arg=="--payload=discord_ip_discovery,stun"
                ? "--payload=discord_ip_discovery" : arg;
        }
    }
}

internal static class Strategies
{
    internal const string Auto="Auto", Initial="ALT7";
    static readonly Lazy<Dictionary<string,string[]>> Originals=new(()=>{
        using var resource=typeof(Strategies).Assembly.GetManifestResourceStream("original.json")!;
        return JsonSerializer.Deserialize<Dictionary<string,string[]>>(resource)!;
    });
    internal static string[] Original(string name)=>Originals.Value[Get(name).Name].ToArray();
    static readonly Dictionary<string,Strategy> Catalog=Load();
    static Dictionary<string,Strategy> Load()
    {
        using var resource=typeof(Strategies).Assembly.GetManifestResourceStream("strategies.json")!;
        var list=JsonSerializer.Deserialize<Strategy[]>(resource)!.ToDictionary(s=>s.Name,StringComparer.Ordinal);
        if(list.Count!=24 || !list.ContainsKey(Initial))throw new InvalidDataException("Неполный набор стратегий zapret.");
        return list;
    }
    internal static Strategy Get(string name)
    {
        if(name!=null && Catalog.TryGetValue(name==Auto?Initial:name,out var s))return s;
        throw new InvalidDataException("Неизвестная стратегия zapret.");
    }
    internal static readonly string[] Names=Catalog.Keys.OrderBy(n=>n switch {
        Initial=>0, "GENERAL"=>1, "ALT"=>2,
        _ when n.StartsWith("ALT") && int.TryParse(n.AsSpan(3),out int id)=>2+id,
        _=>100
    }).ThenBy(n=>n,StringComparer.Ordinal).ToArray();
}
