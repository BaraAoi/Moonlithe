using System.Net;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;

namespace Moonlithe;

internal static class TunnelGuard
{
    internal static bool IsHapp(string name,string description,OperationalStatus status) =>
        status==OperationalStatus.Up && (name.StartsWith("happ",StringComparison.OrdinalIgnoreCase)
            || description.Contains("Happ Tunnel",StringComparison.OrdinalIgnoreCase));
    internal static bool HappActive() => NetworkInterface.GetAllNetworkInterfaces()
        .Any(n=>IsHapp(n.Name,n.Description,n.OperationalStatus));
    internal static void EnsureAvailable()
    {
        if(HappActive())throw new InvalidOperationException("Сейчас работает туннель Happ. Moonlithe не запускает второй TUN и не меняет подключение. Подписку можно импортировать независимо.");
    }
}

internal static class PublicTarget
{
    internal static bool Allowed(IPAddress ip)
    {
        if(ip.IsIPv4MappedToIPv6)ip=ip.MapToIPv4();
        if(Profile.IsLocal(ip))return false;
        var b=ip.GetAddressBytes();
        if(b.Length==16)return (b[0]&0xe0)==0x20 && !(b[0]==0x20&&b[1]==2);
        return !(b[0]==100 && b[1] is >=64 and <=127 || b[0]==198 && b[1] is 18 or 19
            || b[0]==192 && b[1]==0 && b[2]==0);
    }
    internal static string Host(string host)
    {
        host=host.Trim('[',']');
        if(IPAddress.TryParse(host,out var ip))
        {
            if(!Allowed(ip))throw new InvalidDataException("Нужен публичный адрес сервера.");
            return ip.ToString();
        }
        if(host.Length>253 || !Regex.IsMatch(host,@"^[a-zA-Z0-9.\-\p{L}\p{N}]+$") ||
            host.EndsWith(".local",StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Недопустимый адрес сервера.");
        var normal=Rule.NormalizeHost(host);
        if(IPAddress.TryParse(normal,out var parsed)&&!Allowed(parsed))throw new InvalidDataException("Недопустимый адрес.");
        return normal;
    }
    // 198.18.0.0/15 is never a device on the local network. VPN clients in fake-IP mode
    // answer every name with it and connect to the real address themselves.
    internal static bool Fake(IPAddress ip)
    {
        if(ip.IsIPv4MappedToIPv6)ip=ip.MapToIPv4();
        var b=ip.GetAddressBytes();
        return b.Length==4 && b[0]==198 && b[1] is 18 or 19;
    }
    internal static async Task<IPAddress[]> Resolve(string host,CancellationToken cancel)=>
        Usable(await Dns.GetHostAddressesAsync(Host(host),cancel));
    internal static IPAddress[] Usable(IPAddress[] addresses)
    {
        if(addresses.Any(Fake))return addresses.Where(Fake).ToArray();
        if(addresses.Length==0 || !addresses.All(Allowed))
            throw new InvalidDataException("Получен локальный адрес. Запрос отменён.");
        return addresses;
    }
}

// One server of a subscription. Every field is typed and checked: the JSON of a provider
// never reaches an engine as it is.
public sealed class VpnNode
{
    const JsonIgnoreCondition Skip=JsonIgnoreCondition.WhenWritingDefault;
    public string Name {get;set;}="";
    public string Host {get;set;}="";
    public int Port {get;set;}
    public string Uuid {get;set;}="";
    public string Sni {get;set;}="";
    public string Flow {get;set;}="";
    public string PublicKey {get;set;}="";
    public string ShortId {get;set;}="";
    public string Fingerprint {get;set;}="";
    // Older saved profiles have no service field and always use raw TCP.
    public string? GrpcService {get;set;}
    // Everything below appeared later. An absent field means VLESS over TCP with TLS or REALITY.
    [JsonIgnore(Condition=Skip)] public string? Kind {get;set;}
    [JsonIgnore(Condition=Skip)] public string? Net {get;set;}
    [JsonIgnore(Condition=Skip)] public string? Path {get;set;}
    [JsonIgnore(Condition=Skip)] public string? WebHost {get;set;}
    [JsonIgnore(Condition=Skip)] public string? Alpn {get;set;}
    [JsonIgnore(Condition=Skip)] public bool Plain {get;set;}
    [JsonIgnore(Condition=Skip)] public bool Insecure {get;set;}
    [JsonIgnore(Condition=Skip)] public string? Pin {get;set;}
    [JsonIgnore(Condition=Skip)] public string? User {get;set;}
    [JsonIgnore(Condition=Skip)] public string? Secret {get;set;}
    [JsonIgnore(Condition=Skip)] public string? Cipher {get;set;}
    [JsonIgnore(Condition=Skip)] public int AlterId {get;set;}
    [JsonIgnore(Condition=Skip)] public string? Plugin {get;set;}
    [JsonIgnore(Condition=Skip)] public string? PluginOptions {get;set;}
    [JsonIgnore(Condition=Skip)] public string? Obfs {get;set;}
    [JsonIgnore(Condition=Skip)] public string? Ports {get;set;}
    [JsonIgnore(Condition=Skip)] public string? Congestion {get;set;}
    [JsonIgnore(Condition=Skip)] public string? UdpRelay {get;set;}
    [JsonIgnore(Condition=Skip)] public string? Encryption {get;set;}
    [JsonIgnore(Condition=Skip)] public string? PostQuantum {get;set;}
    [JsonIgnore(Condition=Skip)] public string? Ech {get;set;}
    [JsonIgnore(Condition=Skip)] public string? Mode {get;set;}
    [JsonIgnore(Condition=Skip)] public string? Extra {get;set;}
    [JsonIgnore(Condition=Skip)] public string? Mask {get;set;}
    [JsonIgnore(Condition=Skip)] public bool Fragment {get;set;}
    [JsonIgnore(Condition=Skip)] public bool MultiMode {get;set;}
    // Hysteria 1 tells the server its speed in Mbit/s.
    [JsonIgnore(Condition=Skip)] public int Up {get;set;}
    [JsonIgnore(Condition=Skip)] public int Down {get;set;}
    [JsonIgnore(Condition=Skip)] public VpnConfig? Guard {get;set;}
    [JsonIgnore(Condition=Skip)] public string? Reserved {get;set;}
    // Some providers answer every request with other addresses for the same server.
    // The key of its first appearance keeps the choice and the rules that point to it.
    [JsonIgnore(Condition=Skip)] public string? Anchor {get;set;}

    [JsonIgnore] internal string Type=>Kind??"vless";
    [JsonIgnore] internal string Network=>Net??(GrpcService!=null?"grpc":"tcp");
    [JsonIgnore] public string Protocol=>Type switch {
        "vless"=>"VLESS","vmess"=>"VMess","trojan"=>"Trojan","shadowsocks"=>"Shadowsocks","hysteria2"=>"Hysteria2",
        "tuic"=>"TUIC","anytls"=>"AnyTLS","socks"=>"SOCKS5","hysteria"=>"Hysteria","http"=>"HTTP","wireguard"=>"WireGuard",_=>Type};
    // WireGuard is a network of its own for sing-box, not an outbound connection.
    [JsonIgnore] internal bool IsEndpoint=>Type=="wireguard";
    [JsonIgnore] public string Transport=>Type is "hysteria" or "hysteria2" or "tuic"?"QUIC":Type=="wireguard"?"UDP":Network switch {
        "grpc"=>"gRPC","ws"=>"WebSocket","httpupgrade"=>"HTTPUpgrade","h2"=>"HTTP/2","xhttp"=>"XHTTP","http"=>"HTTP",_=>"TCP"};
    [JsonIgnore] public string Security => PublicKey.Length>0?"REALITY":!Plain?"TLS":
        Type=="wireguard"?"ChaCha20":Encryption!=null?"VLESS Encryption":Type=="shadowsocks"&&!Weak?Cipher!:Type=="vmess"&&!Weak?"AEAD":"Без шифрования";
    // A subscription may contain such servers, but the automatic choice takes them last.
    [JsonIgnore] internal bool Weak=>Insecure && Pin==null || Plain && Type switch {
        "vless"=>Encryption==null,"vmess"=>Cipher is "none" or "zero","shadowsocks"=>Cipher=="none","wireguard"=>false,_=>true};
    [JsonIgnore] internal string Warning=>!Weak?"":Insecure?"Сертификат сервера не проверяется. Так настроил провайдер.":
        "Соединение с сервером не зашифровано. Так настроил провайдер.";
    // sing-box has none of these, and a pinned certificate it knows only by its key. Xray-core carries such servers, see Relay.
    [JsonIgnore] internal bool NeedsRelay=>Encryption!=null||Mask!=null||Network is "xhttp" or "http"||PostQuantum!=null||Ech!=null||Pin!=null||
        Network=="grpc" && (MultiMode||WebHost!=null);

    const string FlagPattern=@"(?:\ud83c[\udde6-\uddff]){2}|\ud83c[\udff3\udff4]\ufe0f?";
    const string Counter=@"\s+\d+(?:[.,]\d+)?\s*(?:[KMGT]i?B|[КМГТ]Б)?\s*/\s*\d+(?:[.,]\d+)?\s*(?:[KMGT]i?B|[КМГТ]Б)$";
    static string WithoutCounter(string name)=>Regex.Replace(name,Counter,"",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    [JsonIgnore] public string Caption
    {
        get
        {
            string value=Regex.Replace(WithoutCounter(Name),FlagPattern,"").Trim().Trim('|','·','-','–','—').Trim();
            return value.Length==0?Name:Regex.Replace(Regex.Replace(value,@"\s*\|\s*","  ·  "),@"(?<! ) {2,}(?![ ·])"," ");
        }
    }
    string Family=>Kind==null?"":Kind+"|";
    [JsonIgnore] internal string Identity => $"{Family}{Host}:{Port}|{Sni}|{Name}|{Transport}|{GrpcService}{Path}";
    // Some subscriptions append a changing traffic counter to the server's display name.
    // Never use the country alone to migrate a manual choice.
    [JsonIgnore] internal string Address=>$"{Family}{Host}:{Port}|{Sni}|{WithoutCounter(Name)}|{Transport}|{GrpcService}{Path}|{Security}";
    [JsonIgnore] internal string SelectionKey=>Anchor??Address;
    // The same server at another address of the provider: the certificate name, port and label did not change.
    [JsonIgnore] internal string Likeness=>$"{Family}{Port}|{(Sni==Host?"":Sni)}|{WithoutCounter(Name)}|{Transport}|{GrpcService}{Path}|{Security}";

    internal static string Display(string? raw,string fallback)
    {
        if(string.IsNullOrWhiteSpace(raw)||raw.Contains("://")||Regex.IsMatch(raw,@"[\w=+/.-]{28,}"))return fallback;
        var clean=Regex.Replace(raw,@"[\p{Cc}\p{Cf}]"," ").Trim();
        if(clean.Length>72)clean=clean[..72].TrimEnd();
        if(clean.Length>0 && char.IsHighSurrogate(clean[^1]))clean=clean[..^1];
        return clean.Length>0?clean:fallback;
    }

    static readonly string[] Ciphers=["none","aes-128-gcm","aes-192-gcm","aes-256-gcm","chacha20-ietf-poly1305","xchacha20-ietf-poly1305",
        "2022-blake3-aes-128-gcm","2022-blake3-aes-256-gcm","2022-blake3-chacha20-poly1305"];
    static bool Text(string? value,int limit)=>value==null || value.Length>0 && value.Length<=limit && !value.Any(char.IsControl);
    static bool Like(string? value,string pattern)=>value==null || Regex.IsMatch(value,@"\A(?:"+pattern+@")\z");
    static void Need(bool ok,string message="Неверные параметры сервера."){if(!ok)throw new InvalidDataException(message);}

    internal void Validate()
    {
        Need(Name==Display(Name,"Сервер") && Port is >=1 and <=65535);
        Need(Type is "vless" or "vmess" or "trojan" or "shadowsocks" or "hysteria2" or "tuic" or "anytls" or "socks"
            or "hysteria" or "http" or "wireguard","Неизвестный протокол.");
        Need(Kind!="vless");
        bool id=Type is "vless" or "vmess" or "tuic",quic=Type is "hysteria" or "hysteria2" or "tuic",web=Type is "vless" or "vmess" or "trojan";
        Need(id?Guid.TryParseExact(Uuid,"D",out var guid) && guid!=Guid.Empty:Uuid=="");
        Need(Flow is "" || Flow=="xtls-rprx-vision" && Type=="vless" && Network=="tcp");
        Host=PublicTarget.Host(Host);
        Need(Plain==(Sni==""));
        if(!Plain)Sni=PublicTarget.Host(Sni);
        Need(Text(Secret,1024) && Text(User,256) && Text(Obfs,256) && Text(WebHost,256) && Text(PluginOptions,512) && Text(Anchor,700));
        Need((Type is "trojan" or "shadowsocks" or "hysteria2" or "anytls")?Secret!=null:(Type is "tuic" or "socks" or "hysteria" or "http")||Secret==null);
        Need(User==null || Type is "socks" or "http");
        Need((Type=="hysteria"?Up is >=1 and <=100000 && Down is >=1 and <=100000:Up==0 && Down==0) && (Obfs==null || Type is "hysteria" or "hysteria2"));
        Need((Guard!=null)==(Type=="wireguard") && Like(Reserved,@"\d{1,3},\d{1,3},\d{1,3}") && (Reserved==null || Guard!=null && Reserved.Split(',').All(b=>int.Parse(b)<256)));
        if(Guard!=null){Guard.Endpoint=Host;Guard.Port=Port;Guard.Validate();}
        Need(Network is "tcp" || web);
        Need(Network is "tcp" or "grpc" or "ws" or "httpupgrade" or "h2" or "xhttp" or "http","Неизвестный транспорт.");
        Need(Path==null || Path.StartsWith('/') && Text(Path,1024));
        Need((GrpcService!=null)==(Network=="grpc"));
        if(GrpcService is string service)
            Need(service.Length<=256 && Regex.IsMatch(service,@"\A[a-zA-Z0-9._/-]*\z") && !service.Contains("..") && Flow=="",
                "Для gRPC нужны корректное имя службы и пустой flow.");
        Need(Alpn==null || Alpn.Split(',').All(x=>x is "h3" or "h2" or "http/1.1" || x=="hysteria" && Type=="hysteria") && (Network!="grpc" || Alpn.Split(',').Contains("h2")));
        Need(Like(Pin,"[a-f0-9]{64}(?:,[a-f0-9]{64}){0,3}") && Like(Ports,@"\d{1,5}:\d{1,5}(?:,\d{1,5}:\d{1,5}){0,15}"));
        Need(Like(Encryption,@"mlkem768x25519plus\.(?:native|xorpub|random)\.[01]rtt(?:\.[A-Za-z0-9_-]{1,2000}){1,12}") && (Encryption?.Length??0)<=6000);
        Need(Encryption==null || Type=="vless");
        Need(Like(PostQuantum,"[A-Za-z0-9_-]{2603}") && Text(Ech,4096) && Text(Extra,4096) && Text(Mask,4096));
        Need(Mode is null or "auto" or "packet-up" or "stream-up" or "stream-one");
        Need(Congestion is null or "cubic" or "new_reno" or "bbr" && UdpRelay is null or "native" or "quic");
        Need(Plugin is null or "obfs-local" or "v2ray-plugin" && (Plugin==null || Type=="shadowsocks"));
        Need(AlterId is >=0 and <=65535 && (AlterId==0 || Type=="vmess"));
        if(Type=="shadowsocks")Need(Ciphers.Contains(Cipher),"Неподдерживаемое шифрование Shadowsocks.");
        else if(Type=="vmess")Need(Cipher is "auto" or "none" or "zero" or "aes-128-gcm" or "chacha20-poly1305");
        else Need(Cipher==null);
        Need(!Plain || Type is "vless" or "vmess" or "shadowsocks" or "socks" or "http" or "wireguard","Этому протоколу нужен TLS.");
        Need(Plain || Type is not ("shadowsocks" or "socks" or "wireguard"));
        Need(!NeedsRelay || web && AlterId==0 && Network!="h2" || Type=="hysteria2" && Mask==null && Ech==null && PostQuantum==null,"Неподдерживаемое сочетание параметров.");
        // Xray-core has no unverified TLS at all, only a pinned certificate.
        Need(!Insecure || PublicKey=="" && !Plain && (Pin!=null || !NeedsRelay),"Неподдерживаемое сочетание параметров.");
        if(Fingerprint is not ("" or "chrome" or "firefox" or "edge" or "android" or "safari" or "ios" or "random" or "randomized" or "360" or "qq") || quic && Fingerprint!="")
            throw new InvalidDataException("Неподдерживаемый тип TLS.");
        if(PublicKey.Length==0)
        {
            if(ShortId.Length!=0||PostQuantum!=null)throw new InvalidDataException("Не задан открытый ключ REALITY.");
            return;
        }
        if(!Regex.IsMatch(PublicKey,@"\A[a-zA-Z0-9_-]{43}\z") || !Regex.IsMatch(ShortId,@"\A(?:[a-fA-F0-9]{2}){0,8}\z") || Fingerprint=="" || Plain || Type is not ("vless" or "trojan" or "vmess"))
            throw new InvalidDataException("Проверь параметры REALITY.");
        var key=Convert.FromBase64String(PublicKey.Replace('-','+').Replace('_','/')+"=");
        if(!key.AsSpan().ContainsAnyExcept((byte)0))throw new InvalidDataException("Пустой ключ REALITY.");
    }

    internal static (object[] Outbounds,object[] Endpoints) Build(IReadOnlyList<VpnNode> nodes,Func<int,string> tag,Relay? relay)
    {
        var all=nodes.Select((n,i)=>(n.IsEndpoint,Item:n.Outbound(tag(i),relay))).ToArray();
        return (all.Where(x=>!x.IsEndpoint).Select(x=>x.Item).ToArray(),all.Where(x=>x.IsEndpoint).Select(x=>x.Item).ToArray());
    }

    internal object Outbound(string tag="vpn",Relay? relay=null)
    {
        Validate();
        if(Guard!=null)return Guard.Gateway(tag,Reserved);
        if(NeedsRelay)return (relay??throw new InvalidDataException("Для этого сервера нужен Xray.")).Outbound(tag,this);
        Dictionary<string,object> outbound=new()
        {
            ["type"]=Type,["tag"]=tag,["server"]=Host,["server_port"]=Port,["domain_resolver"]="plain-doh"
        };
        if(Uuid!="")outbound["uuid"]=Uuid;
        if(Secret!=null)outbound[Type=="hysteria"?"auth_str":"password"]=Secret;
        if(!Plain)
        {
            Dictionary<string,object> tls=new() {["enabled"]=true,["server_name"]=Sni};
            if(Fingerprint!="")tls["utls"]=new {enabled=true,fingerprint=Fingerprint};
            if(PublicKey!="")tls["reality"]=new {enabled=true,public_key=PublicKey,short_id=ShortId};
            if(Insecure)tls["insecure"]=true;
            if(Fragment)tls["fragment"]=true;
            // WebSocket and HTTPUpgrade speak HTTP/1.1 only. sing-box selects it itself.
            string? alpn=Network switch {"grpc" or "h2"=>"h2","tcp"=>Alpn??(Type is "hysteria2" or "tuic"?"h3":null),_=>null};
            if(alpn!=null)tls["alpn"]=alpn.Split(',');
            outbound["tls"]=tls;
        }
        switch(Type)
        {
            case "vless":outbound["flow"]=Flow;outbound["packet_encoding"]="xudp";break;
            case "vmess":outbound["security"]=Cipher!;outbound["alter_id"]=AlterId;outbound["packet_encoding"]="xudp";break;
            case "shadowsocks":
                outbound["method"]=Cipher!;
                if(Plugin!=null){outbound["plugin"]=Plugin;outbound["plugin_opts"]=PluginOptions??"";}
                break;
            case "hysteria2":
                if(Obfs!=null)outbound["obfs"]=new {type="salamander",password=Obfs};
                if(Ports!=null){outbound.Remove("server_port");outbound["server_ports"]=Ports.Split(',');}
                break;
            case "hysteria":
                outbound["up_mbps"]=Up;outbound["down_mbps"]=Down;
                if(Obfs!=null)outbound["obfs"]=Obfs;
                if(Ports!=null){outbound.Remove("server_port");outbound["server_ports"]=Ports.Split(',');}
                break;
            case "http":
                if(User!=null)outbound["username"]=User;
                break;
            case "tuic":
                if(Congestion!=null)outbound["congestion_control"]=Congestion;
                if(UdpRelay!=null)outbound["udp_relay_mode"]=UdpRelay;
                break;
            case "socks":
                outbound["version"]="5";
                if(User!=null)outbound["username"]=User;
                break;
        }
        var headers=WebHost==null?new():new Dictionary<string,string>{["Host"]=WebHost};
        switch(Network)
        {
            case "grpc":outbound["transport"]=new {type="grpc",service_name=GrpcService};break;
            case "h2":outbound["transport"]=new {type="http",host=WebHost==null?[]:new[]{WebHost},path=Path??"/"};break;
            case "httpupgrade":outbound["transport"]=new {type="httpupgrade",host=WebHost??"",path=Path??"/"};break;
            case "ws":
                // Xray links keep the early data size in the path.
                var early=Regex.Match(Path??"/",@"[?&]ed=(\d{1,5})(?=&|$)");
                Dictionary<string,object> ws=new() {["type"]="ws",["path"]=early.Success?Path!.Remove(early.Index,early.Length):Path??"/",["headers"]=headers};
                if(early.Success){ws["max_early_data"]=int.Parse(early.Groups[1].Value);ws["early_data_header_name"]="Sec-WebSocket-Protocol";}
                outbound["transport"]=ws;break;
        }
        return outbound;
    }

}
