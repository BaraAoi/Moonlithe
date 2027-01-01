using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Moonlithe;

[JsonConverter(typeof(JsonStringEnumConverter<Route>))]
public enum Route { Direct, Dpi, Vpn }

public sealed class Rule
{
    public string Name { get; set; } = "";
    public string[] Domains { get; set; } = [];
    public string[] Apps { get; set; } = [];
    public Route Mode { get; set; }
    public string[] Addresses { get; set; } = [];
    public string Strategy {get;set;}=Strategies.Auto;
    public string ServerId {get;set;}="";
    public bool GentleDpi {get;set;}

    internal Rule CheckedCopy()
    {
        Strategies.Get(Strategy);
        if(ServerId==null || ServerId!="" && !Regex.IsMatch(ServerId,@"\A[A-F0-9]{64}\z"))
            throw new InvalidDataException("Некорректный выбор сервера.");
        var copy=Create(Name,string.Join("\n",Targets()),Mode);
        copy.Strategy=Strategy;copy.ServerId=ServerId;copy.GentleDpi=GentleDpi;
        return copy;
    }

    [JsonIgnore] public string Summary => string.Join("  ·  ", Apps.Concat(Domains).Concat(Addresses).Take(2))
        + (Apps.Length + Domains.Length + Addresses.Length > 2 ? $"  +{Apps.Length+Domains.Length+Addresses.Length-2}" : "");

    public static Rule Create(string name, string targets, Route mode)
    {
        if (targets.Length > 16384) throw new InvalidDataException("Слишком длинный список адресов.");
        var domains = new List<string>();
        var apps = new List<string>();
        var addresses = new List<string>();
        foreach (var target in targets.Split(['\r','\n',',',';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !target.Contains("://"))
                apps.Add(NormalizeApp(target));
            else
            {
                var domain = NormalizeHost(target);
                if (IPAddress.TryParse(domain, out _)) addresses.Add(domain);
                else domains.Add(domain);
            }
        }
        var result = new Rule { Name = name.Trim(), Mode = mode, Apps = apps.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            Domains = domains.Distinct().ToArray(), Addresses = addresses.Distinct().ToArray() };
        if (result.Name.Length == 0) result.Name = result.Targets().FirstOrDefault() ?? "";
        if (result.Name.Length is 0 or > 48 || result.Name.Any(char.IsControl))
            throw new InvalidDataException("Введи название до 48 символов или укажи короткий адрес.");
        if (!result.Targets().Any()) throw new InvalidDataException("Добавь домен, IP-адрес или имя программы с .exe.");
        if (!Enum.IsDefined(mode)) throw new InvalidDataException("Неизвестный режим правила.");
        return result;
    }

    public IEnumerable<string> Targets() => Apps.Concat(Domains).Concat(Addresses);

    public static string NormalizeHost(string value)
    {
        var host = value.Trim();
        if (host.StartsWith("*.")) host = host[2..];
        if (host.Length == 0 || host.Length > 2048 || host.Any(char.IsWhiteSpace))
            throw new InvalidDataException("Проверь адрес. Каждая цель вводится с новой строки.");
        if (IPAddress.TryParse(host, out var address)) return address.ToString();
        if (!host.Contains("://")) host = "https://" + host;
        if (!Uri.TryCreate(host, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
            || uri.UserInfo != "" || host.Contains('\\'))
            throw new InvalidDataException("Нужен домен или IP без логина и пароля.");
        string domain;
        try { domain = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(uri.IdnHost.TrimEnd('.')).ToLowerInvariant(); }
        catch (ArgumentException) { throw new InvalidDataException("Некорректное доменное имя."); }
        if (IPAddress.TryParse(domain, out address)) return address.ToString();
        if (domain.Length > 253 || !domain.Contains('.') || domain.Split('.').Any(x => x.Length is 0 or > 63))
            throw new InvalidDataException("Укажи полный домен, например example.org.");
        return domain;
    }

    // The tunnel lets them pass directly whatever the rules say.
    static readonly string[] Own=["ciadpi.exe","sing-box.exe","winws2.exe","xray.exe"];
    // Earlier versions accepted xray.exe. One such rule must not make the whole file of settings unreadable.
    internal bool DropOwn()
    {
        if(Apps==null || !Apps.Contains("xray.exe",StringComparer.OrdinalIgnoreCase))return true;
        Apps=Apps.Where(a=>!Own.Contains(a,StringComparer.OrdinalIgnoreCase)).ToArray();
        return Targets().Any();
    }

    public static string NormalizeApp(string value)
    {
        string file = value.Trim().Trim('"');
        if (file.Contains('\\') && Path.IsPathFullyQualified(file)) file = Path.GetFileName(file);
        // What Windows allows in a name, except the separators of the list of targets.
        if (!Regex.IsMatch(file, @"\A[^\\/:*?""<>|,;\p{C}]{1,120}\.exe\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || file.StartsWith('.') || file.StartsWith(' '))
            throw new InvalidDataException("Проверь имя приложения, например Discord.exe.");
        if (Own.Contains(file,StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("Сетевые компоненты Moonlithe всегда подключаются напрямую.");
        return file;
    }
}

public sealed class Settings
{
    public string PriorityKey {get;set;}="";
    public string[] PriorityStrategies {get;set;}=[];
    public List<Rule> Rules { get; set; } = [];
    public Route Default { get; set; } = Route.Direct;
    public string? Server { get; set; } // DPAPI CurrentUser only
    public bool CloseToTray { get; set; } = true;
    public bool AlternateDpi { get; set; }
    public bool StartHidden { get; set; }
    public bool OriginalZapret {get;set;}
    public string DpiStrategy {get;set;} = Strategies.Auto;
    public bool VoiceStun {get;set;} = true;
    // Nothing goes past the VPN rules while the core is down.
    public bool LeakGuard {get;set;}
    // Take another server when the automatic one stops answering.
    public bool Failover {get;set;} = true;

    const string OldYouTube="youtube.com,youtu.be,googlevideo.com,ytimg.com,youtube-nocookie.com,youtubei.googleapis.com,yt3.ggpht.com,yt3.googleusercontent.com";
    const string OldDiscord="Discord.exe,discord.com,discord.gg,discordapp.com,discordapp.net,discord.media,discordcdn.com,discordstatus.com";
    internal const string YouTube=OldYouTube+",yt4.ggpht.com,jnn-pa.googleapis.com,wide-youtube.l.google.com,youtube-ui.l.google.com,youtubeembeddedplayer.googleapis.com,youtubekids.com,youtube.googleapis.com,yt-video-upload.l.google.com,ytimg.l.google.com";
    internal const string Discord=OldDiscord+",dis.gd,discord-attachments-uploads-prd.storage.googleapis.com,discord.app,discord.co,discord.design,discord.dev,discord.gift,discord.gifts,discord.new,discord.store,discord.status,discord-activities.com,discordactivities.com,discordmerch.com,discordpartygames.com,discordsays.com,discordsez.com";

    // Another zapret release may have other strategies. A name it does not know goes back to automatic.
    internal bool ForgetMissingStrategies()
    {
        bool changed=!Strategies.Known(DpiStrategy);
        if(changed)DpiStrategy=Strategies.Auto;
        foreach(var rule in Rules.Where(r=>!Strategies.Known(r.Strategy))){rule.Strategy=Strategies.Auto;changed=true;}
        return changed;
    }

    // Only expand unchanged 0.1 presets. Preserve the user's modes and separately assigned targets.
    public int PresetVersion {get;set;}
    internal void UpgradePresets()
    {
        if(PresetVersion>=2) return;
        var owned=Rules.SelectMany(x=>x.Targets()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var r in Rules)
        {
            string current=string.Join(",",r.Targets());
            string? updated=(r.Name,current) switch {
                ("YouTube",OldYouTube)=>YouTube, ("Discord",OldDiscord)=>Discord, _=>null
            };
            if(updated!=null) r.Domains=[..r.Domains,..updated.Split(',').Where(owned.Add)];
        }
        PresetVersion=2;
    }

    public static Settings Factory() => new() { PresetVersion=2, Rules = [
        Rule.Create("YouTube",YouTube,Route.Dpi),
        Rule.Create("Discord",Discord,Route.Dpi),
        Rule.Create("Telegram", "Telegram.exe,telegram.org,t.me,telegram.me",Route.Direct),
        Rule.Create("Steam", "steam.exe,steamwebhelper.exe,steampowered.com,steamcommunity.com,steamstatic.com",Route.Direct),
        Rule.Create("Spotify", "Spotify.exe,spotify.com,scdn.co,spotifycdn.com",Route.Direct),
        Rule.Create("ChatGPT", "chatgpt.com,openai.com,oaistatic.com,oaiusercontent.com",Route.Direct)
    ]};

    public Profile Profile(bool includeKeys = true) => new Profile {
        Default = Default, Rules = Rules.ToList(), AlternateDpi = AlternateDpi,
        DpiStrategy=DpiStrategy, VoiceStun=VoiceStun, OriginalZapret=OriginalZapret, LeakGuard=LeakGuard,
        Vpn = includeKeys && Server is not null ? Vault.Open(Server) : null
    }.Validated();
}

public sealed class Profile
{
    public bool OriginalZapret {get;set;}
    public bool LeakGuard {get;set;}
    internal const int MaxPins=256;
    public Dictionary<string,VpnNode> Pins {get;set;}=new();
    internal static string NodeKey(VpnNode node)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(node.SelectionKey)));
    internal void ResolvePins(IEnumerable<VpnNode> nodes)
    {
        Pins.Clear();
        foreach(var key in Rules.Where(r=>r.Mode==Route.Vpn && r.ServerId!="").Select(r=>r.ServerId).Distinct())
        {
            var matches=nodes.Where(n=>NodeKey(n)==key).Take(2).ToArray();
            if(matches.Length!=1)throw new InvalidDataException("У закреплённого сервера нет однозначного совпадения. Выбери сервер заново в правиле.");
            Pins[key]=matches[0];
        }
    }
    public string DpiStrategy {get;set;} = Strategies.Auto;
    public bool VoiceStun {get;set;} = true;
    public Route Default { get; set; }
    public List<Rule> Rules { get; set; } = [];
    public bool AlternateDpi { get; set; }
    public VpnConfig? Vpn { get; set; }
    public VpnNode? Node {get;set;}
    internal Profile Copy()=>JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(this))!;
    public bool Uses(Route mode) => Default==mode || Rules.Any(x => x.Mode==mode);
    public Profile Validated()
    {
        Strategies.Get(DpiStrategy);
        if (!Enum.IsDefined(Default) || Rules.Count>256) throw new InvalidDataException("Допустимо до 256 правил.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var map = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        Rules = Rules.Select(r=>r.CheckedCopy()).ToList();
        if(Pins.Count>MaxPins)throw new InvalidDataException("Слишком много серверов.");
        foreach(var entry in Pins)
        {
            entry.Value.Validate();
            if(NodeKey(entry.Value)!=entry.Key)throw new InvalidDataException("Сервер изменился.");
        }
        foreach(var rule in Rules)
        {
            if (!names.Add(rule.Name)) throw new InvalidDataException($"Название «{rule.Name}» уже занято.");
            foreach(var value in rule.Targets())
            {
                if (!map.TryAdd(value,rule.Name)) throw new InvalidDataException($"«{value}» уже есть в правиле «{map[value]}». Измени это правило.");
                if (map.Count>1500) throw new InvalidDataException("Слишком много адресов. Максимум 1500.");
            }
        }
        if(Node!=null && Vpn!=null)throw new InvalidDataException("Выбери один источник VPN.");
        Vpn?.Validate();
        Node?.Validate();
        return this;
    }

    public IEnumerable<(string Domain,Rule Rule)> Domains() => Rules
        .SelectMany(r => r.Domains.Select(d => (Domain:d,Rule:r))).OrderByDescending(x=>x.Domain.Length);
    public (Route Mode,string Match) Preview(string host, string process)
    {
        var (mode,match,_)=Decide(host,process);return (mode,match);
    }
    // The rule is null for the local network and for the common mode.
    internal (Route Mode,string Match,Rule? Rule) Decide(string host,string process)
    {
        var domain = string.IsNullOrWhiteSpace(host) ? "" : Rule.NormalizeHost(host);
        if (domain == "" && string.IsNullOrWhiteSpace(process)) throw new InvalidDataException("Для проверки введи домен или имя программы.");
        if (IPAddress.TryParse(domain,out var ip) && IsLocal(ip)) return (Route.Direct,"Локальная сеть",null);
        foreach(var item in Domains())
            if (domain==item.Domain || domain.EndsWith("."+item.Domain, StringComparison.OrdinalIgnoreCase))
                return (item.Rule.Mode, item.Rule.Name+" · "+item.Domain,item.Rule);
        foreach(var r in Rules) if (r.Addresses.Contains(domain)) return (r.Mode,r.Name+" · IP",r);
        if (!string.IsNullOrWhiteSpace(process))
        {
            var name = Rule.NormalizeApp(process);
            foreach(var r in Rules) if (r.Apps.Contains(name,StringComparer.OrdinalIgnoreCase)) return (r.Mode,r.Name+" · "+name,r);
        }
        return (Default,"Все остальные подключения",null);
    }

    internal static bool IsLocal(IPAddress address)
    {
        if(address.IsIPv4MappedToIPv6) address=address.MapToIPv4();
        if(IPAddress.IsLoopback(address)|| address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal || address.IsIPv6Multicast) return true;
        var b=address.GetAddressBytes();
        return b.Length==4 && (b[0] is 0 or 10 or 127 or >=224 || b[0]==172 && b[1] is >=16 and <=31
            || b[0]==192 && b[1]==168 || b[0]==169 && b[1]==254);
    }
}

public static class Vault
{
    static readonly byte[] Scope = Encoding.UTF8.GetBytes("Moonlithe:peer:v1");
    public static string Seal(VpnConfig cfg)
    {
        cfg.Validate();
        var data=JsonSerializer.SerializeToUtf8Bytes(cfg);
        try {return Convert.ToBase64String(ProtectedData.Protect(data, Scope, DataProtectionScope.CurrentUser));}
        finally {CryptographicOperations.ZeroMemory(data);}
    }
    public static VpnConfig Open(string encrypted)
    {
        var data=ProtectedData.Unprotect(Convert.FromBase64String(encrypted), Scope, DataProtectionScope.CurrentUser);
        try
        {
            var config=JsonSerializer.Deserialize<VpnConfig>(data) ?? throw new InvalidDataException("Профиль сервера повреждён.");
            config.Validate(); return config;
        }
        finally {CryptographicOperations.ZeroMemory(data);}
    }
    internal static readonly string StablePath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Moonlithe","settings.json");
    public static readonly string DefaultPath=Path.Combine(Path.GetDirectoryName(StablePath)!,"settings-ice-beta.json");
    // Keep the encrypted subscription in the same directory. Beta-only strategies
    // must never be written back to the stable profile.
    internal static Settings ReadBeta(string beta,string stable)
    {
        if(File.Exists(beta))return Read(beta);
        var initial=Read(stable);
        initial.StartHidden=false;
        Save(initial,beta);
        return initial;
    }
    public static Settings Read(string path)
    {
        if (!File.Exists(path)) return Settings.Factory();
        if (new FileInfo(path).Length>2_000_000) throw new InvalidDataException("Слишком большой файл настроек.");
        var s=JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? throw new InvalidDataException("Настройки повреждены.");
        s.ForgetMissingStrategies();
        s.Rules.RemoveAll(r=>!r.DropOwn());
        s.Rules=s.Profile(false).Rules;
        s.UpgradePresets();
        return s;
    }
    public static void Save(Settings s,string path)
    {
        s.Profile(false);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(tmp,JsonSerializer.Serialize(s,new JsonSerializerOptions{WriteIndented=true}),new UTF8Encoding(false));
            File.Move(tmp,path,true);
        }
        finally {if (File.Exists(tmp)) File.Delete(tmp);}
    }
}
