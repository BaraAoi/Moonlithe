using System.Net;
using System.Text.RegularExpressions;

namespace Moonlithe;

// Only map supported outbound fields. Never pass a subscription's JSON, local
// listeners, routes, paths, commands or DNS settings into the privileged process.
internal static class SubscriptionParser
{
    internal const int MaxBytes=2*1024*1024;
    internal const int MaxNodes=256;
    internal const string ProtectedLink="Ссылка зашифрована для приложения Happ, ключ к ней есть только у него. Попроси у провайдера обычную ссылку https://.";
    internal const string Limit="Провайдер сообщил, что лимит устройств исчерпан. Действующая подписка сохранена.";
    internal const string Device="Провайдер требует идентификатор устройства (HWID). Без него список не выдан.";
    internal const string Unavailable="В ответе нет подходящих серверов. Moonlithe понимает VLESS, VMess, Trojan, Shadowsocks, Hysteria, TUIC, AnyTLS, WireGuard, SOCKS5 и HTTP.";
    internal const string AmneziaPremium="Этот ключ работает только в приложении Amnezia: адреса серверов выдаёт её собственный сервис.";
    static readonly UTF8Encoding Strict=new(false,true);
    internal static string Decode(string text)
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
        return text.Contains('\n')?text:Unwrap(text);
    }

    // «Open in the app» links carry an ordinary address: happ://add/https://…, clash://install-config?url=…, sub://BASE64
    static string Unwrap(string text)
    {
        var parts=Regex.Match(text,@"\A(?<app>[a-zA-Z][a-zA-Z0-9.+-]*)://(?<rest>.+)\z");
        if(!parts.Success || IsLink(text))return text;
        string app=parts.Groups["app"].Value.ToLowerInvariant(),rest=parts.Groups["rest"].Value;
        if(app=="happ" && rest.StartsWith("crypt",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException(ProtectedLink);
        if(app=="vpn")return Amnezia(rest);
        if(Schemes.Contains(app) || IsProxy(text))return text;
        var query=Regex.Match(rest,@"[?&]url=(?<url>[^&#]+)");
        string inner=query.Success?query.Groups["url"].Value:
            Regex.Replace(rest,@"\A(?:add|import|install-config|install-sub|import-remote-profile|import-sub)/","",RegexOptions.IgnoreCase);
        // An address that is not encoded as a whole keeps its own %2B and %26.
        if(!inner.Contains("://"))inner=Uri.UnescapeDataString(inner);
        if(IsLink(inner))return inner;
        try{inner=Decode(inner.Split('#','?')[0]).Trim();}catch(InvalidDataException){return text;}
        return IsLink(inner) || inner.Contains("://")?inner:text;
    }
    // A key of AmneziaVPN: Base64 of the length and zlib data, inside is the JSON of its containers.
    // Keys for Xray and plain WireGuard hold ordinary settings.
    static string Amnezia(string key)
    {
        try
        {
            string normalized=key.Trim().Replace('-','+').Replace('_','/').TrimEnd('=');
            var data=Convert.FromBase64String(normalized.PadRight((normalized.Length+3)/4*4,'='));
            string json;
            if(data.Length>4 && data[4]==0x78)
            {
                using var zip=new System.IO.Compression.ZLibStream(new MemoryStream(data,4,data.Length-4),System.IO.Compression.CompressionMode.Decompress);
                var plain=new byte[MaxBytes+1];
                int size=zip.ReadAtLeast(plain,plain.Length,false);
                if(size>MaxBytes)throw new InvalidDataException("Предел размера подписки — 2 МБ.");
                json=Strict.GetString(plain,0,size);
            }
            else json=Strict.GetString(data);
            using var doc=JsonDocument.Parse(json);
            var root=doc.RootElement;
            string label=ServerJson.Str(root,"description");
            var found=new System.Text.Json.Nodes.JsonArray();
            bool amnezia=false;
            if(root.TryGetProperty("containers",out var list) && list.ValueKind==JsonValueKind.Array)
                foreach(var item in list.EnumerateArray())
                    foreach(string kind in new[]{"xray","ssxray","wireguard","awg"})
                    {
                        string config=ServerJson.Str(item,kind,"last_config");
                        if(config=="")continue;
                        if(kind=="awg"){amnezia=true;continue;}
                        var node=System.Text.Json.Nodes.JsonNode.Parse(config)!.AsObject();
                        if(kind=="wireguard")
                            node=new(){["endpoints"]=new System.Text.Json.Nodes.JsonArray(JsonSerializer.SerializeToNode(VpnConfig.Parse(node["config"]!.GetValue<string>()).Gateway(label)))};
                        node["remarks"]=label;
                        found.Add(node);
                    }
            if(found.Count>0)return found.ToJsonString();
            throw new InvalidDataException(amnezia?ServerLinks.AmneziaWg:root.TryGetProperty("api_config",out _) || root.TryGetProperty("auth_data",out _)?AmneziaPremium:Unavailable);
        }
        catch(Exception e) when(e is FormatException or DecoderFallbackException or JsonException or InvalidOperationException or NullReferenceException || e is IOException)
        {throw new InvalidDataException("Не удалось прочитать ключ Amnezia. Скопируй его целиком.");}
    }
    static readonly string[] Schemes=["vless","vmess","trojan","ss","ssr","hysteria","hysteria2","hy2","tuic","anytls","socks","socks5","wireguard","wg","naive","snell"];

    internal static bool IsLink(string input)=>(input.StartsWith("https://",StringComparison.OrdinalIgnoreCase)||input.StartsWith("http://",StringComparison.OrdinalIgnoreCase)) && !IsProxy(input);
    // http://name:password@host:port is a proxy server, not the address of a list.
    static bool IsProxy(string input)=>Regex.IsMatch(input,@"\Ahttps?://[^/?#@\s]+:[^/?#@\s]*@[^/?#@\s]+:\d{1,5}/?(?:[?#].*)?\z",RegexOptions.IgnoreCase);
    // Without HTTPS anybody on the way can read the list and replace the servers. The window asks before the first request.
    internal static bool IsOpen(string link)=>Link(link).Scheme=="http";
    internal static Uri Link(string input)
    {
        if(input.Length>4096 || input.Any(c=>char.IsWhiteSpace(c)||char.IsControl(c)) || input.Contains('\\') ||
            !Uri.TryCreate(input,UriKind.Absolute,out var uri) || uri.Scheme is not ("https" or "http") || uri.UserInfo!="" ||
            uri.Port is <1 or >65535 || uri.IsLoopback || uri.Fragment.Contains("hwid",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Нужна ссылка https:// на подписку без логина и пароля.");
        PublicTarget.Host(uri.IdnHost);
        return uri;
    }
    internal static void CheckResponse(int status,Dictionary<string,string> h)
    {
        bool Flag(string key)=>h.TryGetValue(key,out var v) && (v.Trim().Equals("true",StringComparison.OrdinalIgnoreCase)||v.Trim()=="1");
        if(Flag("x-hwid-max-devices-reached")||Flag("x-hwid-limit"))throw new InvalidDataException(Limit);
        if(Flag("x-hwid-not-supported"))throw new InvalidDataException(Device);
        if(status!=200)throw new InvalidDataException(status switch {
            >=300 and <400=>"Сервер перенаправляет запрос слишком много раз или на недопустимый адрес.",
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
        bool clash=ClashList.Matches(text);
        if(!clash && !text.StartsWith('{') && !text.StartsWith('[') && !text.StartsWith('#') && !text.Contains("://"))
        {
            text=Clean(Decode(text));
            clash=ClashList.Matches(text);
        }
        CheckMessage(text);
        var nodes=new List<VpnNode>();
        var unique=new HashSet<string>(StringComparer.Ordinal);
        int skipped=0;
        void Accept(Func<VpnNode> parse)
        {
            VpnNode node;
            try {node=parse();node.Validate();}
            catch(Exception e) when(e is InvalidDataException or FormatException or ArgumentException or InvalidOperationException or KeyNotFoundException or OverflowException or JsonException)
            {skipped++;return;}
            if(!unique.Add(node.Identity)){skipped++;return;}
            if(nodes.Count>=MaxNodes)throw new InvalidDataException("Слишком много серверов. Максимум 256.");
            nodes.Add(node);
        }
        // The file of a WireGuard client.
        if(Regex.IsMatch(text,@"\A(?:[#;].*\s*)*\[Interface\]",RegexOptions.IgnoreCase))
        {
            if(Regex.IsMatch(text,@"^\s*(?:Jc|Jmin|Jmax|S1|S2|H1)\s*=",RegexOptions.IgnoreCase|RegexOptions.Multiline))throw new InvalidDataException(ServerLinks.AmneziaWg);
            var file=VpnConfig.Parse(text);
            Accept(()=>ServerLinks.Complete(new VpnNode{Kind="wireguard",Plain=true,Host=file.Endpoint,Port=file.Port,Guard=file},"WireGuard",1));
        }
        else if(clash)
            foreach(var item in ClashList.Proxies(text))Accept(()=>ServerJson.Clash(item??throw new InvalidDataException(),nodes.Count+1));
        else if(text[0] is '{' or '[')
        {
            try
            {
                using var doc=JsonDocument.Parse(text,new JsonDocumentOptions{MaxDepth=48,AllowTrailingCommas=true});
                void ReadOne(JsonElement config)
                {
                    if(config.ValueKind!=JsonValueKind.Object){skipped++;return;}
                    if(config.TryGetProperty("servers",out var servers) && servers.ValueKind==JsonValueKind.Array)
                        foreach(var server in servers.EnumerateArray())Accept(()=>ServerJson.Parse(server,"",nodes.Count+1));
                    else if(config.TryGetProperty("outbounds",out _) || config.TryGetProperty("endpoints",out _))
                    {
                        var proxies=new[]{"outbounds","endpoints"}.Where(k=>config.TryGetProperty(k,out var part) && part.ValueKind==JsonValueKind.Array)
                            .SelectMany(k=>config.GetProperty(k).EnumerateArray()).Where(ServerJson.IsServer).ToList();
                        if(proxies.Count==0){skipped++;return;}
                        foreach(var outbound in proxies)
                        {
                            var label=proxies.Count==1 ? ServerJson.Str(config,"remarks") : "";
                            Accept(()=>ServerJson.Parse(outbound,label,nodes.Count+1));
                        }
                    }
                    else Accept(()=>ServerJson.Parse(config,"",nodes.Count+1));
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
                if(line.Length<=16384)Accept(()=>ServerLinks.Parse(line,nodes.Count+1));
                else skipped++;
            }
        }
        if(nodes.Count==0)throw new InvalidDataException(Unavailable);
        var title=h.GetValueOrDefault("profile-title")??"";
        if(title.StartsWith("base64:",StringComparison.OrdinalIgnoreCase))
        {
            try{title=Decode(title[7..]);}catch(InvalidDataException){title="";}
        }
        var result=new Subscription{Title=VpnNode.Display(title,"Подписка"),Nodes=nodes,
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
}
