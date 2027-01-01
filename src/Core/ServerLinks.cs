using System.Globalization;
using System.Text.RegularExpressions;

namespace Moonlithe;

// Server links of all supported protocols. Unknown parameters that change the connection reject the server
// instead of being ignored: a server that silently works in another way is worse than a skipped one.
internal static class ServerLinks
{
    static InvalidDataException Bad()=>new("Неподдерживаемая ссылка на сервер.");
    static readonly string[] Prints=["chrome","firefox","edge","android","safari","ios","random","randomized","360","qq"];
    static string? Empty(string? value)=>string.IsNullOrEmpty(value)?null:value;

    // Shared by links, JSON and YAML: fills in what every client derives by itself.
    internal static VpnNode Complete(VpnNode n,string name,int index)
    {
        n.Name=VpnNode.Display(name,"Сервер "+index);
        // An empty key must not turn REALITY into plain TLS.
        if(n.PublicKey.EndsWith('=') && (n.PublicKey=n.PublicKey[..^1])=="")throw Bad();
        n.WebHost=Empty(n.WebHost?.Split(',')[0].Trim());
        n.Path=Empty(n.Path) is not {} path || path=="/"?null:path.StartsWith('/')?path:"/"+path;
        n.Alpn=Empty(n.Alpn);n.Secret=Empty(n.Secret);n.User=Empty(n.User);n.Obfs=Empty(n.Obfs);n.Plugin=Empty(n.Plugin);n.PluginOptions=Empty(n.PluginOptions);
        n.Congestion=Empty(n.Congestion);n.UdpRelay=Empty(n.UdpRelay);n.PostQuantum=Empty(n.PostQuantum);n.Ech=Empty(n.Ech);n.Mode=Empty(n.Mode);
        n.Reserved=Bytes(n.Reserved);
        n.Pin=Empty(n.Pin?.Replace(":","").ToLowerInvariant());
        n.Encryption=Empty(n.Encryption) is "none"?null:Empty(n.Encryption);
        if(n.PublicKey!="" && (n.Plain || n.Sni==""))throw Bad();
        if(n.Plain){n.Sni="";n.Fingerprint="";n.Alpn=null;n.Insecure=false;}
        else if(n.Sni=="")n.Sni=n.WebHost is {} web && Uri.CheckHostName(web)==UriHostNameType.Dns?web:n.Host;
        if(n.PublicKey!="")n.Insecure=false;
        if(n.Kind is "hysteria" or "hysteria2" or "tuic")n.Fingerprint="";
        else if(n.Fingerprint=="" && n.PublicKey!="" || n.Fingerprint!="" && !Prints.Contains(n.Fingerprint))n.Fingerprint="chrome";
        if(n.Network=="grpc" && n.WebHost==n.Sni)n.WebHost=null;
        // The sizes matter: a split that sing-box makes in its own way does not get through where this one does.
        if(n.Mask!=null)n.Mask=XraySettings.Masks(JsonNodeOf(n.Mask)).ToJsonString();
        if(n.Extra!=null)n.Extra=XraySettings.Xhttp(JsonNodeOf(n.Extra)) is {Count:>0} extra?extra.ToJsonString():null;
        return n;
    }
    // Three reserved bytes: "1,2,3", "[1, 2, 3]" or Base64.
    static string? Bytes(string? value)
    {
        value=Empty(value?.Trim('[',']').Replace(" ",""));
        if(value==null || value.Contains(','))return value is "0,0,0"?null:value;
        var data=Convert.FromBase64String(value);
        return data.Length==3?data.All(b=>b==0)?null:string.Join(',',data):throw Bad();
    }
    static string Key(string value)
    {
        value=value.Replace('-','+').Replace('_','/');
        return value.Length==43?value+"=":value;
    }
    internal static VpnNode Guard(string host,int port,string secret,string peer,string psk,string addresses,string mtu,string alive,string? reserved,string name,int index)
    {
        int Number(string text,int fallback)=>text==""?fallback:int.Parse(text,NumberStyles.None,CultureInfo.InvariantCulture);
        return Complete(new VpnNode{Kind="wireguard",Plain=true,Host=host,Port=port,Reserved=reserved,Guard=new VpnConfig{
            Endpoint=host,Port=port,PrivateKey=Key(secret),PublicKey=Key(peer),Psk=Empty(Key(psk)),
            // Providers write 1420 or 1280, zero means the default of the client.
            Mtu=Number(mtu,0) is >=1280 and <=1500 and var size?size:1380,KeepAlive=Number(alive,25),
            Address=addresses.Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
                .Select(a=>a.Contains('/')?a:a+(a.Contains(':')?"/128":"/32")).ToArray()}},name,index);
    }
    static System.Text.Json.Nodes.JsonNode? JsonNodeOf(string text)
    {
        try{return System.Text.Json.Nodes.JsonNode.Parse(text);}catch(JsonException){throw Bad();}
    }

    // Names of transports differ between clients.
    internal static void SetNetwork(VpnNode n,string network,string header,string? service)
    {
        switch(network.ToLowerInvariant())
        {
            case "" or "tcp" or "raw":n.Net=header switch {""or"none"=>null,"http"=>"http",_=>throw Bad()};break;
            case "grpc":n.GrpcService=service??"";break;
            case "ws" or "websocket":n.Net="ws";break;
            case "httpupgrade":n.Net="httpupgrade";break;
            case "h2" or "http":n.Net="h2";break;
            case "xhttp" or "splithttp":n.Net="xhttp";break;
            default:throw Bad();
        }
        if(n.Network is "tcp"){n.Path=null;n.WebHost=null;}
    }

    sealed record Parts(string User,string Host,int Port,string Ports,Dictionary<string,string> Query,string Name)
    {
        internal string this[string key]=>Query.GetValueOrDefault(key)??"";
        internal string First(params string[] keys)=>keys.Select(k=>this[k]).FirstOrDefault(v=>v!="")??"";
        internal bool Yes(params string[] keys)=>keys.Any(k=>this[k] is "1" or "true");
    }
    // Uri rejects passwords and port ranges that these links use, so the parts are taken by hand.
    static Parts Split(string rest)
    {
        string name="",query="";
        if(rest.IndexOf('#') is >=0 and var hash){name=Uri.UnescapeDataString(rest[(hash+1)..].Replace('+',' '));rest=rest[..hash];}
        if(rest.IndexOf('?') is >=0 and var mark){query=rest[(mark+1)..];rest=rest[..mark];}
        string user="";
        if(rest.LastIndexOf('@') is >=0 and var at){user=rest[..at];rest=rest[(at+1)..];}
        if(rest.IndexOf('/') is >=0 and var slash)
        {
            if(rest[slash..]!="/")throw Bad();
            rest=rest[..slash];
        }
        int colon=rest.StartsWith('[')?rest.IndexOf(']')+1:rest.IndexOf(':');
        if(colon<=0 || colon>=rest.Length || rest[colon]!=':')throw Bad();
        string ports=rest[(colon+1)..];
        var values=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var part in query.Split('&',StringSplitOptions.RemoveEmptyEntries))
        {
            var pair=part.Split('=',2);
            if(!values.TryAdd(Uri.UnescapeDataString(pair[0]),pair.Length==2?Uri.UnescapeDataString(pair[1]):""))throw Bad();
        }
        if(!int.TryParse(ports.Split(',','-')[0],NumberStyles.None,CultureInfo.InvariantCulture,out int port))throw Bad();
        return new(user,rest[..colon],port,ports,values,name);
    }

    internal static VpnNode Parse(string line,int index)
    {
        int mark=line.IndexOf("://",StringComparison.Ordinal);
        if(mark<=0)throw Bad();
        string rest=line[(mark+3)..];
        switch(line[..mark].ToLowerInvariant())
        {
            case "vless":return Xray(Split(rest),null,index);
            case "trojan":return Xray(Split(rest),"trojan",index);
            case "vmess":return Vmess(rest,index);
            case "ss":return Shadowsocks(rest,index);
            case "hysteria2" or "hy2":
            {
                var p=Split(rest);
                if(p["obfs"] is not ("" or "none" or "salamander"))throw Bad();
                string ports=p["mport"]!=""?p["mport"]:p.Ports;
                return Complete(new VpnNode{Kind="hysteria2",Host=p.Host,Port=p.Port,Secret=Uri.UnescapeDataString(p.User),Sni=p.First("sni","peer"),
                    Insecure=p.Yes("insecure","allowInsecure"),Alpn=p["alpn"],Obfs=p["obfs"]=="salamander"?p["obfs-password"]:null,Ports=Hopping(ports),
                    Pin=p["pinSHA256"].Replace("-","")},p.Name,index);
            }
            case "hysteria":
            {
                var p=Split(rest);
                if(p["protocol"] is not ("" or "udp") || p["obfs"] is not ("" or "none" or "xplus"))throw Bad();
                return Complete(new VpnNode{Kind="hysteria",Host=p.Host,Port=p.Port,Secret=p.First("auth","auth_str"),Sni=p.First("peer","sni"),
                    Insecure=p.Yes("insecure","allowInsecure"),Alpn=p["alpn"],Obfs=p.First("obfsParam","obfs-password"),
                    Ports=Hopping(p["mport"]!=""?p["mport"]:p.Ports),Up=Speed(p.First("upmbps","up")),Down=Speed(p.First("downmbps","down"))},p.Name,index);
            }
            // v2rayN, Hiddify and Shadowrocket name the same fields in their own ways.
            case "wireguard" or "wg":
            {
                var p=Split(rest);
                if(new[]{"jc","jmin","jmax","s1","s2","h1"}.Any(k=>p[k] is not ("" or "0")))throw new InvalidDataException(AmneziaWg);
                string secret=p.User!=""?Uri.UnescapeDataString(p.User):p.First("pk","privatekey","private_key","secretkey");
                return Guard(p.Host,p.Port,secret,p.First("publickey","peer_pk","public_key","peer_public_key"),p.First("presharedkey","pre_shared_key","psk"),
                    p.First("address","ip","local_address"),p["mtu"],p.First("keepalive","persistentkeepalive"),p["reserved"],p.Name,index);
            }
            case "http" or "https":
            {
                var p=Split(rest);
                if(p.User=="")throw Bad();
                var pair=Uri.UnescapeDataString(p.User).Split(':',2);
                return Complete(new VpnNode{Kind="http",Plain=line.StartsWith("http:",StringComparison.OrdinalIgnoreCase),Host=p.Host,Port=p.Port,User=pair[0],
                    Secret=pair.ElementAtOrDefault(1),Sni=p["sni"],Insecure=p.Yes("insecure","allowInsecure")},p.Name,index);
            }
            case "tuic":
            {
                var p=Split(rest);
                var pair=Uri.UnescapeDataString(p.User).Split(':',2);
                return Complete(new VpnNode{Kind="tuic",Host=p.Host,Port=p.Port,Uuid=pair[0].ToLowerInvariant(),Secret=pair.ElementAtOrDefault(1),Sni=p.First("sni","peer"),
                    Insecure=p.Yes("allow_insecure","allowInsecure","insecure"),Alpn=p["alpn"],Congestion=p.First("congestion_control","congestion"),
                    UdpRelay=p["udp_relay_mode"]},p.Name,index);
            }
            case "anytls":
            {
                var p=Split(rest);
                return Complete(new VpnNode{Kind="anytls",Host=p.Host,Port=p.Port,Secret=Uri.UnescapeDataString(p.User),Sni=p.First("sni","peer"),
                    Insecure=p.Yes("insecure","allowInsecure"),Alpn=p["alpn"],Fingerprint=p["fp"]},p.Name,index);
            }
            case "socks" or "socks5":
            {
                var p=Split(rest);
                string user=Uri.UnescapeDataString(p.User);
                if(user!="" && !user.Contains(':'))user=SubscriptionParser.Decode(user);
                var pair=user.Split(':',2);
                return Complete(new VpnNode{Kind="socks",Plain=true,Host=p.Host,Port=p.Port,User=pair[0],Secret=pair.ElementAtOrDefault(1)},p.Name,index);
            }
            default:throw Bad();
        }
    }
    internal const string AmneziaWg="Это сервер AmneziaWG. Такого протокола нет ни в sing-box, ни в Xray. Попроси ключ для Xray (VLESS) или обычный WireGuard.";
    // "100", "100 Mbps". Without a number the server gets a modest 100 Mbit/s.
    internal static int Speed(string text)
    {
        var digits=new string(text.Trim().TakeWhile(char.IsAsciiDigit).ToArray());
        if(digits=="")return 100;
        int value=int.Parse(digits,NumberStyles.None,CultureInfo.InvariantCulture);
        return Math.Clamp(text.Contains("gbps",StringComparison.OrdinalIgnoreCase)?value*1000:value,1,100000);
    }
    // "443,20000-30000" becomes "443:443,20000:30000". One port needs no list.
    internal static string? Hopping(string ports)
    {
        if(!ports.Contains('-') && !ports.Contains(',') && !ports.Contains(':'))return null;
        return string.Join(',',ports.Split(',').Select(x=>x.Replace('-',':')).Select(x=>x.Contains(':')?x:x+":"+x));
    }

    static VpnNode Xray(Parts p,string? kind,int index)
    {
        string security=p["security"]==""?kind=="trojan"?"tls":"none":p["security"];
        if(security is not ("tls" or "reality" or "none") || (security=="reality")!=(p["pbk"]!="") || p["vcn"]!="" && p["vcn"]!=p["sni"])throw Bad();
        var n=new VpnNode{Kind=kind,Host=p.Host,Port=p.Port,Plain=security=="none",Flow=p["flow"].Replace("-udp443",""),Sni=p.First("sni","peer"),
            PublicKey=p["pbk"],ShortId=p["sid"],Fingerprint=p["fp"],Alpn=p["alpn"],Insecure=p.Yes("allowInsecure","insecure"),Pin=p["pcs"],
            PostQuantum=p["pqv"],Ech=p["ech"],WebHost=p["host"],Path=p["path"],Mask=Empty(p["fm"])};
        string user=Uri.UnescapeDataString(p.User);
        if(kind=="trojan")n.Secret=user;else{n.Uuid=user.ToLowerInvariant();n.Encryption=p["encryption"];}
        SetNetwork(n,p["type"],p["headerType"],p["serviceName"]);
        if(n.Network=="grpc")
        {
            if(p["mode"] is not ("" or "gun" or "multi"))throw Bad();
            n.MultiMode=p["mode"]=="multi";n.WebHost=p["authority"];n.Path=null;
        }
        if(n.Network=="xhttp"){n.Mode=p["mode"];n.Extra=Empty(p["extra"]);}
        if(n.Mask==null && !n.Plain)n.Mask=Splitting(p["fragment"].Split(','));
        return Complete(n,p.Name,index);
    }

    // The older form: length, delay and packets. Some clients write the packets first, some add a fourth value.
    // Anything else is left out: one wrong value would keep Xray from starting for all servers.
    static string? Splitting(string[] parts)
    {
        int hello=Array.FindIndex(parts,x=>x=="tlshello");
        string[] rest=hello<0?parts:[..parts.Where((_,i)=>i!=hello)];
        string packets=hello<0?parts.ElementAtOrDefault(2)??"":"tlshello";
        static bool Range(string x)=>Regex.IsMatch(x,@"\A\d{1,5}(?:-\d{1,5})?\z");
        if(rest.Length<2 || !Range(rest[0]) || !Range(rest[1]) || packets!="tlshello" && !Range(packets))return null;
        return JsonSerializer.Serialize(new[]{new{type="fragment",settings=new{packets,length=rest[0],delay=rest[1]}}});
    }

    static VpnNode Vmess(string rest,int index)
    {
        if(rest.Contains('@'))
        {
            var p=Split(rest);
            var link=Xray(p with {Query=new(p.Query,StringComparer.OrdinalIgnoreCase){["encryption"]=""}},"vmess",index);
            link.Cipher=p["encryption"] is "" or "auto"?"auto":p["encryption"];
            return link;
        }
        using var doc=JsonDocument.Parse(SubscriptionParser.Decode(rest.Split('#')[0]));
        string Get(string key)=>doc.RootElement.TryGetProperty(key,out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True
            ?doc.RootElement.GetProperty(key).ToString().Trim():"";
        if(Get("tls") is not ("" or "none" or "tls"))throw Bad();
        var n=new VpnNode{Kind="vmess",Host=Get("add"),Port=int.Parse(Get("port"),NumberStyles.None,CultureInfo.InvariantCulture),Uuid=Get("id").ToLowerInvariant(),
            AlterId=Get("aid")==""?0:int.Parse(Get("aid"),NumberStyles.None,CultureInfo.InvariantCulture),Cipher=Get("scy")==""?"auto":Get("scy"),
            Plain=Get("tls")!="tls",Sni=Get("sni"),Alpn=Get("alpn"),Fingerprint=Get("fp"),WebHost=Get("host"),Path=Get("path"),
            Insecure=Get("allowInsecure") is "1" or "True" || Get("insecure") is "1" or "True"};
        string net=Get("net"),type=Get("type");
        SetNetwork(n,net,net is "" or "tcp" or "raw"?type:"",net=="grpc"?Get("path"):null);
        if(n.Network=="grpc"){n.MultiMode=type=="multi";n.WebHost=n.Path=null;}
        if(n.Network=="xhttp")n.Mode=type is "none" or "auto"?null:type;
        return Complete(n,Get("ps"),index);
    }

    static VpnNode Shadowsocks(string rest,int index)
    {
        // The old form hides the address too: ss://BASE64(method:password@host:port)#name
        if(!rest.Split('#','?')[0].Contains('@'))
        {
            int end=rest.IndexOfAny(['#','?']);
            rest=SubscriptionParser.Decode((end<0?rest:rest[..end]).TrimEnd('/'))+(end<0?"":rest[end..]);
            int at=rest.LastIndexOf('@',rest.IndexOfAny(['#','?']) is >=0 and var stop?stop:rest.Length-1);
            if(at<0)throw Bad();
            rest=Uri.EscapeDataString(rest[..at])+rest[at..];
        }
        var p=Split(rest);
        if(p["type"] is not ("" or "tcp") || p["security"] is not ("" or "none") || p["prefix"]!="")throw Bad();
        string user=Uri.UnescapeDataString(p.User);
        if(!user.Contains(':'))user=SubscriptionParser.Decode(user);
        var pair=user.Split(':',2);
        if(pair.Length!=2)throw Bad();
        var plugin=p["plugin"].Split(';',2);
        return Complete(Plug(new VpnNode{Kind="shadowsocks",Plain=true,Host=p.Host,Port=p.Port,Cipher=Method(pair[0]),Secret=pair[1]},plugin[0],plugin.ElementAtOrDefault(1)),p.Name,index);
    }
    internal static string Method(string name)=>name.ToLowerInvariant() switch {"chacha20-poly1305"=>"chacha20-ietf-poly1305","plain"=>"none",var x=>x};
    internal static VpnNode Plug(VpnNode n,string? plugin,string? options)
    {
        n.Plugin=plugin switch {null or ""=>null,"obfs-local" or "simple-obfs" or "obfs"=>"obfs-local","v2ray-plugin"=>"v2ray-plugin",_=>throw Bad()};
        n.PluginOptions=n.Plugin==null?null:options;
        return n;
    }
}
