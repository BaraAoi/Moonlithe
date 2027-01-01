using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Moonlithe;

// Servers from the JSON of sing-box and Xray, from SIP008 and from Clash lists.
internal static class ServerJson
{
    static InvalidDataException Bad()=>new("Неподдерживаемый сервер.");
    static JsonElement Child(JsonElement item,params string[] keys)
    {
        foreach(string key in keys)item=item.ValueKind==JsonValueKind.Object && item.TryGetProperty(key,out var v)?v:default;
        return item;
    }
    internal static string Str(JsonElement item,params string[] keys)
    {
        var v=Child(item,keys);
        return v.ValueKind switch {JsonValueKind.String=>v.GetString()??"",JsonValueKind.Number=>v.ToString(),_=>""};
    }
    static bool Yes(JsonElement e,params string[] keys)=>Child(e,keys).ValueKind==JsonValueKind.True;
    static bool None(JsonElement e)=>e.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null;
    static int Port(JsonElement e,string key)=>int.Parse(Str(e,key),System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture);
    // One value or a list of them.
    static string Many(JsonElement e)=>e.ValueKind==JsonValueKind.Array?string.Join(',',e.EnumerateArray().Select(x=>x.ToString())):e.ValueKind==JsonValueKind.String?e.GetString()!:"";
    static string? Host(JsonElement headers)=>headers.ValueKind!=JsonValueKind.Object?null:
        headers.EnumerateObject().Where(h=>h.Name.Equals("host",StringComparison.OrdinalIgnoreCase)).Select(h=>Many(h.Value)).FirstOrDefault();
    static JsonElement Single(JsonElement list)=>list.ValueKind==JsonValueKind.Array && list.GetArrayLength()==1?list[0]:throw Bad();

    static readonly string[] SingTypes=["vless","vmess","trojan","shadowsocks","hysteria2","tuic","anytls","hysteria","wireguard","socks","http"],
        XrayTypes=["vless","vmess","trojan","shadowsocks","hysteria","wireguard","socks","http"];
    internal static bool IsServer(JsonElement o)=>SingTypes.Contains(Str(o,"type")) || XrayTypes.Contains(Str(o,"protocol"));

    internal static VpnNode Parse(JsonElement o,string name,int index)
    {
        if(name=="")name=Str(o,"remarks");
        if(name=="")name=Str(o,"tag");
        return Str(o,"protocol")!=""?Xray(o,name,index):Str(o,"type")!=""?Sing(o,name,index):Sip008(o,name,index);
    }
    static VpnNode Sip008(JsonElement o,string name,int index)=>ServerLinks.Complete(ServerLinks.Plug(new VpnNode{Kind="shadowsocks",Plain=true,Host=Str(o,"server"),
        Port=Port(o,"server_port"),Cipher=ServerLinks.Method(Str(o,"method")),Secret=Str(o,"password")},Str(o,"plugin"),Str(o,"plugin_opts")),name,index);

    static VpnNode Sing(JsonElement o,string name,int index)
    {
        string type=Str(o,"type");
        if(type=="wireguard")return Guard(o,name,index);
        var tls=Child(o,"tls");var transport=Child(o,"transport");
        if(!SingTypes.Contains(type) || Str(o,"detour")!="" || !None(Child(o,"encryption")) && Str(o,"encryption") is not ("" or "none") || Yes(o,"multiplex","enabled"))throw Bad();
        bool reality=Yes(tls,"reality","enabled");
        var n=new VpnNode{Kind=type=="vless"?null:type,Host=Str(o,"server"),Uuid=Str(o,"uuid").ToLowerInvariant(),Flow=Str(o,"flow"),Secret=Str(o,"password"),
            Plain=!Yes(tls,"enabled"),Sni=Str(tls,"server_name"),Insecure=Yes(tls,"insecure"),Alpn=Many(Child(tls,"alpn")),Fragment=Yes(tls,"fragment"),
            Fingerprint=Str(tls,"utls","fingerprint"),PublicKey=reality?Str(tls,"reality","public_key"):"",ShortId=reality?Str(tls,"reality","short_id"):"",
            Congestion=Str(o,"congestion_control"),UdpRelay=Str(o,"udp_relay_mode")};
        if(reality && n.PublicKey=="")throw Bad();
        if(type is "socks" or "http"){n.User=Str(o,"username");if(Str(o,"version") is not ("" or "5") || Str(o,"path")!="")throw Bad();}
        if(type is "hysteria" or "hysteria2")
        {
            var ports=Many(Child(o,"server_ports"));
            n.Ports=ports==""?null:ServerLinks.Hopping(ports);
            n.Port=n.Ports==null || Str(o,"server_port")!=""?Port(o,"server_port"):int.Parse(n.Ports.Split(':')[0]);
            if(Str(o,"obfs","type") is var obfs && obfs is not ("" or "salamander"))throw Bad();
            n.Obfs=type=="hysteria"?Str(o,"obfs"):Str(o,"obfs","password");
            if(type=="hysteria")
            {
                n.Secret=Str(o,"auth_str");
                n.Up=ServerLinks.Speed(Str(o,"up_mbps") is ""?Str(o,"up"):Str(o,"up_mbps"));n.Down=ServerLinks.Speed(Str(o,"down_mbps") is ""?Str(o,"down"):Str(o,"down_mbps"));
                if(!None(Child(o,"auth")))throw Bad();
            }
        }
        else n.Port=Port(o,"server_port");
        if(type=="vmess"){n.Cipher=Str(o,"security") is ""?"auto":Str(o,"security");n.AlterId=Str(o,"alter_id")==""?0:Port(o,"alter_id");}
        if(type=="shadowsocks"){n.Cipher=ServerLinks.Method(Str(o,"method"));ServerLinks.Plug(n,Str(o,"plugin"),Str(o,"plugin_opts"));}
        if(!None(transport))
        {
            ServerLinks.SetNetwork(n,Str(transport,"type"),"",Str(transport,"service_name"));
            if(n.Network!="grpc"){n.Path=Str(transport,"path");n.WebHost=Many(Child(transport,"host")) is var direct && direct!=""?direct:Host(Child(transport,"headers"));}
            if(n.Network=="ws" && Str(transport,"max_early_data") is var early && early is not ("" or "0"))
                n.Path=(n.Path is null or ""?"/":n.Path)+(n.Path?.Contains('?')==true?"&":"?")+"ed="+early;
        }
        return ServerLinks.Complete(n,name,index);
    }

    // The endpoint of sing-box and the outbound of its older versions.
    static VpnNode Guard(JsonElement o,string name,int index)
    {
        if(Str(o,"detour")!="")throw Bad();
        bool old=None(Child(o,"peers"));
        var peer=old?o:Single(Child(o,"peers"));
        return ServerLinks.Guard(Str(peer,old?"server":"address"),Port(peer,old?"server_port":"port"),Str(o,"private_key"),Str(peer,old?"peer_public_key":"public_key"),
            Str(peer,"pre_shared_key"),Many(Child(o,old?"local_address":"address")),Str(o,"mtu"),Str(peer,"persistent_keepalive_interval"),Many(Child(peer,"reserved")),name,index);
    }
    // Protocols of Xray that sing-box carries itself: the shape of their settings differs from the others.
    static VpnNode Own(JsonElement o,string type,JsonElement settings,JsonElement stream,string name,int index)
    {
        if(type=="wireguard")
        {
            var peer=Single(Child(settings,"peers"));
            string endpoint=Str(peer,"endpoint");
            int colon=endpoint.LastIndexOf(':');
            if(colon<=0)throw Bad();
            return ServerLinks.Guard(endpoint[..colon],int.Parse(endpoint[(colon+1)..]),Str(settings,"secretKey"),Str(peer,"publicKey"),Str(peer,"preSharedKey"),
                Many(Child(settings,"address")),Str(settings,"mtu"),Str(peer,"keepAlive"),Many(Child(settings,"reserved")),name,index);
        }
        string security=Str(stream,"security");
        var tls=Child(stream,"tlsSettings");
        if(security is not ("" or "none" or "tls"))throw Bad();
        if(type=="hysteria")
        {
            if(Str(settings,"version")!="2" || security!="tls")throw Bad();
            var masks=Child(stream,"finalmask","udp");
            string? obfs=null;
            if(!None(masks))
            {
                var mask=Single(masks);
                if(Str(mask,"type")!="salamander" || !None(Child(mask,"settings","packetSize")))throw Bad();
                obfs=Str(mask,"settings","password");
            }
            return ServerLinks.Complete(new VpnNode{Kind="hysteria2",Host=Str(settings,"address"),Port=Port(settings,"port"),Secret=Str(stream,"hysteriaSettings","auth"),
                Sni=Str(tls,"serverName"),Insecure=Yes(tls,"allowInsecure"),Alpn=Many(Child(tls,"alpn")),Obfs=obfs,Pin=Str(tls,"pinnedPeerCertSha256")},name,index);
        }
        bool nested=Child(settings,"servers").ValueKind==JsonValueKind.Array;
        var target=nested?Single(Child(settings,"servers")):settings;
        var user=nested && Child(target,"users").ValueKind==JsonValueKind.Array?Single(Child(target,"users")):target;
        if(type=="socks" && security=="tls" || Str(stream,"network") is not ("" or "tcp" or "raw"))throw Bad();
        return ServerLinks.Complete(new VpnNode{Kind=type,Host=Str(target,"address"),Port=Port(target,"port"),User=Str(user,"user"),Secret=Str(user,"pass"),
            Plain=security!="tls",Sni=Str(tls,"serverName"),Insecure=Yes(tls,"allowInsecure"),Fingerprint=Str(tls,"fingerprint")},name,index);
    }

    static VpnNode Xray(JsonElement o,string name,int index)
    {
        string type=Str(o,"protocol");
        var stream=Child(o,"streamSettings");var settings=Child(o,"settings");
        if(!XrayTypes.Contains(type) || Child(o,"proxySettings").ValueKind==JsonValueKind.Object || Str(stream,"sockopt","dialerProxy")!="" || Yes(o,"mux","enabled"))throw Bad();
        if(type is "hysteria" or "wireguard" or "socks" or "http")return Own(o,type,settings,stream,name,index);
        // Older versions of Xray nested the server into a list of one.
        string list=type is "vless" or "vmess"?"vnext":"servers";
        bool nested=Child(settings,list).ValueKind==JsonValueKind.Array;
        var target=nested?Single(Child(settings,list)):settings;
        var user=nested && list=="vnext"?Single(Child(target,"users")):target;
        string security=Str(stream,"security") is ""?"none":Str(stream,"security"),network=Str(stream,"network") is ""?Str(stream,"method"):Str(stream,"network");
        if(security is not ("tls" or "reality" or "none"))throw Bad();
        var options=Child(stream,security+"Settings");
        string vcn=Str(options,"verifyPeerCertByName");
        if(vcn!="" && vcn!=Str(options,"serverName"))throw Bad();
        var n=new VpnNode{Kind=type=="vless"?null:type,Host=Str(target,"address"),Port=Port(target,"port"),Plain=security=="none",Sni=Str(options,"serverName"),
            Insecure=Yes(options,"allowInsecure"),Fingerprint=Str(options,"fingerprint"),Alpn=Many(Child(options,"alpn")),Pin=Str(options,"pinnedPeerCertSha256"),
            Ech=Str(options,"echConfigList")};
        if(security=="reality")
        {
            n.PublicKey=Str(options,"publicKey") is ""?Str(options,"password"):Str(options,"publicKey");
            n.ShortId=Str(options,"shortId");n.PostQuantum=Str(options,"mldsa65Verify");
            if(n.PublicKey=="")throw Bad();
        }
        switch(type)
        {
            case "vless":n.Uuid=Str(user,"id").ToLowerInvariant();n.Flow=Str(user,"flow").Replace("-udp443","");n.Encryption=Str(user,"encryption");break;
            case "vmess":n.Uuid=Str(user,"id").ToLowerInvariant();n.Cipher=Str(user,"security") is ""?"auto":Str(user,"security");
                n.AlterId=Str(user,"alterId")==""?0:Port(user,"alterId");break;
            case "trojan":n.Secret=Str(user,"password");break;
            default:n.Secret=Str(user,"password");n.Cipher=ServerLinks.Method(Str(user,"method"));
                if(security!="none" || network is not ("" or "tcp" or "raw"))throw Bad();break;
        }
        string[] sections=network switch {"" or "tcp" or "raw"=>["tcpSettings","rawSettings"],"grpc"=>["grpcSettings"],"ws" or "websocket"=>["wsSettings"],
            "httpupgrade"=>["httpupgradeSettings"],"xhttp" or "splithttp"=>["xhttpSettings","splithttpSettings"],"h2" or "http"=>["httpSettings"],_=>throw Bad()};
        var transport=sections.Select(s=>Child(stream,s)).FirstOrDefault(s=>!None(s));
        ServerLinks.SetNetwork(n,network,Str(transport,"header","type"),Str(transport,"serviceName"));
        switch(n.Network)
        {
            case "tcp":break;
            case "grpc":n.MultiMode=Yes(transport,"multiMode");n.WebHost=Str(transport,"authority");break;
            case "http":
                var request=Child(transport,"header","request");
                n.Path=Many(Child(request,"path")).Split(',')[0];n.WebHost=Host(Child(request,"headers"));break;
            default:
                n.Path=Str(transport,"path");
                n.WebHost=Many(Child(transport,"host")) is var direct && direct!=""?direct:Host(Child(transport,"headers"));
                if(n.Network!="xhttp")break;
                n.Mode=Str(transport,"mode");
                // The settings may stand next to the path or inside "extra".
                var extra=Child(transport,"extra").ValueKind==JsonValueKind.Object?Child(transport,"extra"):transport;
                n.Extra=extra.GetRawText();break;
        }
        var mask=Child(stream,"finalmask");
        if(!None(Child(mask,"tcp")))n.Mask=mask.GetRawText();
        else if(!None(Child(mask,"udp")))throw Bad();
        return ServerLinks.Complete(n,name,index);
    }

    internal static VpnNode Clash(JsonNode source,int index)
    {
        using var doc=JsonDocument.Parse(source.ToJsonString());
        var o=doc.RootElement;
        string type=Str(o,"type") switch {"ss"=>"shadowsocks","socks5"=>"socks","hy2"=>"hysteria2",var x=>x},network=Str(o,"network");
        if(!SingTypes.Contains(type) || Str(o,"dialer-proxy")!="" || Yes(o,"smux","enabled"))throw Bad();
        if(type=="wireguard")
        {
            if(Child(o,"amnezia-wg-option").ValueKind==JsonValueKind.Object)throw Bad();
            var peer=Child(o,"peers").ValueKind==JsonValueKind.Array?Single(Child(o,"peers")):o;
            return ServerLinks.Guard(Str(peer,"server"),Port(peer,"port"),Str(o,"private-key"),Str(peer,"public-key"),Str(peer,"pre-shared-key"),
                Str(o,"ip")+","+Str(o,"ipv6"),Str(o,"mtu"),Str(o,"persistent-keepalive"),Many(Child(peer,"reserved")),Str(o,"name"),index);
        }
        var reality=Child(o,"reality-opts");
        bool always=type is "trojan" or "hysteria" or "hysteria2" or "tuic" or "anytls";
        var n=new VpnNode{Kind=type=="vless"?null:type,Host=Str(o,"server"),Uuid=Str(o,"uuid").ToLowerInvariant(),Flow=Str(o,"flow"),Secret=Str(o,"password"),
            Plain=!always && !Yes(o,"tls"),Sni=Str(o,"servername") is ""?Str(o,"sni"):Str(o,"servername"),Insecure=Yes(o,"skip-cert-verify"),Alpn=Many(Child(o,"alpn")),
            Fingerprint=Str(o,"client-fingerprint"),PublicKey=Str(reality,"public-key"),ShortId=Str(reality,"short-id"),
            Encryption=type=="vless"?Str(o,"encryption"):null,Congestion=Str(o,"congestion-controller"),UdpRelay=Str(o,"udp-relay-mode")};
        n.Ports=Str(o,"ports") is ""?null:ServerLinks.Hopping(Str(o,"ports").Replace('/',','));
        n.Port=Str(o,"port")=="" && n.Ports!=null?int.Parse(n.Ports.Split(':')[0]):Port(o,"port");
        if(type=="hysteria")
        {
            if(Str(o,"protocol") is not ("" or "udp"))throw Bad();
            n.Secret=Str(o,"auth-str") is ""?Str(o,"auth_str"):Str(o,"auth-str");n.Obfs=Str(o,"obfs");
            n.Up=ServerLinks.Speed(Str(o,"up"));n.Down=ServerLinks.Speed(Str(o,"down"));
        }
        if(type=="hysteria2")n.Pin=Str(o,"fingerprint");
        if(type=="hysteria2" && Str(o,"obfs") is var obfs && obfs!="")n.Obfs=obfs=="salamander"?Str(o,"obfs-password"):throw Bad();
        if(type=="vmess"){n.Cipher=Str(o,"cipher") is ""?"auto":Str(o,"cipher");n.AlterId=Str(o,"alterId")==""?0:Port(o,"alterId");}
        if(type is "socks" or "http"){n.User=Str(o,"username");if(type=="socks" && !n.Plain)throw Bad();}
        if(type=="shadowsocks")
        {
            n.Plain=true;n.Cipher=ServerLinks.Method(Str(o,"cipher"));
            var opts=Child(o,"plugin-opts");
            string plugin=Str(o,"plugin");
            ServerLinks.Plug(n,plugin,plugin switch {
                "obfs"=>"obfs="+Str(opts,"mode")+(Str(opts,"host")==""?"":";obfs-host="+Str(opts,"host")),
                "v2ray-plugin"=>"mode="+Str(opts,"mode")+(Yes(opts,"tls")?";tls":"")+(Str(opts,"host")==""?"":";host="+Str(opts,"host"))+(Str(opts,"path")==""?"":";path="+Str(opts,"path")),
                _=>null});
        }
        if(network is not ("" or "tcp"))
        {
            // In Clash "http" is the header of raw TCP, while "h2" is HTTP/2.
            var opts=Child(o,network+"-opts");
            bool upgrade=network=="ws" && Yes(opts,"v2ray-http-upgrade");
            if(network=="http")ServerLinks.SetNetwork(n,"tcp","http",null);
            else ServerLinks.SetNetwork(n,upgrade?"httpupgrade":network,"",Str(opts,"grpc-service-name"));
            if(n.Network!="grpc")
            {
                n.Path=Many(Child(opts,"path")).Split(',')[0];
                n.WebHost=Many(Child(opts,"host")) is var direct && direct!=""?direct:Host(Child(opts,"headers"));
                if(n.Network=="xhttp")n.Mode=Str(opts,"mode");
                if(n.Network=="ws" && Str(opts,"max-early-data") is var early && early is not ("" or "0"))n.Path=(n.Path==""?"/":n.Path)+"?ed="+early;
            }
        }
        return ServerLinks.Complete(n,Str(o,"name"),index);
    }
}

// The part of YAML that Clash lists use: nested maps and lists, flow collections, quoted and plain values.
// Anchors, tags and block text are not supported.
internal static class ClashList
{
    internal static bool Matches(string text)=>Regex.IsMatch(text,@"^proxies:\s*(?:#.*)?$",RegexOptions.Multiline);
    sealed record Line(int Indent,string Text);

    internal static JsonArray Proxies(string text)
    {
        var lines=new List<Line>();
        bool inside=false;
        foreach(var raw in text.Split('\n'))
        {
            string line=Comment(raw.TrimEnd());
            if(line.Trim()=="")continue;
            int indent=line.Length-line.TrimStart(' ').Length;
            if(indent==0 && !line.StartsWith('-')){if(inside)break;inside=line.StartsWith("proxies:",StringComparison.Ordinal);continue;}
            if(inside)lines.Add(new(indent,line.Trim()));
        }
        int at=0;
        return lines.Count==0?[]:Block(lines,ref at,lines[0].Indent,0) as JsonArray??throw Bad();
    }
    static InvalidDataException Bad()=>new("Не удалось прочитать список Clash.");
    static string Comment(string line)
    {
        char quote='\0';
        for(int i=0;i<line.Length;i++)
        {
            if(quote!='\0'){if(line[i]==quote)quote='\0';}
            else if(line[i] is '"' or '\'' && (i==0 || line[i-1] is ' ' or ',' or '{' or '[' or ':'))quote=line[i];
            else if(line[i]=='#' && (i==0 || line[i-1]==' '))return line[..i].TrimEnd();
        }
        return line;
    }
    static JsonNode? Block(List<Line> lines,ref int at,int indent,int depth)
    {
        if(depth>12)throw Bad();
        if(lines[at].Text=="-" || lines[at].Text.StartsWith("- ",StringComparison.Ordinal))
        {
            var list=new JsonArray();
            while(at<lines.Count && lines[at].Indent==indent && lines[at].Text.StartsWith('-'))
            {
                string rest=lines[at].Text[1..].TrimStart();
                int inner=indent+lines[at].Text.Length-rest.Length;
                if(rest==""){at++;list.Add(at<lines.Count && lines[at].Indent>indent?Block(lines,ref at,lines[at].Indent,depth+1):null);}
                else if(rest[0] is '{' or '[' || Key(rest,out _,out _)==false){at++;list.Add(Value(rest));}
                else{lines[at]=new(inner,rest);list.Add(Block(lines,ref at,inner,depth+1));}
            }
            return list;
        }
        var map=new JsonObject();
        while(at<lines.Count && lines[at].Indent==indent && !lines[at].Text.StartsWith("- ",StringComparison.Ordinal))
        {
            if(!Key(lines[at].Text,out string key,out string value))throw Bad();
            at++;
            if(value!="")map[key]=Value(value);
            else if(at<lines.Count && (lines[at].Indent>indent || lines[at].Indent==indent && lines[at].Text.StartsWith("- ",StringComparison.Ordinal)))
                map[key]=Block(lines,ref at,lines[at].Indent,depth+1);
            else map[key]=null;
        }
        if(at<lines.Count && lines[at].Indent>indent)throw Bad();
        return map;
    }
    static bool Key(string text,out string key,out string value)
    {
        key=value="";
        int i=0;
        if(text[0] is '"' or '\'')
        {
            key=Quoted(text,ref i);
            if(i>=text.Length || text[i]!=':')return false;
        }
        else
        {
            for(;i<text.Length;i++)if(text[i]==':' && (i+1==text.Length || text[i+1]==' '))break;
            if(i==text.Length)return false;
            key=text[..i].Trim();
        }
        value=text[(i+1)..].Trim();
        return true;
    }
    static string Quoted(string text,ref int i)
    {
        char quote=text[i++];
        var result=new StringBuilder();
        while(true)
        {
            if(i>=text.Length)throw Bad();
            char c=text[i++];
            if(c==quote)
            {
                if(quote=='\'' && i<text.Length && text[i]=='\''){result.Append('\'');i++;continue;}
                return result.ToString();
            }
            if(c=='\\' && quote=='"')
            {
                if(i>=text.Length)throw Bad();
                c=text[i++];
                int digits=c switch {'x'=>2,'u'=>4,'U'=>8,_=>0};
                if(digits>0)
                {
                    if(i+digits>text.Length || !int.TryParse(text.AsSpan(i,digits),System.Globalization.NumberStyles.HexNumber,null,out int code) ||
                        code is <0 or >0x10ffff)throw Bad();
                    result.Append(code<0x10000?((char)code).ToString():char.ConvertFromUtf32(code));i+=digits;
                }
                else result.Append(c switch {'n'=>'\n','t'=>'\t','r'=>'\r','0'=>'\0',_=>c});
            }
            else result.Append(c);
        }
    }
    static JsonNode? Value(string text)
    {
        int i=0;
        var value=Flow(text,ref i,false,0);
        while(i<text.Length && text[i]==' ')i++;
        if(i!=text.Length)throw Bad();
        return value;
    }
    static JsonNode? Flow(string text,ref int i,bool nested,int depth)
    {
        void Space(ref int j){while(j<text.Length && text[j]==' ')j++;}
        Space(ref i);
        if(i>=text.Length)return null;
        if(depth>12)throw Bad();
        if(text[i] is '"' or '\'')return Quoted(text,ref i);
        if(text[i]=='[')
        {
            var list=new JsonArray();i++;
            while(true)
            {
                Space(ref i);
                if(i>=text.Length)throw Bad();
                if(text[i]==']'){i++;return list;}
                list.Add(Flow(text,ref i,true,depth+1));Space(ref i);
                if(i<text.Length && text[i]==',')i++;else if(i>=text.Length || text[i]!=']')throw Bad();
            }
        }
        if(text[i]=='{')
        {
            var map=new JsonObject();i++;
            while(true)
            {
                Space(ref i);
                if(i>=text.Length)throw Bad();
                if(text[i]=='}'){i++;return map;}
                string key;
                if(text[i] is '"' or '\'')key=Quoted(text,ref i);
                else{int from=i;while(i<text.Length && text[i] is not (':' or ',' or '}'))i++;key=text[from..i].Trim();}
                Space(ref i);
                if(i<text.Length && text[i]==':'){i++;map[key]=Flow(text,ref i,true,depth+1);}else map[key]=null;
                Space(ref i);
                if(i<text.Length && text[i]==',')i++;else if(i>=text.Length || text[i]!='}')throw Bad();
            }
        }
        int start=i;
        if(nested)while(i<text.Length && text[i] is not (',' or ']' or '}'))i++;else i=text.Length;
        string plain=text[start..i].Trim();
        return plain switch {""or"~"or"null"=>null,"true"or"True"=>true,"false"or"False"=>false,_=>plain};
    }
}
