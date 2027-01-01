using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Moonlithe;

// sing-box does not speak VLESS Encryption, XHTTP or the Xray masks. Such servers go through
// a local Xray-core: sing-box opens one authenticated loopback connection per server and
// Xray carries it further. Like ByeDPI, it runs without administrator rights.
internal sealed record Relay(int Port,string Key)
{
    internal static Relay Create()=>new(Engines.FreePort(),Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
    // Another program on this computer cannot use the listener: it does not know the key.
    string Id(VpnNode node)=>new Guid(HMACSHA256.HashData(Convert.FromHexString(Key),Encoding.UTF8.GetBytes(Name(node))).AsSpan(0,16)).ToString("D");
    // Only the connection counts: a label with a traffic counter changes on every update.
    static string Name(VpnNode node)
    {
        var fields=JsonSerializer.SerializeToNode(node)!.AsObject();
        fields.Remove(nameof(VpnNode.Name));fields.Remove(nameof(VpnNode.Anchor));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fields.ToJsonString())))[..32];
    }

    internal void Validate()
    {
        if(Port is <1 or >65535 || Key.Length!=64 || !Key.All(char.IsAsciiHexDigit))throw new InvalidDataException("Проверь параметры Xray.");
    }
    internal object Outbound(string tag,VpnNode node)=>new {type="vless",tag,server="127.0.0.1",server_port=Port,uuid=Id(node),flow="",packet_encoding="xudp"};

    internal static VpnNode[] Needed(IEnumerable<VpnNode?> nodes)=>nodes.OfType<VpnNode>().Where(n=>n.NeedsRelay).DistinctBy(Name).OrderBy(Name).ToArray();
    internal static async Task<ManagedChild?> Start(Relay relay,IEnumerable<VpnNode?> nodes)
    {
        var needed=Needed(nodes);
        return needed.Length==0?null:await Engines.StartRelay(relay.Configuration(needed),relay.Port);
    }

    internal string Configuration(IReadOnlyList<VpnNode> nodes)=>JsonSerializer.Serialize(new{
        log=new {loglevel="warning",access="none"},
        // A name must not go through the tunnel that is being opened, so Xray asks 1.1.1.1 itself.
        dns=new {servers=new[]{"https+local://1.1.1.1/dns-query"},queryStrategy="UseIP"},
        inbounds=new[]{new {tag="moon",listen="127.0.0.1",port=Port,protocol="vless",
            settings=new {decryption="none",clients=nodes.Select(n=>new {id=Id(n),email=Name(n)}).ToArray()}}},
        outbounds=nodes.Select(Outward).Append(new {tag="blocked",protocol="blackhole"}).ToArray(),
        routing=new {domainStrategy="AsIs",rules=nodes.Select(n=>(object)new {user=new[]{Name(n)},outboundTag=Name(n)})
            .Append(new {inboundTag=new[]{"moon"},outboundTag="blocked"}).ToArray()}
    });

    static object Outward(VpnNode n)
    {
        n.Validate();
        Dictionary<string,object> settings=new() {["address"]=n.Host,["port"]=n.Port};
        switch(n.Type)
        {
            case "vless":settings["id"]=n.Uuid;settings["flow"]=n.Flow;settings["encryption"]=n.Encryption??"none";break;
            case "vmess":settings["id"]=n.Uuid;settings["security"]=n.Cipher!;break;
            case "trojan":settings["password"]=n.Secret!;break;
            case "hysteria2":return Hysteria(n);
            default:throw new InvalidDataException("Неподдерживаемое сочетание параметров.");
        }
        Dictionary<string,object> stream=new()
        {
            ["network"]=n.Network switch {"tcp" or "http"=>"raw",var x=>x},
            ["security"]=n.PublicKey!=""?"reality":n.Plain?"none":"tls",
            ["sockopt"]=new {domainStrategy="UseIP"}
        };
        if(n.PublicKey!="")
        {
            Dictionary<string,object> reality=new() {["serverName"]=n.Sni,["publicKey"]=n.PublicKey,["shortId"]=n.ShortId,["fingerprint"]=n.Fingerprint};
            if(n.PostQuantum!=null)reality["mldsa65Verify"]=n.PostQuantum;
            stream["realitySettings"]=reality;
        }
        else if(!n.Plain)
        {
            Dictionary<string,object> tls=new() {["serverName"]=n.Sni,["fingerprint"]=n.Fingerprint==""?"chrome":n.Fingerprint};
            if(n.Alpn!=null)tls["alpn"]=n.Alpn.Split(',');
            if(n.Pin!=null)tls["pinnedPeerCertSha256"]=n.Pin;
            if(n.Ech!=null)tls["echConfigList"]=n.Ech;
            stream["tlsSettings"]=tls;
        }
        string path=n.Path??"/",host=n.WebHost??"";
        switch(n.Network)
        {
            case "grpc":stream["grpcSettings"]=new {serviceName=n.GrpcService,multiMode=n.MultiMode,authority=host};break;
            case "ws":stream["wsSettings"]=new {path,host};break;
            case "httpupgrade":stream["httpupgradeSettings"]=new {path,host};break;
            case "http":
                stream["rawSettings"]=new {header=new {type="http",request=new {path=new[]{path},
                    headers=host==""?new Dictionary<string,string[]>():new(){["Host"]=[host]}}}};
                break;
            case "xhttp":
                Dictionary<string,object> xhttp=new() {["path"]=path,["host"]=host,["mode"]=n.Mode??"auto"};
                if(n.Extra!=null)xhttp["extra"]=XraySettings.Xhttp(JsonNode.Parse(n.Extra))!;
                stream["xhttpSettings"]=xhttp;break;
        }
        if(n.Mask!=null)stream["finalmask"]=new {tcp=XraySettings.Masks(JsonNode.Parse(n.Mask))};
        else if(n.Fragment)stream["finalmask"]=new {tcp=new[]{new {type="fragment",settings=new {packets="tlshello",length="10-20",delay="0"}}}};
        return new {tag=Name(n),protocol=n.Type,settings,streamSettings=stream};
    }
    static object Hysteria(VpnNode n)
    {
        var masks=new List<object>();
        if(n.Obfs!=null)masks.Add(new {type="salamander",settings=new {password=n.Obfs}});
        if(n.Ports!=null)masks.Add(new {type="udphop",settings=new {mode="intervalLocal,intervalRemote",interval="30",remotePorts=n.Ports.Replace(':','-')}});
        return new {tag=Name(n),protocol="hysteria",settings=new {version=2,address=n.Host,port=n.Port},streamSettings=new {
            network="hysteria",security="tls",sockopt=new {domainStrategy="UseIP"},hysteriaSettings=new {version=2,auth=n.Secret},
            tlsSettings=new {serverName=n.Sni,alpn=(n.Alpn??"h3").Split(','),pinnedPeerCertSha256=n.Pin},finalmask=new {udp=masks}}};
    }
}

// Two sections of a server link are free-form JSON for Xray. Only known keys with plain values are copied:
// neighbouring settings can name files on this computer.
internal static class XraySettings
{
    static readonly string[] Plain=["xPaddingBytes","xPaddingObfsMode","xPaddingKey","xPaddingHeader","xPaddingPlacement","xPaddingMethod",
        "uplinkHTTPMethod","sessionIDPlacement","sessionIDKey","sessionIDTable","sessionIDLength","seqPlacement","seqKey","uplinkDataPlacement",
        "uplinkDataKey","uplinkChunkSize","noGRPCHeader","noSSEHeader","scMaxEachPostBytes","scMinPostsIntervalMs","scMaxBufferedPosts","scStreamUpServerSecs"];
    static readonly string[] Mux=["maxConcurrency","maxConnections","cMaxReuseTimes","hMaxRequestTimes","hMaxReusableSecs","hKeepAlivePeriod"];
    static readonly string[] Fragments=["packets","length","delay","lengths","delays","maxSplit"],Items=["delay","rand","randRange","type","packet","capture","reuse"];
    static InvalidDataException Bad()=>new("Неподдерживаемые настройки Xray.");

    static JsonNode Simple(JsonNode? value,int depth=0)
    {
        if(value is JsonValue)return value.DeepClone();
        if(value is JsonArray list && depth==0 && list.Count<=64)return new JsonArray(list.Select(x=>(JsonNode?)Simple(x,1)).ToArray());
        throw Bad();
    }
    static JsonObject Pick(JsonNode? source,string[] keys)
    {
        var result=new JsonObject();
        foreach(var (key,value) in source as JsonObject??throw Bad())
            if(value!=null && keys.Contains(key))result[key]=Simple(value);
        return result;
    }
    internal static JsonObject? Xhttp(JsonNode? extra)
    {
        if(extra is not JsonObject source)return null;
        // A separate server for downloads is a second connection with its own settings.
        if(source["downloadSettings"]!=null)throw Bad();
        var result=Pick(new JsonObject(source.Where(p=>p.Key is not ("headers" or "xmux")).Select(p=>KeyValuePair.Create(p.Key,p.Value?.DeepClone()))),Plain);
        if(source["xmux"] is JsonObject mux)result["xmux"]=Pick(mux,Mux);
        if(source["headers"] is JsonObject headers)
        {
            var copy=new JsonObject();
            foreach(var (key,value) in headers)
                if(!key.Equals("host",StringComparison.OrdinalIgnoreCase) && value is JsonValue v && v.TryGetValue(out string? text) && copy.Count<32)copy[key]=text;
            result["headers"]=copy;
        }
        return result;
    }
    internal static JsonArray Masks(JsonNode? mask)
    {
        var result=new JsonArray();
        if(mask is null)return result;
        var source=mask as JsonArray??(mask as JsonObject??throw Bad())["tcp"] as JsonArray;
        if(source==null || source.Count is 0 or >8)throw Bad();
        foreach(var item in source)
        {
            var settings=item?["settings"] as JsonObject??throw Bad();
            string type=item!["type"]?.GetValue<string>()??"";
            JsonObject copy;
            if(type=="fragment")
                copy=Pick(settings,Fragments);
            else if(type=="header-custom")
            {
                copy=[];
                foreach(string side in new[]{"clients","servers","errors"})
                {
                    if(settings[side] is null)continue;
                    if(settings[side] is not JsonArray {Count:<=16} groups)throw Bad();
                    copy[side]=new JsonArray(groups.Select(g=>g is JsonArray {Count:<=16} list
                        ?(JsonNode?)new JsonArray(list.Select(x=>x?["transform"]==null?(JsonNode?)Pick(x,Items):throw Bad()).ToArray()):throw Bad()).ToArray());
                }
            }
            else throw Bad();
            result.Add(new JsonObject{["type"]=type,["settings"]=copy});
        }
        return result;
    }
}
