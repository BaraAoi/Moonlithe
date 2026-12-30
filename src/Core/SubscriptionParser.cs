using System.Net;
using System.Text.RegularExpressions;

namespace Moonlithe;

// Only map supported outbound fields. Never pass a subscription's JSON, local
// listeners, routes, paths, commands or DNS settings into the privileged process.
internal static class SubscriptionParser
{
    internal const int MaxBytes=2*1024*1024;
    internal const int MaxNodes=256;
    internal const string ProtectedLink="Это специальная ссылка Happ. Нужна обычная HTTPS-ссылка от провайдера или открытый профиль VLESS.";
    internal const string Limit="Провайдер сообщил, что лимит устройств исчерпан. Действующая подписка сохранена.";
    internal const string Device="Провайдер требует идентификатор устройства (HWID). Без него список не выдан.";
    internal const string Unavailable="Нет совместимых серверов. Нужен VLESS по TCP с REALITY или TLS либо gRPC с TLS.";
    static readonly UTF8Encoding Strict=new(false,true);
    static string Decode(string text)
    {
        string normalized=string.Concat(text.Where(c=>!char.IsWhiteSpace(c))).Replace('-','+').Replace('_','/');
        normalized=normalized.PadRight((normalized.Length+3)/4*4,'=');
        try{return Strict.GetString(Convert.FromBase64String(normalized));}
        catch(FormatException){throw new InvalidDataException(Unavailable);}
        catch(DecoderFallbackException){throw new InvalidDataException(Unavailable);}
    }

    internal static string Clean(string raw)
    {
        if(raw.Length>MaxBytes || Encoding.UTF8.GetByteCount(raw)>MaxBytes)
            throw new InvalidDataException("Предел размера подписки — 2 МБ.");
        var text=raw.Trim().TrimStart('\uFEFF').Trim();
        if(text.Length==0)throw new InvalidDataException("Пустая подписка.");
        if(text.StartsWith("happ://",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException(ProtectedLink);
        return text;
    }

    internal static bool IsLink(string input)=>input.StartsWith("https://",StringComparison.OrdinalIgnoreCase);
    internal static Uri Link(string input)
    {
        if(input.Length>4096 || input.Any(c=>char.IsWhiteSpace(c)||char.IsControl(c)) || input.Contains('\\') ||
            !Uri.TryCreate(input,UriKind.Absolute,out var uri) || uri.Scheme!="https" || uri.UserInfo!="" ||
            uri.Port is <1 or >65535 || uri.IsLoopback || uri.Fragment.Contains("hwid",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Нужна HTTPS-ссылка на подписку без логина и пароля.");
        PublicTarget.Host(uri.IdnHost);
        return uri;
    }
    internal static void CheckResponse(int status,Dictionary<string,string> h)
    {
        bool Flag(string key)=>h.TryGetValue(key,out var v) && (v.Trim().Equals("true",StringComparison.OrdinalIgnoreCase)||v.Trim()=="1");
        if(Flag("x-hwid-max-devices-reached")||Flag("x-hwid-limit"))throw new InvalidDataException(Limit);
        if(Flag("x-hwid-not-supported"))throw new InvalidDataException(Device);
        if(status!=200)throw new InvalidDataException(status switch {
            >=300 and <400=>"Сервер перенаправляет запрос. Используй прямую HTTPS-ссылку на подписку.",
            401 or 403=>"Доступ отклонён (HTTP "+status+"). Проверь срок действия и поддержку сторонних клиентов. Причина отказа не указана.",
            404 or 410=>"Провайдер не выдал подписку (HTTP "+status+"). Проверь ссылку и требования к клиенту.",
            429=>"Слишком много запросов. Повтори проверку позже.",
            >=500=>"Провайдер вернул HTTP "+status+". Повтори позже. Это не подтверждает привязку к устройству.",
            _=>"Список серверов недоступен. HTTP "+status+"."});
    }

    static void CheckMessage(string text)
    {
        if(text.Length>2048)return;
        var msg=Uri.UnescapeDataString(text);
        if(msg.Contains("limit of devices reached",StringComparison.OrdinalIgnoreCase)
            || msg.Contains("достигнут лимит устройств",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException(Limit);
        if(msg.Contains("hwid required",StringComparison.OrdinalIgnoreCase) || msg.Contains("hwid not supported",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Device);
    }

    internal static Subscription Parse(string raw,Dictionary<string,string>? headers=null)
    {
        var h=new Dictionary<string,string>(headers??[],StringComparer.OrdinalIgnoreCase);
        CheckResponse(200,h);
        string text=Clean(raw);
        CheckMessage(text);
        if(text.StartsWith('<'))throw new InvalidDataException("Получена веб-страница. Нужна ссылка на данные подписки для стороннего клиента.");
        if(!text.StartsWith('{') && !text.StartsWith('[') && !text.StartsWith('#') && !text.Contains("://"))
            text=Clean(Decode(text));
        CheckMessage(text);
        var nodes=new List<VlessNode>();
        var unique=new HashSet<string>(StringComparer.Ordinal);
        int skipped=0;
        void Accept(Func<VlessNode> parse)
        {
            VlessNode node;
            try {node=parse();node.Validate();}
            catch(Exception e) when(e is InvalidDataException or FormatException or ArgumentException or InvalidOperationException or KeyNotFoundException or OverflowException)
            {skipped++;return;}
            if(!unique.Add(node.Identity)){skipped++;return;}
            if(nodes.Count>=MaxNodes)throw new InvalidDataException("Слишком много серверов. Максимум 256.");
            nodes.Add(node);
        }
        if(text[0] is '{' or '[')
        {
            try
            {
                using var doc=JsonDocument.Parse(text,new JsonDocumentOptions{MaxDepth=48,AllowTrailingCommas=true});
                void ReadOne(JsonElement config)
                {
                    if(config.ValueKind!=JsonValueKind.Object){skipped++;return;}
                    if(config.TryGetProperty("outbounds",out var outs) && outs.ValueKind==JsonValueKind.Array)
                    {
                        var proxies=outs.EnumerateArray().Where(o=>Str(o,"protocol")=="vless"||Str(o,"type")=="vless").ToList();
                        if(proxies.Count==0){skipped++;return;}
                        foreach(var outbound in proxies)
                        {
                            var label=proxies.Count==1 ? Str(config,"remarks") : "";
                            Accept(()=>FromJson(outbound,label,nodes.Count+1));
                        }
                    }
                    else Accept(()=>FromJson(config,"",nodes.Count+1));
                }
                if(doc.RootElement.ValueKind==JsonValueKind.Array)
                    foreach(var c in doc.RootElement.EnumerateArray())ReadOne(c);
                else ReadOne(doc.RootElement);
            }
            catch(JsonException){throw new InvalidDataException("Не удалось прочитать JSON подписки.");}
        }
        else
        {
            using var reader=new StringReader(text);
            while(reader.ReadLine() is string line)
            {
                line=line.Trim();
                if(line=="")continue;
                if(line.StartsWith('#'))
                {
                    var pair=line[1..].Split(':',2,StringSplitOptions.TrimEntries);
                    if(pair.Length==2 && pair[0].ToLowerInvariant() is "subscription-userinfo" or "profile-title" or "profile-update-interval")
                        h.TryAdd(pair[0],pair[1]);
                    continue;
                }
                if(line.Length<=8192 && line.StartsWith("vless://",StringComparison.OrdinalIgnoreCase))
                    Accept(()=>FromUri(line,nodes.Count+1));
                else skipped++;
            }
        }
        if(nodes.Count==0)throw new InvalidDataException(Unavailable);
        var title=h.GetValueOrDefault("profile-title")??"";
        if(title.StartsWith("base64:",StringComparison.OrdinalIgnoreCase))
        {
            try{title=Decode(title[7..]);}catch(InvalidDataException){title="";}
        }
        var result=new Subscription{Title=VlessNode.Display(title,"Подписка VLESS"),Nodes=nodes,
            Skipped=skipped,Updated=DateTimeOffset.UtcNow,DeviceLimit=string.Equals(h.GetValueOrDefault("x-hwid-active"),"true",StringComparison.OrdinalIgnoreCase)};
        if(int.TryParse(h.GetValueOrDefault("profile-update-interval"),out int interval)&&interval>0)result.Interval=Math.Clamp(interval,1,168);
        foreach(var part in (h.GetValueOrDefault("subscription-userinfo")??"").Split(';'))
        {
            var pair=part.Split('=',2,StringSplitOptions.TrimEntries);
            if(pair.Length!=2 || !long.TryParse(pair[1],out var n) || n<0 || n>long.MaxValue/2)continue;
            switch(pair[0].ToLowerInvariant())
            {
                case "upload":result.Upload=n;break;
                case "download":result.Download=n;break;
                case "total" when n>0:result.Total=n;break;
                case "expire" when n is >0 and <253402214400:result.Expires=DateTimeOffset.FromUnixTimeSeconds(n);break;
            }
        }
        return result;
    }

    static VlessNode Make(int index,string name,string host,int port,string id,string flow,
        string security,string sni,string key,string sid,string fp,string? grpcService=null)
    {
        if(key.EndsWith('='))key=key[..^1];
        if(security is not ("tls" or "reality") || (security=="reality")!=(key!=""))throw new InvalidDataException();
        if(security=="reality" && sni=="")throw new InvalidDataException();
        if(fp=="" && security=="reality")fp="chrome";
        return new VlessNode{Name=VlessNode.Display(name,"Сервер "+index),Host=host,Port=port,Uuid=id,
            Flow=flow,PublicKey=key,Sni=sni==""?host:sni,ShortId=sid,Fingerprint=fp,GrpcService=grpcService};
    }
    static VlessNode FromUri(string line,int index)
    {
        var uri=new Uri(line,UriKind.Absolute);
        if(uri.AbsolutePath is not ("" or "/") || !uri.Scheme.Equals("vless"))throw new InvalidDataException();
        var query=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var part in uri.Query.TrimStart('?').Split('&',StringSplitOptions.RemoveEmptyEntries))
        {
            var pair=part.Split('=',2);
            if(pair.Length!=2||!query.TryAdd(Uri.UnescapeDataString(pair[0]),Uri.UnescapeDataString(pair[1])))throw new InvalidDataException();
        }
        string Get(string k)=>query.GetValueOrDefault(k)??"";
        if(Get("type") is not ("" or "tcp" or "raw" or "grpc") || Get("encryption") is not ("" or "none")
            || Get("headerType") is not ("" or "none") || Get("allowInsecure") is not ("" or "0" or "false")
            || Get("insecure") is not ("" or "0" or "false") || Get("pqv")!="" || Get("ech")!="")throw new InvalidDataException();
        bool grpc=Get("type")=="grpc";
        if(grpc && (Get("mode") is not ("" or "gun") || Get("authority")!="" || Get("alpn") is not ("" or "h2")))
            throw new InvalidDataException();
        return Make(index,Uri.UnescapeDataString(uri.Fragment.TrimStart('#').Replace('+',' ')),uri.IdnHost,uri.Port,uri.UserInfo,
            Get("flow"),Get("security"),Get("sni"),Get("pbk"),Get("sid"),Get("fp"),grpc?Get("serviceName"):null);
    }

    static JsonElement Child(JsonElement item,string key) =>
        item.ValueKind==JsonValueKind.Object && item.TryGetProperty(key,out var v)?v:default;
    static string Str(JsonElement item,string key)
    {
        var v=Child(item,key);
        return v.ValueKind==JsonValueKind.String ? v.GetString()??"" : "";
    }
    static bool Yes(JsonElement e,string k)=>Child(e,k).ValueKind==JsonValueKind.True;
    static int Port(JsonElement e,string key)=>int.Parse(Child(e,key).ToString());
    static JsonElement Single(JsonElement el)
    {
        if(el.ValueKind!=JsonValueKind.Array || el.GetArrayLength()!=1)throw new InvalidDataException();
        return el[0];
    }
    static VlessNode FromJson(JsonElement o,string name,int index)
    {
        if(name=="")name=Str(o,"remarks");
        if(name=="")name=Str(o,"tag");
        if(Str(o,"type")=="vless")
        {
            var tls=Child(o,"tls");var real=Child(tls,"reality");
            var transport=Child(o,"transport");
            bool isGrpc=Str(transport,"type")=="grpc";
            if(!Yes(tls,"enabled") || Yes(tls,"insecure") || (!isGrpc && transport.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
                || Str(o,"detour")!="" || Str(o,"encryption") is not ("" or "none"))
                throw new InvalidDataException();
            return Make(index,name,Str(o,"server"),Port(o,"server_port"),Str(o,"uuid"),Str(o,"flow"),
                Yes(real,"enabled")?"reality":"tls",Str(tls,"server_name"),Str(real,"public_key"),Str(real,"short_id"),Str(Child(tls,"utls"),"fingerprint"),
                isGrpc?Str(transport,"service_name"):null);
        }
        var stream=Child(o,"streamSettings");
        if(Str(o,"protocol")!="vless" || Str(stream,"network") is not ("" or "tcp" or "raw" or "grpc")
            || Child(o,"proxySettings").ValueKind==JsonValueKind.Object || Str(Child(stream,"sockopt"),"dialerProxy")!=""
            || Str(Child(Child(stream,"tcpSettings"),"header"),"type") is not ("" or "none"))
            throw new InvalidDataException();
        var security=Str(stream,"security");
        var options=Child(stream,security+"Settings");
        var settings=Child(o,"settings");
        bool nested=Child(settings,"vnext").ValueKind==JsonValueKind.Array;
        var target=nested?Single(Child(settings,"vnext")):settings;
        var user=nested?Single(Child(target,"users")):target;
        if(Yes(options,"allowInsecure")||Str(user,"encryption") is not ("" or "none")||Str(options,"mldsa65Verify")!="")
            throw new InvalidDataException();
        var key=Str(options,"publicKey");
        if(key=="" && security=="reality")key=Str(options,"password");
        bool grpc=Str(stream,"network")=="grpc";
        var g=Child(stream,"grpcSettings");
        if(grpc && (Yes(g,"multiMode") || Str(g,"authority")!=""))throw new InvalidDataException();
        return Make(index,name,Str(target,"address"),Port(target,"port"),Str(user,"id"),Str(user,"flow"),
            security,Str(options,"serverName"),key,Str(options,"shortId"),Str(options,"fingerprint"),grpc?Str(g,"serviceName"):null);
    }
}
