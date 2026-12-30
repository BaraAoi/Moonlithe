using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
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
    internal static async Task<IPAddress[]> Resolve(string host,CancellationToken cancel)
    {
        var addresses=await Dns.GetHostAddressesAsync(Host(host),cancel);
        if(addresses.Length==0 || !addresses.All(Allowed))
            throw new InvalidDataException("Получен локальный адрес. Запрос отменён.");
        return addresses;
    }
}

public sealed class VlessNode
{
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
    [JsonIgnore] public string Transport=>GrpcService==null?"TCP":"gRPC";
    [JsonIgnore] public string Security => PublicKey.Length>0?"REALITY":"TLS";
    [JsonIgnore] public string Caption
    {
        get
        {
            string value=Regex.Replace(Name,@"(?:\ud83c[\udde6-\uddff]){2}","").Trim();
            return value.Length==0?Name:value;
        }
    }
    [JsonIgnore] internal string Identity => $"{Host}:{Port}|{Sni}|{Name}|{Transport}|{GrpcService}";
    // Some subscriptions append a changing traffic counter to the server's display name.
    // Never use the country alone to migrate a manual choice.
    [JsonIgnore] internal string SelectionKey
    {
        get
        {
            string label=Regex.Replace(Name,@"\s+\d+(?:[.,]\d+)?\s*(?:[KMGT]i?B|[КМГТ]Б)?\s*/\s*\d+(?:[.,]\d+)?\s*(?:[KMGT]i?B|[КМГТ]Б)$",
                "",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            return $"{Host}:{Port}|{Sni}|{label}|{Transport}|{GrpcService}|{Security}";
        }
    }

    internal static string Display(string? raw,string fallback)
    {
        if(string.IsNullOrWhiteSpace(raw)||raw.Contains("://")||Regex.IsMatch(raw,@"[\w=+/.-]{28,}"))return fallback;
        var clean=Regex.Replace(raw,@"[\p{Cc}\p{Cf}]"," ").Trim();
        if(clean.Length>72)clean=clean[..72].TrimEnd();
        if(clean.Length>0 && char.IsHighSurrogate(clean[^1]))clean=clean[..^1];
        return clean.Length>0?clean:fallback;
    }

    internal void Validate()
    {
        if(Name!=Display(Name,"Сервер") || Port is <1 or >65535 || !Guid.TryParseExact(Uuid,"D",out var id) || id==Guid.Empty
            || Flow is not ("" or "xtls-rprx-vision"))throw new InvalidDataException("Неверные параметры VLESS.");
        Host=PublicTarget.Host(Host);
        Sni=PublicTarget.Host(Sni);
        if(GrpcService is string service && (service.Length is <1 or >256 ||
            !Regex.IsMatch(service,@"\A[a-zA-Z0-9._/-]+\z") || service.Contains("..") ||
            PublicKey!="" || Flow!=""))
            throw new InvalidDataException("Для gRPC нужен TLS, корректное имя службы и пустой flow.");
        if(Fingerprint is not ("" or "chrome" or "firefox" or "edge" or "android" or "safari" or "ios" or "random" or "randomized" or "360" or "qq"))
            throw new InvalidDataException("Неподдерживаемый тип TLS.");
        if(PublicKey.Length==0)
        {
            if(ShortId.Length!=0)throw new InvalidDataException("Не задан открытый ключ REALITY.");
            return;
        }
        if(!Regex.IsMatch(PublicKey,@"\A[a-zA-Z0-9_-]{43}\z") || !Regex.IsMatch(ShortId,@"\A(?:[a-fA-F0-9]{2}){0,8}\z") || Fingerprint=="")
            throw new InvalidDataException("Проверь параметры REALITY.");
        var key=Convert.FromBase64String(PublicKey.Replace('-','+').Replace('_','/')+"=");
        if(!key.AsSpan().ContainsAnyExcept((byte)0))throw new InvalidDataException("Пустой ключ REALITY.");
    }

    internal object Outbound(string tag="vpn")
    {
        Validate();
        Dictionary<string,object> tls=new() {["enabled"]=true,["server_name"]=Sni};
        if(Fingerprint!="")tls["utls"]=new {enabled=true,fingerprint=Fingerprint};
        if(PublicKey!="")tls["reality"]=new {enabled=true,public_key=PublicKey,short_id=ShortId};
        Dictionary<string,object> outbound=new()
        {
            ["type"]="vless",["tag"]=tag,["server"]=Host,["server_port"]=Port,["uuid"]=Uuid,
            ["flow"]=Flow,["packet_encoding"]="xudp",["tls"]=tls,["domain_resolver"]="plain-doh"
        };
        if(GrpcService!=null)
        {
            tls["alpn"]=new[]{"h2"};
            outbound["transport"]=new {type="grpc",service_name=GrpcService};
        }
        return outbound;
    }

    internal async Task<int?> Latency(CancellationToken cancel)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            var addresses=await PublicTarget.Resolve(Host,limit.Token);
            using var socket=new TcpClient();
            var timer=Stopwatch.StartNew();
            await socket.ConnectAsync(addresses,Port,limit.Token);
            return Math.Max(1,(int)timer.ElapsedMilliseconds);
        }
        catch(Exception e) when(e is IOException or SocketException or OperationCanceledException or InvalidDataException)
        { cancel.ThrowIfCancellationRequested(); return null; }
    }
}
