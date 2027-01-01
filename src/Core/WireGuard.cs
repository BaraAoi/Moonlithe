using System.Net;
using System.Net.Sockets;

namespace Moonlithe;

public sealed class VpnConfig
{
    public string Endpoint { get; set; } = "";
    public int Port {get;set;}
    public string[] Address {get;set;}=[];
    public string PrivateKey {get;set;}="";
    public string PublicKey {get;set;}="";
    public string? Psk {get;set;}
    public int KeepAlive {get;set;}=25;
    public int Mtu {get;set;}=1380;
    [JsonIgnore] public bool HasV6 => Address.Any(a=>a.Contains(':'));

    // The gateway in the words of sing-box. Some providers mark packets with three reserved bytes.
    internal object Gateway(string tag,string? reserved=null)
    {
        var peer=new Dictionary<string,object> {
            ["address"]=Endpoint,["port"]=Port,["public_key"]=PublicKey,["persistent_keepalive_interval"]=KeepAlive,
            ["allowed_ips"]=HasV6 ? new[]{"0.0.0.0/0","::/0"} : new[]{"0.0.0.0/0"}
        };
        if(Psk!=null)peer["pre_shared_key"]=Psk;
        if(reserved!=null)peer["reserved"]=reserved.Split(',').Select(int.Parse).ToArray();
        return new {type="wireguard",tag,system=false,address=Address,private_key=PrivateKey,mtu=Mtu,peers=new[]{peer},domain_resolver="plain-doh"};
    }

    public static VpnConfig LoadFile(string filename)
    {
        if (new FileInfo(filename).Length > 32768) throw new InvalidDataException("Профиль больше 32 КБ.");
        return Parse(File.ReadAllText(filename));
    }

    public static VpnConfig Parse(string conf)
    {
        var fields = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        string section="";
        bool hasPeer=false;
        foreach(var raw in conf.TrimStart('\uFEFF').Split('\n'))
        {
            var line=raw.Split('#',2)[0].Trim();
            if (line.Length==0) continue;
            if (line.Equals("[Interface]",StringComparison.OrdinalIgnoreCase) && section=="") { section="local"; continue; }
            if (line.Equals("[Peer]",StringComparison.OrdinalIgnoreCase) && !hasPeer && section=="local")
                { hasPeer=true; section="peer"; continue; }
            var parts=line.Split('=',2,StringSplitOptions.TrimEntries);
            if (parts.Length!=2 || section=="" || parts[1]=="" || !fields.TryAdd(section+parts[0],parts[1]))
                throw new InvalidDataException("Нужен файл WireGuard с одним [Interface] и одним [Peer].");
            if (!(section=="local" ? new[]{"Address","PrivateKey","DNS","MTU","ListenPort"}
                                    : new[]{"PublicKey","PresharedKey","Endpoint","AllowedIPs","PersistentKeepalive"})
                .Contains(parts[0],StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException("Профиль содержит неподдерживаемые параметры или команды. Нужен обычный клиентский WireGuard .conf.");
        }
        string Field(string side,string name) => fields.TryGetValue(side+name,out var value) ? value
            : throw new InvalidDataException("В профиле отсутствует "+name+".");
        string[] List(string name) => name.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        int Option(string name,int fallback) => fields.TryGetValue(name,out var v)
            ? int.TryParse(v,out var n) ? n : throw new InvalidDataException("Проверь числовые параметры профиля.") : fallback;
        var ep=Field("peer","Endpoint");
        int idx=ep.LastIndexOf(':');
        if (idx<=0 || !int.TryParse(ep[(idx+1)..],out var port)) throw new InvalidDataException("Endpoint должен содержать адрес и порт.");
        var allowed = List(Field("peer","AllowedIPs"));
        if (!allowed.Contains("0.0.0.0/0")) throw new InvalidDataException("Нужен интернет-шлюз с AllowedIPs = 0.0.0.0/0. Внутренние профили не поддерживаются.");
        var cfg = new VpnConfig { Address=List(Field("local","Address")).Where(a=>!a.Contains(':')||allowed.Contains("::/0")).ToArray(),
            PrivateKey=Field("local","PrivateKey"), PublicKey=Field("peer","PublicKey"),
            Endpoint=ep[..idx].Trim('[',']'), Port=port, Psk=fields.GetValueOrDefault("peerPresharedKey"),
            Mtu=Option("localMTU",1380),KeepAlive=Option("peerPersistentKeepalive",25) };
        cfg.Validate();
        return cfg;
    }

    public void Validate()
    {
        static void CheckKey(string key)
        {
            Span<byte> data=stackalloc byte[32];
            if (key.Length!=44 || !Convert.TryFromBase64String(key,data,out var length) || length!=32 || !data.ContainsAnyExcept((byte)0))
                throw new InvalidDataException("Неверный ключ WireGuard. Проверь клиентский .conf.");
        }
        CheckKey(PrivateKey); CheckKey(PublicKey);
        if(Psk!=null) CheckKey(Psk);
        if (PrivateKey==PublicKey) throw new InvalidDataException("Клиентский и серверный ключи должны различаться.");
        if(Port is <1 or >65535 || KeepAlive is <0 or >65535 || Mtu is <1280 or >1500)
            throw new InvalidDataException("Проверь порт, PersistentKeepalive и MTU (1280–1500).");
        if (!IPAddress.TryParse(Endpoint,out var ip))
        {
            if (Endpoint.Contains('/')||Endpoint.Contains(':')|| Endpoint.Contains('@') || Endpoint.Contains('#')||Endpoint.Contains('?'))
                throw new InvalidDataException("Укажи адрес сервера без протокола и пути.");
            Endpoint=Rule.NormalizeHost(Endpoint);
        }
        else Endpoint=ip.ToString();
        if (Address.Length is 0 or >2 || !Address.Any(a => !a.Contains(':')))
            throw new InvalidDataException("Нужен внутренний IPv4-адрес клиента.");
        foreach(var a in Address)
        {
            var p=a.Split('/');
            if (p.Length!=2 || !IPAddress.TryParse(p[0],out var addr) || !int.TryParse(p[1],out var bits)
                || bits<1 || bits>(addr.AddressFamily==AddressFamily.InterNetwork ? 32:128))
                throw new InvalidDataException("Формат Address должен быть вроде 10.77.0.2/32.");
        }
    }
}
