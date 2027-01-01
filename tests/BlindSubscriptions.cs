using Moonlithe;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static partial class Tests
{
    // Written from README only, without reading the program: every expected value comes from README or from the public format
    // of the link itself.
    static class BlindSubscriptions
    {
        internal static void Run()
        {
            LinkFields();ListFormats();XrayJson();SingBoxJson();ClashAndSip();KeyFiles();EngineAccepts().GetAwaiter().GetResult();
            AppLinks().GetAwaiter().GetResult();Refusals();Limits().GetAwaiter().GetResult();PrivateAddresses().GetAwaiter().GetResult();
            ProviderSettings();Weak();ProviderData();DeviceId().GetAwaiter().GetResult();Refresh().GetAwaiter().GetResult();Several();ChoiceOf();
            StoredFiles();Adoption();CountryChecks();Secrets().GetAwaiter().GetResult();
        }

        const string Id="b831381d-6324-4d53-ad4f-8cda48b30811",Home="https://p.example.org/s/TOKEN77";
        // Fixed keys: 32 bytes each, so a mismatch is reproducible. Pub is the unpadded base64url form of REALITY links.
        static readonly string Priv=Convert.ToBase64String([..Enumerable.Range(1,32).Select(i=>(byte)(i*7))]),Peer=Convert.ToBase64String([..Enumerable.Range(1,32).Select(i=>(byte)(i*5+3))]),
            Psk=Convert.ToBase64String([..Enumerable.Range(1,32).Select(i=>(byte)(i*3+9))]);
        static readonly string Pub=Peer.TrimEnd('=').Replace('+','-').Replace('/','_');
        static readonly List<VpnNode> Every=[];
        static string Esc(string s)=>Uri.EscapeDataString(s);
        static void Is(string label,object? got,object? want){string a=got?.ToString()??"",b=want?.ToString()??"";Check(a==b,a==b?label:$"{label} (expected '{b}', got '{a}')");}
        // What the engine receives: the sing-box outbound, or the outbound of Xray where README says that Xray serves the server.
        static JsonElement Wire(VpnNode n)=>n.NeedsRelay?JsonDocument.Parse(Relay.Create().Configuration([n])).RootElement.GetProperty("outbounds")[0]:JsonSerializer.SerializeToElement(n.Outbound("t"));
        static string At(JsonElement e,string path)
        {
            foreach(string key in path.Split('.'))
                if(e.ValueKind==JsonValueKind.Array&&int.TryParse(key,out int i)&&i<e.GetArrayLength())e=e[i];
                else if(e.ValueKind!=JsonValueKind.Object||!e.TryGetProperty(key,out e))return "";
            return e.ValueKind==JsonValueKind.String?e.GetString()!:e.GetRawText();
        }
        static string Differs(VpnNode n,string[] fields)
        {
            var wire=Wire(n);
            return string.Join("; ",fields.Select(f=>f.Split('=',2)).Where(f=>At(wire,f[0])!=f[1]).Select(f=>$"{f[0]} expected '{f[1]}', got '{At(wire,f[0])}'"));
        }
        static void Wired(string label,VpnNode n,params string[] fields){Every.Add(n);string bad=Differs(n,fields);Check(bad=="",label+(bad==""?"":": "+bad));}
        static void Wired(string label,string text,params string[] fields)
        {
            VpnNode n;try{n=SubscriptionParser.Parse(text).Nodes.Single();}catch(Exception e){Check(false,$"{label} ({e.GetType().Name}: {e.Message})");return;}
            Wired(label,n,fields);
        }
        static void NotRead(string label,string text)=>Throws(()=>SubscriptionParser.Parse(text),label);
        static string? Error(Action work){try{work();return null;}catch(Exception e){return e.Message;}}
        static async Task<string?> Error(Func<Task> work){try{await work();return null;}catch(Exception e){return e.Message;}}
        static string Vless(string name,string host,string query="security=tls&sni=t.example.org")=>$"vless://{Id}@{host}:443?{query}#{Esc(name)}";
        static Subscription Listed(string source,params (string Name,string Host)[] servers)=>SubscriptionParser.Parse(string.Join('\n',servers.Select(s=>Vless(s.Name,s.Host))))with{Source=source,Refresh=true,Active=true};
        static PingReport Pinged(params int?[] ms)=>new(DateTimeOffset.UtcNow,false,ms);
        // An ECHConfigList as DNS publishes it: X25519 key, HKDF-SHA256, AES-128-GCM, public name.
        static string Ech()
        {
            byte[] name=Encoding.ASCII.GetBytes("public.example.org"),body=[7,0,0x20,0,32,..Convert.FromBase64String(Peer),0,4,0,1,0,1,0,(byte)name.Length,..name,0,0];
            return Convert.ToBase64String([0,(byte)(body.Length+4),0xfe,0x0d,0,(byte)body.Length,..body]);
        }
        // Amnezia: base64url(4 bytes big-endian length + zlib(JSON)).
        static string Amnezia(string json)
        {
            byte[] raw=Encoding.UTF8.GetBytes(json);using var pack=new MemoryStream();pack.Write([(byte)(raw.Length>>24),(byte)(raw.Length>>16),(byte)(raw.Length>>8),(byte)raw.Length]);
            using(var zip=new ZLibStream(pack,CompressionLevel.Optimal,true))zip.Write(raw);
            return "vpn://"+Convert.ToBase64String(pack.ToArray()).TrimEnd('=').Replace('+','-').Replace('/','_');
        }

        static void LinkFields()
        {
            string[] at=["type=vless","server=one.example.org","server_port=443","uuid="+Id];
            string tls=$"vless://{Id}@one.example.org:443?encryption=none&security=tls&sni=sni.example.org&fp=firefox",pq="mlkem768x25519plus.native.0rtt."+Pub;
            Wired("VLESS REALITY with Vision",$"vless://{Id}@one.example.org:443?encryption=none&flow=xtls-rprx-vision&security=reality&type=tcp&fp=chrome&sni=sni.example.org&pbk={Pub}&sid=6ba85179e30d4fc2&spx=%2F#A",[..at,"flow=xtls-rprx-vision","tls.enabled=true","tls.server_name=sni.example.org","tls.reality.enabled=true","tls.reality.public_key="+Pub,"tls.reality.short_id=6ba85179e30d4fc2","tls.utls.fingerprint=chrome","tls.insecure=","transport="]);
            Wired("VLESS WebSocket with early data",tls+"&type=ws&host=cdn.example.org&path=%2Fws%3Fed%3D2048#B",[..at,"tls.server_name=sni.example.org","tls.utls.fingerprint=firefox",
                "transport.type=ws","transport.path=/ws","transport.headers.Host=cdn.example.org","transport.max_early_data=2048","transport.early_data_header_name=Sec-WebSocket-Protocol"]);
            Wired("VLESS TLS over TCP with ALPN",tls+"&type=tcp&alpn=h2%2Chttp%2F1.1#A",[..at,"tls.server_name=sni.example.org","tls.alpn=[\"h2\",\"http/1.1\"]","transport="]);
            Wired("VLESS gRPC",tls+"&type=grpc&serviceName=my%2Fsvc&mode=gun#C",[..at,"transport.type=grpc","transport.service_name=my/svc"]);
            Wired("VLESS gRPC in the multi mode goes to Xray",tls+"&type=grpc&serviceName=svc&mode=multi#C","streamSettings.network=grpc","streamSettings.grpcSettings.serviceName=svc","streamSettings.grpcSettings.multiMode=true");
            Wired("VLESS HTTPUpgrade",tls+"&type=httpupgrade&host=cdn.example.org&path=%2Fup#D",[..at,"transport.type=httpupgrade","transport.host=cdn.example.org","transport.path=/up"]);
            Wired("VLESS HTTP/2",tls+"&type=http&host=cdn.example.org&path=%2Fh2#E",[..at,"transport.type=http","transport.host=[\"cdn.example.org\"]","transport.path=/h2"]);
            // README lists QUIC among the transports. It is the carrier of Hysteria and TUIC; under VLESS it is refused, never replaced by TCP.
            NotRead("VLESS over QUIC is refused",$"vless://{Id}@one.example.org:443?security=tls&sni=sni.example.org&type=quic#F");
            Wired("VLESS XHTTP goes to Xray",tls+"&type=xhttp&host=cdn.example.org&path=%2Fx&mode=packet-up&extra="+Esc("{\"xPaddingBytes\":\"100-200\"}")+"#G","protocol=vless",
                "settings.address=one.example.org","settings.port=443","settings.id="+Id,"streamSettings.network=xhttp","streamSettings.security=tls",
                "streamSettings.tlsSettings.serverName=sni.example.org","streamSettings.tlsSettings.fingerprint=firefox","streamSettings.xhttpSettings.host=cdn.example.org",
                "streamSettings.xhttpSettings.path=/x","streamSettings.xhttpSettings.mode=packet-up","streamSettings.xhttpSettings.extra.xPaddingBytes=100-200");
            Wired("VLESS XHTTP with REALITY",$"vless://{Id}@one.example.org:443?security=reality&sni=sni.example.org&pbk={Pub}&sid=ab12&fp=chrome&type=xhttp&path=%2Fx#H",
                "streamSettings.security=reality","streamSettings.realitySettings.serverName=sni.example.org","streamSettings.realitySettings.shortId=ab12","streamSettings.xhttpSettings.path=/x");
            Wired("VLESS Encryption goes to Xray",$"vless://{Id}@one.example.org:443?encryption={pq}&flow=xtls-rprx-vision&security=none&type=tcp#I","settings.id="+Id,"settings.encryption="+pq,"settings.flow=xtls-rprx-vision");
            // README names ECH and TLS splitting without saying which engine does it, so these two look for the values and not for their place.
            foreach(var (label,extra,want) in new[]{("ECH","ech="+Esc(Ech()),new[]{Ech()}),("TLS splitting","fragment="+Esc("100-200,10-20,tlshello"),["tlshello","100-200","10-20"])})
            {
                var n=SubscriptionParser.Parse(tls+"&type=tcp&"+extra+"#J").Nodes[0];Every.Add(n);string wire=Wire(n).GetRawText().Replace("\\u002B","+");
                Check(want.Append("sni.example.org").Append("one.example.org").Append(Id).All(wire.Contains),label+" of a link reaches the engine");
            }
            Wired("VLESS on an IPv6 address",$"vless://{Id}@[2a01:4f8:c0c:1::5]:8443?security=tls&sni=sni.example.org#K","server=2a01:4f8:c0c:1::5","server_port=8443");
            string Vm(string fields)=>"vmess://"+B64("{\"v\":\"2\",\"ps\":\"M\",\"add\":\"vm.example.org\",\"id\":\""+Id+"\","+fields+"}");
            string[] vm=["type=vmess","server=vm.example.org","server_port=8443","uuid="+Id];
            Wired("VMess WebSocket TLS",Vm("\"port\":\"8443\",\"aid\":\"0\",\"scy\":\"chacha20-poly1305\",\"net\":\"ws\",\"type\":\"none\",\"host\":\"cdn.example.org\",\"path\":\"/vm\",\"tls\":\"tls\",\"sni\":\"sni.example.org\",\"fp\":\"chrome\""),[..vm,"alter_id=0","security=chacha20-poly1305","tls.server_name=sni.example.org","tls.utls.fingerprint=chrome","transport.type=ws","transport.path=/vm","transport.headers.Host=cdn.example.org"]);
            Wired("VMess with numbers instead of strings",Vm("\"port\":8443,\"aid\":4,\"net\":\"tcp\",\"type\":\"none\",\"tls\":\"\""),[..vm,"alter_id=4","tls=","transport="]);
            Wired("VMess gRPC keeps the service name of the path field",Vm("\"port\":8443,\"aid\":0,\"net\":\"grpc\",\"path\":\"svc\",\"tls\":\"tls\",\"sni\":\"sni.example.org\""),
                [..vm,"transport.type=grpc","transport.service_name=svc"]);
            Wired("VMess HTTP/2",Vm("\"port\":8443,\"aid\":0,\"net\":\"h2\",\"host\":\"cdn.example.org\",\"path\":\"/h\",\"tls\":\"tls\",\"sni\":\"sni.example.org\""),
                [..vm,"transport.type=http","transport.host=[\"cdn.example.org\"]","transport.path=/h"]);
            Wired("Trojan uses TLS without a word about it","trojan://pa%40s%3As%2F@tr.example.org:443#T","type=trojan","server=tr.example.org","password=pa@s:s/","tls.enabled=true",
                "tls.server_name=tr.example.org","tls.insecure=");
            Wired("Trojan gRPC","trojan://pw@tr.example.org:443?security=tls&sni=sni.example.org&type=grpc&serviceName=svc#T","password=pw","tls.server_name=sni.example.org","transport.type=grpc","transport.service_name=svc");
            Wired("Trojan with the old name of SNI","trojan://pw@tr.example.org:443?peer=sni.example.org&type=ws&path=%2Ft&host=cdn.example.org#T","tls.server_name=sni.example.org",
                "transport.path=/t","transport.headers.Host=cdn.example.org");
            string user=B64("chacha20-ietf-poly1305:pa:ss/?~").TrimEnd('=').Replace('+','-').Replace('/','_');string[] ss=["type=shadowsocks","server=ss.example.org","server_port=8388"];
            Wired("Shadowsocks SIP002",$"ss://{user}@ss.example.org:8388#S",[..ss,"method=chacha20-ietf-poly1305","password=pa:ss/?~"]);
            Wired("Shadowsocks of the old form","ss://"+B64("aes-256-gcm:p@ss@ss.example.org:8388")+"#S",[..ss,"method=aes-256-gcm","password=p@ss"]);
            string k16=Convert.ToBase64String(new byte[]{251,239,190,1,2,3,4,5,6,7,8,9,10,11,12,13});
            Wired("Shadowsocks 2022 with two keys",$"ss://2022-blake3-aes-128-gcm:{Esc(k16+":"+k16)}@ss.example.org:8388#S",[..ss,"method=2022-blake3-aes-128-gcm",$"password={k16}:{k16}"]);
            Wired("Shadowsocks with a plugin","ss://"+B64("aes-128-gcm:pw")+"@ss.example.org:8388/?plugin="+Esc("obfs-local;obfs=tls;obfs-host=bing.example.org")+"#S",
                [..ss,"password=pw","plugin=obfs-local","plugin_opts=obfs=tls;obfs-host=bing.example.org"]);
            Wired("Hysteria","hysteria://hy.example.org:36712?protocol=udp&auth=pwd&peer=sni.example.org&upmbps=50&downmbps=200&alpn=hysteria&obfs=xplus&obfsParam=mask#H","type=hysteria",
                "server=hy.example.org","server_port=36712","auth_str=pwd","tls.server_name=sni.example.org","tls.alpn=[\"hysteria\"]","up_mbps=50","down_mbps=200","obfs=mask","tls.insecure=");
            Wired("Hysteria2 with a mask and port hopping","hysteria2://us%40er@hy.example.org:443/?sni=sni.example.org&obfs=salamander&obfs-password=mask&mport=20000-30000#H","type=hysteria2",
                "server=hy.example.org","password=us@er","tls.server_name=sni.example.org","obfs.type=salamander","obfs.password=mask","server_ports=[\"20000:30000\"]","tls.insecure=");
            Wired("hy2 with several ports in the address","hy2://user:pwd@hy.example.org:8443,20000-30000/?sni=sni.example.org#H","password=user:pwd","server_ports=[\"8443:8443\",\"20000:30000\"]");
            Wired("TUIC",$"tuic://{Id}:pwd@tu.example.org:8443?congestion_control=bbr&udp_relay_mode=quic&alpn=h3&sni=sni.example.org#T","type=tuic","server=tu.example.org","server_port=8443",
                "uuid="+Id,"password=pwd","congestion_control=bbr","udp_relay_mode=quic","tls.alpn=[\"h3\"]","tls.server_name=sni.example.org");
            Wired("AnyTLS","anytls://pwd@an.example.org:8443/?sni=sni.example.org#N","type=anytls","server=an.example.org","server_port=8443","password=pwd","tls.enabled=true","tls.server_name=sni.example.org","tls.insecure=");
            Wired("WireGuard link",$"wireguard://{Esc(Priv)}@wg.example.org:51820?publickey={Esc(Peer)}&presharedkey={Esc(Psk)}&address={Esc("10.0.0.2/32")}&mtu=1280&reserved=1,2,3#W",
                "type=wireguard","private_key="+Priv,"address=[\"10.0.0.2/32\"]","mtu=1280","peers.0.address=wg.example.org","peers.0.port=51820","peers.0.public_key="+Peer,
                "peers.0.pre_shared_key="+Psk,"peers.0.reserved=[1,2,3]");
            foreach(string link in (string[])["socks5://user:p%40w@so.example.org:1080#O","socks://"+B64("user:p@w")+"@so.example.org:1080#O"])Wired("SOCKS5 "+link[..7],link,"type=socks","version=5",
                "server=so.example.org","server_port=1080","username=user","password=p@w");
            Wired("HTTP proxy","http://user:pw@ht.example.org:8080#P","type=http","server=ht.example.org","server_port=8080","username=user","password=pw","tls=");
            Wired("HTTP proxy over TLS","https://user:pw@ht.example.org:8443#P","type=http","server_port=8443","tls.enabled=true","tls.server_name=ht.example.org");
        }
        static void ListFormats()
        {
            // The raw names give both special characters of Base64, so the two alphabets really differ.
            string plain=string.Join("\r\n",[Vless("","one.example.org")+"Нидерланды ~~~~~~?????","trojan://pw@two.example.org:443#Tokyo","ss://"+B64("aes-256-gcm:pw")+"@three.example.org:8388#Paris"]),code=B64(plain);
            Check(code.Contains('+')&&code.Contains('/')&&code.EndsWith('='),"the sample list needs both alphabets and padding");
            string url=code.Replace('+','-').Replace('/','_');string Broken(string s)=>string.Join("\r\n",s.Chunk(76).Select(c=>new string(c)));
            foreach(var (label,text) in new[]{("plain",plain),("Base64",code),("without padding",code.TrimEnd('=')),("URL alphabet",url),("URL alphabet without padding",url.TrimEnd('=')),
                ("in lines of 76",Broken(code)),("URL alphabet in lines without padding",Broken(url.TrimEnd('='))),("with a mark and blank lines","\uFEFF\r\n"+code+"\n\n")})
            {
                string got;try{got=string.Join(',',SubscriptionParser.Parse(text).Nodes.Select(n=>$"{n.Protocol} {n.Host}"));}catch(Exception e){got=e.GetType().Name;}
                Is("list "+label,got,"VLESS one.example.org,Trojan two.example.org,Shadowsocks three.example.org");
            }
            Is("names of a Base64 list are read as UTF-8",Countries.Of(SubscriptionParser.Parse(code).Nodes[0]).Code,"NL");
            var mixed=SubscriptionParser.Parse(Vless("Good","one.example.org")+"\nssr://abcdef\n"+Vless("Also","two.example.org"));
            Is("an unknown protocol in a list is counted and leaves the others",$"{mixed.Nodes.Count}/{mixed.Skipped}","2/1");
        }
        static string XrayFile(string outbound,string more="")=>$$$"""{"remarks":"Берлин","dns":{"servers":["9.9.9.9"]},"inbounds":[{"port":10808,"listen":"0.0.0.0","protocol":"socks"}],"outbounds":[{{{outbound}}},{{{more}}}{"tag":"direct","protocol":"freedom"},{"tag":"block","protocol":"blackhole"}],"routing":{"rules":[{"domain":["provider-rule.example.org"],"outboundTag":"direct"}]}}""";
        static string XrayVless(string stream,string flow="")=>$$$"""{"tag":"proxy","protocol":"vless","settings":{"vnext":[{"address":"one.example.org","port":443,"users":[{"id":"{{{Id}}}","encryption":"none","flow":"{{{flow}}}"}]}]},"streamSettings":{{{stream}}}}""";
        static void XrayJson()
        {
            string tls="\"security\":\"tls\",\"tlsSettings\":{\"serverName\":\"sni.example.org\",\"fingerprint\":\"chrome\",\"alpn\":[\"h2\",\"http/1.1\"]}";
            Wired("Xray JSON VLESS REALITY",XrayFile(XrayVless($$$"""{"network":"tcp","security":"reality","realitySettings":{"serverName":"sni.example.org","fingerprint":"chrome","publicKey":"{{{Pub}}}","shortId":"ab12","spiderX":"/"}}""","xtls-rprx-vision")),"server=one.example.org","server_port=443","uuid="+Id,"flow=xtls-rprx-vision","tls.server_name=sni.example.org","tls.reality.public_key="+Pub,"tls.reality.short_id=ab12","tls.utls.fingerprint=chrome");
            Wired("Xray JSON WebSocket",XrayFile(XrayVless($$$"""{"network":"ws",{{{tls}}},"wsSettings":{"path":"/ws","headers":{"Host":"cdn.example.org"} } }""")),"transport.type=ws","transport.path=/ws","transport.headers.Host=cdn.example.org","tls.server_name=sni.example.org");
            Wired("Xray JSON gRPC",XrayFile(XrayVless($$$"""{"network":"grpc",{{{tls}}},"grpcSettings":{"serviceName":"svc"} }""")),"transport.type=grpc","transport.service_name=svc");
            Wired("Xray JSON HTTPUpgrade",XrayFile(XrayVless($$$"""{"network":"httpupgrade",{{{tls}}},"httpupgradeSettings":{"path":"/up","host":"cdn.example.org"} }""")),"transport.type=httpupgrade","transport.path=/up","transport.host=cdn.example.org");
            Wired("Xray JSON XHTTP",XrayFile(XrayVless($$$"""{"network":"xhttp",{{{tls}}},"xhttpSettings":{"path":"/x","host":"cdn.example.org","mode":"stream-one"} }""")),"streamSettings.network=xhttp","streamSettings.xhttpSettings.path=/x","streamSettings.xhttpSettings.host=cdn.example.org","streamSettings.xhttpSettings.mode=stream-one","streamSettings.tlsSettings.serverName=sni.example.org");
            Wired("Xray JSON Trojan",XrayFile($$$"""{"protocol":"trojan","settings":{"servers":[{"address":"tr.example.org","port":8443,"password":"pw"}]},"streamSettings":{"network":"tcp",{{{tls}}} } }"""),"type=trojan","server=tr.example.org","server_port=8443","password=pw","tls.server_name=sni.example.org","tls.alpn=[\"h2\",\"http/1.1\"]");
            Wired("Xray JSON Shadowsocks",XrayFile("""{"protocol":"shadowsocks","settings":{"servers":[{"address":"ss.example.org","port":8388,"method":"aes-256-gcm","password":"pw"}]}}"""),"type=shadowsocks","server=ss.example.org","method=aes-256-gcm","password=pw");
            Wired("Xray JSON VMess",XrayFile($$$"""{"protocol":"vmess","settings":{"vnext":[{"address":"vm.example.org","port":443,"users":[{"id":"{{{Id}}}","alterId":0,"security":"aes-128-gcm"}]}]},"streamSettings":{"network":"tcp",{{{tls}}} } }"""),"type=vmess","server=vm.example.org","uuid="+Id,"security=aes-128-gcm","tls.enabled=true");
            // The usual way of Xray clients to split the TLS hello: the server is reached through a freedom outbound with "fragment".
            // Moonlithe does not read it. Then the server must be refused: without the splitting it would be used in another way than the provider asked for.
            string cut=XrayFile(XrayVless($$$"""{"network":"tcp",{{{tls}}},"sockopt":{"dialerProxy":"cut"} }"""),"""{"tag":"cut","protocol":"freedom","settings":{"fragment":{"packets":"tlshello","length":"100-200","interval":"10-20"} } },""");string? refused=Error(()=>SubscriptionParser.Parse(cut));
            Check(refused!=null||Wire(SubscriptionParser.Parse(cut).Nodes[0]).GetRawText() is var split&&split.Contains("tlshello")&&split.Contains("100-200"),
                "TLS splitting of an Xray file is not lost");
            var many=SubscriptionParser.Parse("["+XrayFile(XrayVless($$$"""{"network":"tcp",{{{tls}}} }"""))+","+XrayFile(XrayVless($$$"""{"network":"tcp",{{{tls}}} }""")).Replace("Берлин","Париж").Replace("one.","two.")+"]");
            Is("a list of Xray files gives one named server each",string.Join(',',many.Nodes.Select(n=>n.Host+" "+Countries.Of(n).Code)),"one.example.org DE,two.example.org FR");
        }
        static string BoxFile(string outbound)=>$$$"""{"log":{"level":"debug"},"dns":{"servers":[{"type":"udp","tag":"own","server":"9.9.9.9"}]},"experimental":{"clash_api":{"external_controller":"0.0.0.0:9090"}},"inbounds":[{"type":"mixed","listen":"0.0.0.0","listen_port":10808}],"outbounds":[{"type":"selector","tag":"all","outbounds":["X"]},{{{outbound}}},{"type":"direct","tag":"direct"}],"route":{"rules":[{"domain":["provider-rule.example.org"],"outbound":"direct"}]}}""";
        static void SingBoxJson()
        {
            string tls="\"tls\":{\"enabled\":true,\"server_name\":\"sni.example.org\"}";string Item(string type,string fields)=>$$$"""{"type":"{{{type}}}","tag":"X","server":"one.example.org",{{{fields}}}}""";string[] at=["server=one.example.org","server_port=443"];
            Wired("sing-box JSON VLESS REALITY",BoxFile(Item("vless",$$$"""
            "server_port":443,"uuid":"{{{Id}}}","flow":"xtls-rprx-vision","tls":{"enabled":true,"server_name":"sni.example.org","utls":{"enabled":true,"fingerprint":"safari"},"reality":{"enabled":true,"public_key":"{{{Pub}}}","short_id":"ab12"} }
            """)),[..at,"uuid="+Id,"flow=xtls-rprx-vision","tls.reality.public_key="+Pub,"tls.reality.short_id=ab12","tls.utls.fingerprint=safari"]);
            Wired("sing-box JSON VMess WebSocket",BoxFile(Item("vmess",$"\"server_port\":443,\"uuid\":\"{Id}\",\"security\":\"auto\",{tls},\"transport\":{{\"type\":\"ws\",\"path\":\"/w\",\"headers\":{{\"Host\":\"cdn.example.org\"}}}}")),[..at,"uuid="+Id,"transport.path=/w","transport.headers.Host=cdn.example.org","tls.server_name=sni.example.org"]);
            Wired("sing-box JSON Hysteria2 with port hopping",BoxFile(Item("hysteria2","\"server_ports\":[\"20000:30000\"],\"password\":\"pw\",\"obfs\":{\"type\":\"salamander\",\"password\":\"mask\"},"+tls)),"server=one.example.org","password=pw","server_ports=[\"20000:30000\"]","obfs.type=salamander","obfs.password=mask");
            Wired("sing-box JSON TUIC",BoxFile(Item("tuic",$"\"server_port\":443,\"uuid\":\"{Id}\",\"password\":\"pw\",\"congestion_control\":\"cubic\",\"udp_relay_mode\":\"quic\",{tls}")),
                [..at,"uuid="+Id,"password=pw","congestion_control=cubic","udp_relay_mode=quic"]);
            Wired("sing-box JSON AnyTLS with a split TLS hello",BoxFile(Item("anytls","\"server_port\":443,\"password\":\"pw\",\"tls\":{\"enabled\":true,\"server_name\":\"sni.example.org\",\"fragment\":true}")),[..at,"type=anytls","password=pw","tls.fragment=true"]);
            Wired("sing-box JSON Hysteria",BoxFile(Item("hysteria","\"server_port\":443,\"up_mbps\":50,\"down_mbps\":100,\"auth_str\":\"pw\",\"obfs\":\"mask\","+tls)),[..at,"auth_str=pw","obfs=mask","up_mbps=50","down_mbps=100"]);
            Wired("sing-box JSON Shadowsocks",BoxFile(Item("shadowsocks","\"server_port\":443,\"method\":\"aes-128-gcm\",\"password\":\"pw\"")),[..at,"method=aes-128-gcm","password=pw"]);
            Wired("sing-box JSON SOCKS and HTTP",BoxFile(Item("socks","\"server_port\":443,\"version\":\"5\",\"username\":\"u\",\"password\":\"pw\"")),[..at,"type=socks","username=u","password=pw"]);
            NotRead("VLESS over QUIC is refused in sing-box JSON too",BoxFile(Item("vless",$"\"server_port\":443,\"uuid\":\"{Id}\",{tls},\"transport\":{{\"type\":\"quic\"}}")));
            Wired("sing-box JSON WireGuard endpoint",$$$"""{"endpoints":[{"type":"wireguard","tag":"W","address":["10.0.0.2/32"],"private_key":"{{{Priv}}}","listen_port":51999,"mtu":1280,"peers":[{"address":"wg.example.org","port":51820,"public_key":"{{{Peer}}}","pre_shared_key":"{{{Psk}}}","allowed_ips":["0.0.0.0/0"]}]}],"outbounds":[{"type":"direct","tag":"direct"}]}""","type=wireguard","private_key="+Priv,"mtu=1280","peers.0.address=wg.example.org","peers.0.public_key="+Peer,"peers.0.pre_shared_key="+Psk,"listen_port=");
        }
        static void ClashAndSip()
        {
            string yaml=$$$"""
            mixed-port: 7890
            dns:
              enable: true
              nameserver: [9.9.9.9]
            proxies:
              - {name: "🇩🇪 Vless", type: vless, server: one.example.org, port: 443, uuid: {{{Id}}}, network: tcp, tls: true, udp: true, flow: xtls-rprx-vision, servername: sni.example.org, reality-opts: {public-key: {{{Pub}}}, short-id: "0123"}, client-fingerprint: chrome}
              - name: Vmess # a comment
                type: vmess
                server: vm.example.org
                port: 8443
                uuid: {{{Id}}}
                alterId: 0
                cipher: auto
                tls: true
                servername: 'sni.example.org'
                network: ws
                ws-opts:
                  path: "/ws"
                  headers:
                    Host: cdn.example.org
              - {name: Trojan, type: trojan, server: tr.example.org, port: 443, password: "p#w: 1", sni: sni.example.org, network: grpc, grpc-opts: {grpc-service-name: svc}}
              - {name: Ss, type: ss, server: ss.example.org, port: 8388, cipher: aes-256-gcm, password: pw, plugin: obfs, plugin-opts: {mode: tls, host: bing.example.org}}
              - {name: Hy2, type: hysteria2, server: hy.example.org, port: 443, ports: 20000-30000, password: pw, sni: sni.example.org, obfs: salamander, obfs-password: mask}
              - {name: Tuic, type: tuic, server: tu.example.org, port: 443, uuid: {{{Id}}}, password: pw, alpn: [h3], congestion-controller: bbr, udp-relay-mode: native, sni: sni.example.org}
              - {name: Any, type: anytls, server: an.example.org, port: 443, password: pw, sni: sni.example.org}
              - {name: Wg, type: wireguard, server: wg.example.org, port: 51820, ip: 10.0.0.2, private-key: "{{{Priv}}}", public-key: "{{{Peer}}}", pre-shared-key: "{{{Psk}}}", mtu: 1280}
              - {name: Socks, type: socks5, server: so.example.org, port: 1080, username: u, password: pw}
              - {name: Http, type: http, server: ht.example.org, port: 8443, username: u, password: pw, tls: true, sni: sni.example.org}
              - {name: Snell, type: snell, server: sn.example.org, port: 443, psk: pw}
            proxy-groups:
              - {name: Auto, type: select, proxies: [Vmess]}
            rules:
              - DOMAIN,provider-rule.example.org,DIRECT
            """;
            var list=SubscriptionParser.Parse(yaml);Is("Clash list reads all servers and counts the unknown one",$"{list.Nodes.Count}/{list.Skipped}","10/1");
            string[][] want=[["type=vless","server=one.example.org","uuid="+Id,"flow=xtls-rprx-vision","tls.server_name=sni.example.org","tls.reality.public_key="+Pub,"tls.reality.short_id=0123","tls.utls.fingerprint=chrome"],
                ["type=vmess","server=vm.example.org","server_port=8443","uuid="+Id,"tls.server_name=sni.example.org","transport.type=ws","transport.path=/ws",
                    "transport.headers.Host=cdn.example.org"],["type=trojan","password=p#w: 1","tls.server_name=sni.example.org","transport.service_name=svc"],
                ["type=shadowsocks","method=aes-256-gcm","password=pw","plugin=obfs-local","plugin_opts=obfs=tls;obfs-host=bing.example.org"],
                    ["type=hysteria2","password=pw","server_ports=[\"20000:30000\"]","obfs.type=salamander","obfs.password=mask","tls.server_name=sni.example.org"],
                ["type=tuic","uuid="+Id,"password=pw","congestion_control=bbr","udp_relay_mode=native"],["type=anytls","password=pw","tls.server_name=sni.example.org"],
                    ["type=wireguard","private_key="+Priv,"address=[\"10.0.0.2/32\"]","mtu=1280","peers.0.public_key="+Peer,"peers.0.pre_shared_key="+Psk],
                ["type=socks","server_port=1080","username=u","password=pw"],["type=http","server_port=8443","username=u","tls.enabled=true","tls.server_name=sni.example.org"]];
            for(int i=0;i<want.Length&&i<list.Nodes.Count;i++)Wired("Clash "+list.Nodes[i].Protocol,list.Nodes[i],want[i]);
            string sip="""{"id":"27b8a625-4f4b-4428-9f0f-8a2317db7c79","remarks":"Осака","server":"ss.example.org","server_port":8388,"password":"pw","method":"aes-256-gcm","plugin":"obfs-local","plugin_opts":"obfs=http;obfs-host=a.example.org"}""";
            foreach(string text in (string[])["{\"version\":1,\"servers\":["+sip+"]}","["+sip+"]"])Wired("SIP008 "+text[0],text,"type=shadowsocks","server=ss.example.org","server_port=8388",
                "password=pw","method=aes-256-gcm","plugin=obfs-local","plugin_opts=obfs=http;obfs-host=a.example.org");
            Is("SIP008 keeps the name",Countries.Of(SubscriptionParser.Parse("{\"version\":1,\"servers\":["+sip+"]}").Nodes[0]).Code,"JP");
        }
        static string WgFile(string more="",string peer="",string allowed="0.0.0.0/0, ::/0")=>$"[Interface]\nPrivateKey = {Priv}\nAddress = 10.8.1.2/32\nDNS = 9.9.9.9, 1.0.0.1\nListenPort = 51999\nMTU = 1300\n{more}\n[Peer]\nPublicKey = {Peer}\nPresharedKey = {Psk}\nAllowedIPs = {allowed}\nEndpoint = wg.example.org:51820\nPersistentKeepalive = 15\n{peer}";
        static string AmneziaFile(string container,string part,string config)=>$$$"""{"containers":[{"container":"{{{container}}}","{{{part}}}":{"last_config":{{{JsonSerializer.Serialize(config)}}},"port":"443"} }],"defaultContainer":"{{{container}}}","description":"Вена","dns1":"9.9.9.9","dns2":"1.0.0.1","hostName":"198.51.100.10"}""";
        static void KeyFiles()
        {
            string[] wg=["type=wireguard","private_key="+Priv,"address=[\"10.8.1.2/32\"]","mtu=1300","listen_port=","peers.0.address=wg.example.org","peers.0.port=51820","peers.0.public_key="+Peer,
                "peers.0.pre_shared_key="+Psk,"peers.0.persistent_keepalive_interval=15"];
            Wired("WireGuard file without its DNS and ListenPort",WgFile(),wg);
            Check(!Wire(SubscriptionParser.Parse(WgFile()).Nodes[0]).GetRawText().Contains("9.9.9.9"),"DNS of a WireGuard file is not used");
            foreach(string line in (string[])["PostUp = calc.exe","PreUp = calc.exe","PostDown = calc.exe","PreDown = calc.exe","postup=calc.exe"])NotRead("WireGuard file with "+line.Split('=')[0].Trim(),WgFile(line+"\n"));
            NotRead("WireGuard file that does not take all traffic",WgFile(allowed:"10.0.0.0/8"));
            NotRead("WireGuard file with two peers",WgFile(peer:$"\n[Peer]\nPublicKey = {Psk}\nAllowedIPs = 0.0.0.0/0\nEndpoint = two.example.org:51820\n"));
            NotRead("WireGuard file with a short key",WgFile().Replace(Priv,Priv[..20]));
            NotRead("WireGuard file without an endpoint",WgFile().Replace("Endpoint = wg.example.org:51820\n",""));
            string xray=XrayFile(XrayVless($$$"""{"network":"tcp","security":"reality","realitySettings":{"serverName":"sni.example.org","fingerprint":"chrome","publicKey":"{{{Pub}}}","shortId":"ab12"}}""","xtls-rprx-vision")).Replace("\"remarks\":\"Берлин\",","");
            string key=Amnezia(AmneziaFile("amnezia-xray","xray",xray));
            Wired("Amnezia key with Xray",key,"type=vless","server=one.example.org","uuid="+Id,"flow=xtls-rprx-vision","tls.reality.public_key="+Pub,"tls.reality.short_id=ab12","tls.server_name=sni.example.org");
            Is("Amnezia key names its server",Countries.Of(SubscriptionParser.Parse(key).Nodes[0]).Code,"AT");
            Wired("Amnezia key with WireGuard",Amnezia(AmneziaFile("amnezia-wireguard","wireguard",JsonSerializer.Serialize(new{config=WgFile(),hostName="wg.example.org",port=51820}))),wg);
            NotRead("WireGuard file without IPv4",WgFile().Replace("10.8.1.2/32","fd00::2/128"));
            const string junk="Jc = 4\nJmin = 40\nJmax = 70\nS1 = 86\nS2 = 15\nH1 = 1377469165\nH2 = 1201823491\nH3 = 1950232181\nH4 = 1080312941\n";
            string awg=Amnezia(AmneziaFile("amnezia-awg","awg",JsonSerializer.Serialize(new{config=WgFile(junk),Jc="4",hostName="wg.example.org",port=51820})));
            foreach(var (label,text) in new[]{("file",WgFile(junk)),("Amnezia key",awg)}){NotRead("AmneziaWG "+label+" is refused",text);
                Check(Error(()=>SubscriptionParser.Parse(text))?.Contains("AmneziaWG")==true,"AmneziaWG "+label+" is named in the refusal");}
            string first=AmneziaFile("amnezia-awg","awg",JsonSerializer.Serialize(new{config=WgFile(junk)})),second=AmneziaFile("amnezia-xray","xray",xray);
            JsonNode mix=JsonNode.Parse(first)!;mix["containers"]!.AsArray().Add(JsonNode.Parse(second)!["containers"]![0]!.DeepClone());
            Wired("Amnezia key with AmneziaWG and Xray gives the Xray server",Amnezia(mix.ToJsonString()),"type=vless","server=one.example.org");
            string premium=Amnezia("""{"config_version":2,"name":"Amnezia Premium","api_config":{"service_type":"amnezia-premium","service_protocol":"awg","user_country_code":"ru"},"auth_data":{"api_key":"SECRETKEY77"}}""");
            NotRead("Amnezia Premium is refused",premium);string? why=Error(()=>SubscriptionParser.Parse(premium));
            Check(why?.Contains("Amnezia")==true&&!why.Contains("SECRETKEY77"),"Amnezia Premium is explained without its key");
            NotRead("a cut Amnezia key",key[..(key.Length/2)]);NotRead("an Amnezia key of something else","vpn://"+B64("not a key at all"));
        }
        // The bundled engines check every server read above: a wrong field name or a lost field would be refused here.
        static async Task EngineAccepts()
        {
            Check(Every.Count>50,"all formats were collected for the engine");
            string error="";
            foreach(var part in Every.Chunk(20)){var data=SubscriptionParser.Parse(Tls())with{Nodes=[..part]};try{var kept=await SubscriptionClient.CheckEngine(data);
                if(kept.Nodes.Count!=part.Length||kept.Skipped!=0)error+=$" lost {string.Join(',',part.Where(n=>!kept.Nodes.Any(k=>k.Identity==n.Identity)).Select(n=>n.Protocol+" "+n.Transport+" "+n.Name))};";}catch(Exception e){error+=" "+e.Message;}}
            Check(error=="","sing-box and Xray accept every server of the table"+error);
        }
        static async Task AppLinks()
        {
            const string url="https://p.example.org/s/TOKEN77?a=1&b=2";
            foreach(string link in (string[])["happ://add/"+url,"happ://add/"+Esc(url),"v2raytun://import/"+url,"v2raytun://import/"+Esc(url),"hiddify://import/"+url+"#My",
                "hiddify://install-config?url="+Esc(url),"clash://install-config?url="+Esc(url)+"&name=My",
                "sing-box://import-remote-profile?url="+Esc(url)+"#My","streisand://import/"+url,"sub://"+B64(url),"sub://"+B64(url).TrimEnd('=')+"#My","  "+url+"\r\n"])
            {
                var web=new Fake(_=>Text(Tls()));string? error=await Error(()=>SubscriptionClient.Fetch(SubscriptionParser.Clean(link),false,default,web));
                Is("loads "+link.Trim().Replace(Esc(url),"(encoded link)").Replace(url,"(link)"),error??web.Seen.Single().RequestUri!.PathAndQuery,"/s/TOKEN77?a=1&b=2");
            }
            foreach(string link in (string[])["http://p.example.org/s","HTTP://P.example.org/s","happ://add/http://p.example.org/s",
                "sub://"+B64("http://p.example.org/s")])Check(SubscriptionParser.IsOpen(SubscriptionParser.Clean(link)),"asks before an open download: "+link.Split(':')[0]);
            Check(!SubscriptionParser.IsOpen(url),"does not ask before https");
            // The question was about https, so an answer that leads to http must not be followed without one.
            var down=new Fake(q=>q.RequestUri!.Scheme=="https"?Moved("http://p.example.org/s"):Text(Tls()));
            await Refused(()=>SubscriptionClient.Fetch(Home,false,default,down),"redirect from https to http");Is("nothing is asked over http",down.Seen.Count,1);
        }
        static HttpResponseMessage Moved(string to){var answer=Text("",302);answer.Headers.TryAddWithoutValidation("Location",to);return answer;}
        static void Refusals()
        {
            foreach(string link in (string[])["happ://crypt/abc","happ://crypt2/abc","happ://crypt3/abc","happ://crypt4/abc","happ://crypt5/abc","HAPP://CRYPT/abc"])
                {NotRead("refuses "+link,link);string? why=Error(()=>SubscriptionParser.Clean(link))??Error(()=>SubscriptionParser.Parse(link));
                    Check(why?.Contains("Happ")==true&&why.Contains("https://"),$"explains {link} and asks for an https link");}
            foreach(string query in (string[])["security=foo&sni=a.example.org","security=xtls&sni=a.example.org","security=tls&type=foo","security=tls&type=kcp&headerType=srtp",
                "security=reality&sni=a.example.org","security=reality&sni=a.example.org&pbk=short","security=reality&sni=a.example.org&sid=zz&pbk="+Pub,"security=tls&flow=xtls-rprx-foo","security=tls&encryption=foo"])
                NotRead("VLESS with "+query.Replace(Pub,"key"),Vless("X","one.example.org",query));
            foreach(string port in (string[])["0","65536","-1","x"])NotRead("port "+port,$"vless://{Id}@one.example.org:{port}?security=tls#X");
            NotRead("VLESS without an id","vless://one.example.org:443?security=tls#X");NotRead("Trojan without a password","trojan://one.example.org:443#X");
            NotRead("VMess with an unknown transport","vmess://"+B64("{\"add\":\"vm.example.org\",\"port\":443,\"id\":\""+Id+"\",\"net\":\"foo\",\"tls\":\"tls\"}"));
            NotRead("VMess with an unknown security","vmess://"+B64("{\"add\":\"vm.example.org\",\"port\":443,\"id\":\""+Id+"\",\"net\":\"tcp\",\"tls\":\"foo\"}"));
            NotRead("Shadowsocks with an unknown cipher","ss://"+B64("foo-cipher:pw")+"@ss.example.org:8388#X");
            NotRead("Shadowsocks with an unknown plugin","ss://"+B64("aes-256-gcm:pw")+"@ss.example.org:8388/?plugin=foo%3Ba%3Db#X");
            NotRead("Hysteria2 with an unknown mask","hysteria2://pw@hy.example.org:443?obfs=foo&obfs-password=x#X");
            NotRead("Hysteria over an unknown carrier","hysteria://hy.example.org:443?protocol=faketcp&auth=pw&upmbps=10&downmbps=10#X");
            foreach(string stream in (string[])["{\"network\":\"foo\",\"security\":\"tls\"}","{\"network\":\"tcp\",\"security\":\"foo\"}",
                "{\"network\":\"tcp\",\"security\":\"reality\",\"realitySettings\":{\"serverName\":\"a.example.org\"}}"])NotRead("Xray JSON with "+stream[..Math.Min(stream.Length,38)],XrayFile(XrayVless(stream)));
            NotRead("sing-box JSON with an unknown transport",BoxFile($$$"""{"type":"vless","tag":"X","server":"one.example.org","server_port":443,"uuid":"{{{Id}}}","tls":{"enabled":true},"transport":{"type":"foo"}}"""));
            NotRead("sing-box JSON behind another server",BoxFile($$$"""{"type":"trojan","tag":"X","server":"one.example.org","server_port":443,"password":"pw","tls":{"enabled":true},"detour":"entry"}"""));
            NotRead("Clash with an unknown transport",$"proxies:\n  - {{name: X, type: vless, server: one.example.org, port: 443, uuid: {Id}, tls: true, network: foo}}\n");
            // The same servers without the unknown part are read, so the refusals above are about that part.
            foreach(string good in (string[])[Vless("X","one.example.org","security=tls&encryption=none&type=tcp"),
                "ss://"+B64("aes-256-gcm:pw")+"@ss.example.org:8388/?plugin=obfs-local%3Bobfs%3Dtls#X","hysteria2://pw@hy.example.org:443?obfs=salamander&obfs-password=x#X",
                "hysteria://hy.example.org:443?protocol=udp&auth=pw&upmbps=10&downmbps=10#X","vmess://"+B64("{\"add\":\"vm.example.org\",\"port\":443,\"id\":\""+Id+"\",\"net\":\"tcp\",\"tls\":\"tls\"}"),
                XrayFile(XrayVless("{\"network\":\"tcp\",\"security\":\"tls\"}")),BoxFile("{\"type\":\"trojan\",\"tag\":\"X\",\"server\":\"one.example.org\",\"server_port\":443,\"password\":\"pw\",\"tls\":{\"enabled\":true}}"),$"proxies:\n  - {{name: X, type: vless, server: one.example.org, port: 443, uuid: {Id}, tls: true, network: ws}}\n"])Is("a known form of "+good.Split('\n')[0][..Math.Min(12,good.Split('\n')[0].Length)],Error(()=>SubscriptionParser.Parse(good)),null);
            // A mask of the TCP stream may be served or refused, but not dropped: without it the traffic looks different from what the provider asked for.
            string masked=Vless("X","one.example.org","security=none&type=tcp&headerType=http&host=mask.example.org&path=%2F");string? no=Error(()=>SubscriptionParser.Parse(masked));
            Check(no!=null||Wire(SubscriptionParser.Parse(masked).Nodes[0]).GetRawText().Contains("mask.example.org"),"HTTP mask of TCP is not lost");
            foreach(string page in (string[])["<!DOCTYPE html><html><body>"+Tls()+"</body></html>","\n <html>\n"+Tls()+"\n</html>",B64("<html>login</html>"),"{\"error\":\"not found\"}","","   ",
                "just words"])NotRead("not a list: "+string.Join(' ',page.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries)).PadRight(14)[..14].TrimEnd(),page);
            foreach(string field in (string[])["host=a.example.org%0D%0AX-Evil:1&path=%2F","host=a.example.org&path=%2Fa%0D%0AX-Evil:1","host=a.example.org&path=%2F%00","host=a.example.org&path=%2F&sni=a%0Ab.example.org"])
            {
                string text=Vless("X","one.example.org","security=tls&type=ws&"+field);string? error=Error(()=>SubscriptionParser.Parse(text));
                string wire=error==null?Wire(SubscriptionParser.Parse(text).Nodes[0]).GetRawText():"";
                Check(!wire.Contains("\\r")&&!wire.Contains("\\n")&&!wire.Contains("\\u000"),"control characters do not pass in "+field);
            }
            Check(!SubscriptionParser.Parse(Vless("A\u0007\nB\u001b[31m\u202eC","one.example.org")).Nodes[0].Name.Any(c=>char.IsControl(c)||c=='\u202e'),"names are shown without control and direction characters");
        }
        // A body whose length is not announced: the limit has to be counted while reading.
        sealed class Unsized(byte[] body):HttpContent
        {
            protected override Task SerializeToStreamAsync(Stream stream,TransportContext? context)=>stream.WriteAsync(body,0,body.Length);
            protected override bool TryComputeLength(out long length){length=0;return false;}
        }
        static async Task Limits()
        {
            const int limit=2*1024*1024;string link=Tls();byte[] Body(int size)=>Encoding.UTF8.GetBytes(link+"\n#"+new string('x',size-link.Length-2));
            Is("a list of exactly 2 MB is read",SubscriptionParser.Parse(Encoding.UTF8.GetString(Body(limit))).Nodes.Count,1);
            NotRead("one byte over 2 MB",Encoding.UTF8.GetString(Body(limit+1)));
            Fake Send(byte[] body,bool sized)=>new(_=>new(HttpStatusCode.OK){Content=sized?new ByteArrayContent(body):new Unsized(body)});
            foreach(bool sized in new[]{true,false})
            {
                Is($"exactly 2 MB is downloaded, length announced {sized}",(await SubscriptionClient.Fetch(Home,false,default,Send(Body(limit),sized))).Nodes.Count,1);
                await Refused(()=>SubscriptionClient.Fetch(Home,false,default,Send(Body(limit+1),sized)),$"one byte over 2 MB in a download, length announced {sized}");
            }
            await Refused(()=>SubscriptionClient.Fetch(Home,false,default,Send(Encoding.UTF8.GetBytes(link+"\n#"+new string('ж',limit/2+1)),true)),"2 MB are bytes, not letters");
            string Many(int count,string site)=>string.Join('\n',Enumerable.Range(1,count).Select(i=>Vless("S"+i,$"s{i}.{site}")));
            Subscription Big(int count,string site)=>SubscriptionParser.Parse(Many(count,site))with{Title=site,Source="https://"+site+"/s",Refresh=true,Active=true};
            Is("256 servers are read",Big(256,"a.example.org").Nodes.Count,256);NotRead("257 servers in links",Many(257,"a.example.org"));
            NotRead("257 servers in Base64",B64(Many(257,"a.example.org")));
            string Sip(int count)=>"{\"version\":1,\"servers\":["+string.Join(',',Enumerable.Range(1,
                count).Select(i=>$"{{\"remarks\":\"S{i}\",\"server\":\"s{i}.example.org\",\"server_port\":443,\"method\":\"aes-256-gcm\",\"password\":\"p\"}}"))+"]}";
            Is("256 servers in JSON",SubscriptionParser.Parse(Sip(256)).Nodes.Count,256);NotRead("257 servers in JSON",Sip(257));
            var all=Big(256,"a.example.org").Add(Big(256,"b.example.org")).Add(Big(256,"c.example.org"));var full=all.Add(Big(255,"d.example.org")).Add(Big(1,"e.example.org"));
            full.Validate();
            Is("1024 servers in all",$"{full.Nodes.Count}/{full.Origins.Count}","1024/5");Throws(()=>full.Add(Big(1,"f.example.org")).Validate(),"server 1025 of all lists");
            Throws(()=>full.Put(4,Big(2,"e.example.org"),true).Validate(),"server 1025 after a replacement");
        }
        static async Task PrivateAddresses()
        {
            string[] closed=["127.0.0.1","127.255.255.254","10.0.0.1","172.16.0.1","172.31.255.255","192.168.1.1","169.254.169.254","0.0.0.0","0.1.2.3","100.64.0.1","100.127.255.255","224.0.0.1",
                "240.0.0.1","255.255.255.255","2130706433","0x7f000001","0x7f.1","127.1","0177.0.0.1","10.1","127.0.0.1.",
                "::","::1","fe80::1","febf::1","fc00::1","fd12::1","ff02::1","::ffff:127.0.0.1","::ffff:7f00:1","::ffff:192.168.0.1","::127.0.0.1","64:ff9b::7f00:1","64:ff9b::192.168.1.1",
                    "2002:7f00:1::1","2002:c0a8:101::1","0:0:0:0:0:0:0:1","localhost","LOCALHOST","localhost.","app.localhost","printer.local"];
            string[] open=["126.255.255.255","128.0.0.1","9.255.255.255","11.0.0.1","172.15.255.255","172.32.0.1","192.167.255.255","192.169.0.1","169.253.1.1","169.255.1.1","100.63.255.255",
                "100.128.0.1","223.255.255.254","2a01:4f8::1","2606:4700::1111","one.example.org","localhost.example.org"];
            static string Url(string host)=>host.Contains(':')?"["+host+"]":host;
            static string Raw(string host)=>$$$"""{"outbounds":[{"type":"trojan","tag":"X","server":"{{{host}}}","server_port":443,"password":"pw","tls":{"enabled":true,"server_name":"a.example.org"}}]}""";
            void Group(string label,Func<string,bool> accepted)
            {
                string through=string.Join(", ",closed.Where(accepted)),stopped=string.Join(", ",open.Where(h=>!accepted(h)));
                Check(through=="",label+" special addresses are refused"+(through==""?"":", accepted: "+through));
                Check(stopped=="",label+" public addresses are accepted"+(stopped==""?"":", refused: "+stopped));
            }
            Group("server of a link:",h=>Error(()=>SubscriptionParser.Parse(Vless("X",Url(h))))==null);Group("server of a JSON file:",h=>Error(()=>SubscriptionParser.Parse(Raw(h)))==null);
            Group("server of a WireGuard file:",h=>Error(()=>SubscriptionParser.Parse(WgFile().Replace("wg.example.org",Url(h))))==null);
            Group("source:",h=>Error(()=>SubscriptionParser.Link($"https://{Url(h)}/s"))==null);
            var asked=new Dictionary<string,bool>();
            foreach(string host in closed.Concat(open)){int step=0;var web=new Fake(_=>step++==0?Moved($"https://{Url(host)}/s"):Text(Tls()));
                await Error(()=>SubscriptionClient.Fetch(Home,false,default,web));asked[host]=web.Seen.Count>1;}
            Group("redirect:",h=>asked[h]);
            await Refused(()=>SubscriptionClient.Fetch(Home,false,default,new Fake(_=>Moved(Home))),"an endless redirect");
            Throws(()=>SubscriptionParser.Link("https://user:pw@p.example.org/s"),"a source with a login");
        }
        static void ProviderSettings()
        {
            string[] own=["9.9.9.9","provider-rule","10808","9090","eth7","51999","1.0.0.1","10.9.9.9"];
            string stream="{\"network\":\"tcp\",\"security\":\"tls\",\"tlsSettings\":{\"serverName\":\"a.example.org\"},\"sockopt\":{\"interface\":\"eth7\"}}";
            foreach(var (label,text) in new[]{("Xray",XrayFile(XrayVless(stream))),("WireGuard",WgFile()),("sing-box",BoxFile("""{"type":"trojan","tag":"X","server":"one.example.org","server_port":443,"password":"pw","bind_interface":"eth7","inet4_bind_address":"10.9.9.9","domain_resolver":"own","tls":{"enabled":true} }"""))})
            {
                var node=SubscriptionParser.Parse(text).Nodes.Single();
                string config=Routing.Build(new Profile{Node=node,Rules=[Rule.Create("Mine","mine.example.org",Route.Vpn)]}.Validated(),18080);var taken=own.Where(config.Contains).ToArray();
                Check(config.Contains("mine.example.org")&&config.Contains(node.Host),label+" file: the user's rule and the provider's server are in the configuration");
                Check(taken.Length==0,$"{label} file: routes, DNS and ports of the provider are not applied{(taken.Length==0?"":", found "+string.Join(", ",taken))}");
            }
        }
        static void Weak()
        {
            string box(string tls)=>BoxFile($$$"""{"type":"trojan","tag":"X","server":"one.example.org","server_port":443,"password":"pw","tls":{{{tls}}} }""");
            string[] weak=[Vless("Open","one.example.org","security=none"),Vless("Blind","one.example.org","security=tls&allowInsecure=1"),"trojan://pw@one.example.org:443?allowInsecure=true#X",
                "hysteria2://pw@one.example.org:443?insecure=1#X",$"tuic://{Id}:pw@one.example.org:443?allow_insecure=1#X","anytls://pw@one.example.org:443?insecure=1#X",
                "socks5://u:pw@one.example.org:1080#X","http://u:pw@one.example.org:8080#X",
                "ss://"+B64("none:pw")+"@one.example.org:8388#X","vmess://"+B64("{\"add\":\"one.example.org\",\"port\":443,\"id\":\""+Id+"\",\"net\":\"ws\",\"scy\":\"none\",\"tls\":\"\"}"),
                    XrayFile(XrayVless("{\"network\":\"tcp\",\"security\":\"tls\",\"tlsSettings\":{\"serverName\":\"a.example.org\",\"allowInsecure\":true}}")),
                    box("{\"enabled\":true,\"insecure\":true}"),"proxies:\n  - {name: X, type: trojan, server: one.example.org, port: 443, password: pw, skip-cert-verify: true}\n"];
            string[] strong=[Tls(),SampleUri(),"trojan://pw@one.example.org:443?allowInsecure=0#X","hysteria2://pw@one.example.org:443?insecure=0#X","https://u:pw@one.example.org:8443#X",
                "ss://"+B64("aes-256-gcm:pw")+"@one.example.org:8388#X",WgFile(),box("{\"enabled\":true,\"insecure\":false}"),Vless("X","one.example.org","security=none&encryption=mlkem768x25519plus.native.0rtt."+Pub)];
            for(int i=0;i<weak.Length;i++){var n=SubscriptionParser.Parse(weak[i]).Nodes[0];Check(n.Weak&&n.Warning.Length>0,$"weak server {i} ({n.Protocol} {n.Transport}) is marked");}
            for(int i=0;i<strong.Length;i++){var n=SubscriptionParser.Parse(strong[i]).Nodes[0];Check(!n.Weak&&n.Warning=="",$"protected server {i} ({n.Protocol} {n.Transport}) is not marked");}
            var s=SubscriptionParser.Parse(string.Join('\n',Vless("Germany open","a.example.org","security=none"),Vless("France","b.example.org"),
                Vless("Germany blind","c.example.org","security=tls&insecure=1&allowInsecure=1"),Vless("Germany","d.example.org")))with{Source=Home,Automatic=true};
            var ping=Pinged(1,900,5,1500);Is("order of the automatic choice: protected first, then weak",string.Join(',',s.Ranked(ping)),"1,3,0,2");
            Is("a slow protected server wins",s.WithPing(ping).Choose().Host,"b.example.org");
            Is("a slow protected server wins inside a country",(s with{Area="DE"}).WithPing(ping).Choose().Host,"d.example.org");
            Is("a weak server is taken when nothing else answers",s.WithPing(Pinged(7,null,5,null)).Choose().Host,"c.example.org");
        }
        static void ProviderData()
        {
            static Subscription With(string key,string value)=>SubscriptionParser.Parse(Tls(),new(){[key]=value});
            Is("title in Base64",With("profile-title","base64:"+B64("Мой VPN")).Title,"Мой VPN");Is("title as text",With("profile-title","Fast VPN").Title,"Fast VPN");
            Is("default interval",SubscriptionParser.Parse(Tls()).Interval,12);
            foreach(var (sent,want) in new[]{("1",1),("24",24),("168",168),("169",168),("100000",168)})Is("interval "+sent,With("profile-update-interval",sent).Interval,want);
            foreach(string sent in (string[])["0","-3","abc","","99999999999"])Check(With("profile-update-interval",sent).Interval is >=1 and <=168,$"interval '{sent}' stays within 1..168");
            // 2 000 030 400 is noon of 18.05.2033 in UTC, the same day in almost every time zone.
            var full=With("subscription-userinfo","upload=1073741824; download=2147483648; total=10737418240; expire=2000030400");
            Is("traffic and term",$"{full.Upload} {full.Download} {full.Total} {full.Expires:yyyy-MM-dd HH}","1073741824 2147483648 10737418240 2033-05-18 12");
            Check(full.Usage.Contains("3 ")&&full.Usage.Contains("10 ")&&full.Usage.Contains("18.05.2033"),"used 3 of 10 GB and the last day are shown");
            Is("another order and no spaces",With("subscription-userinfo","expire=2000030400;total=9;download=5;upload=4") is {Upload:4,Download:5,Total:9,Expires:not null},true);
            var none=With("subscription-userinfo","upload=0; download=0; total=0; expire=0");Check(none.Expires==null&&none.Total==null&&!none.Expired,"zero means no limit and no term");
            Check(With("subscription-userinfo","total=abc; expire=never") is {Total:null,Expires:null},"unreadable numbers are left out");
            Check(With("subscription-userinfo","expire=1700000000").Expired&&!full.Expired,"a past term is expired, a future one is not");
            Check(With("x-hwid-active","true").DeviceLimit&&!With("x-hwid-active","false").DeviceLimit,"device limit of the provider");
            var s=Sub("One",Home,"A");DateTimeOffset Ago(double hours)=>DateTimeOffset.UtcNow.AddHours(-hours);
            Is("due after its own interval only",string.Join(' ',(s with{Updated=Ago(11.9)}).Due,(s with{Updated=Ago(12.1)}).Due,(s with{Interval=48,Updated=Ago(47)}).Due,
                (s with{Interval=48,Updated=Ago(49)}).Due),"False True False True");
            Check(!(s with{Refresh=false,Updated=Ago(900)}).Due&&!(SubscriptionParser.Parse(Tls())with{Updated=Ago(900)}).Due,"no refresh when switched off, nor for a local list");
        }
        static async Task DeviceId()
        {
            var web=new Fake(_=>Text(Tls()));var got=await SubscriptionClient.Fetch(Home,false,default,web);
            Check(!got.SendDeviceId&&!web.Seen[0].Headers.Any(h=>h.Key.Contains("hwid",StringComparison.OrdinalIgnoreCase)||h.Key.Contains("device",StringComparison.OrdinalIgnoreCase)),"HWID is not sent by default");
            Folder(first=>Folder(second=>
            {
                string Device(string url,string folder)=>SubscriptionStore.DeviceFor(new(url),folder);string own=Device(Home,first);
                Check(own.Length>=16&&own==Device("https://P.example.org:443/other?x=1",first),"one identifier for a site, whatever the path");
                var others=new[]{"http://p.example.org/s","https://p.example.org:8443/s","https://q.example.org/s","https://example.org/s"}.Select(u=>Device(u,first)).Append(own).ToArray();
                Is("another scheme, port or host gets another identifier",others.Distinct().Count(),5);
                Is("identifiers stay the same",Device(Home,first),own);Check(Device(Home,second)!=own,"identifiers belong to the installation");
                Leaks(first,"the device file",own,"p.example.org");
            }));
            var old=Sub("One",Home,"A","B")with{SendDeviceId=true};Check(!old.Put(0,old with{SendDeviceId=false}).Origins[0].SendDeviceId,"adding again with the option off stops sending");
        }
        static async Task Refresh()
        {
            var old=Listed(Home,("Alpha","a1.example.org"),("Beta","b1.example.org"),("Gamma","c1.example.org"))with{Index=1};string pin=Profile.NodeKey(old.Nodes[1]);
            VpnNode Pinned(Subscription s){var plan=new Profile{Rules=[Rule.Create("Mine","mine.example.org",Route.Vpn)]};plan.Rules[0].ServerId=pin;plan.ResolvePins(s.Nodes);return plan.Pins[pin];}
            var moved=Listed(Home,("Gamma","c2.example.org"),("Alpha","a2.example.org"),("Beta","b2.example.org")).PreserveSelection(old);
            Is("new addresses keep the choice and the pin",$"{moved.Selected.Host} {Pinned(moved).Host}","b2.example.org b2.example.org");
            var again=Listed(Home,("Beta","b3.example.org"),("Alpha","a3.example.org")).PreserveSelection(moved);
            Is("also after a second move",$"{again.Selected.Host} {Pinned(again).Host}","b3.example.org b3.example.org");
            var swapped=Listed(Home,("Alpha","b1.example.org"),("Beta","a1.example.org")).PreserveSelection(old);
            Is("servers that exchanged addresses are told apart by name",swapped.Selected.Name,"Beta");
            Throws(()=>Listed(Home,("Alpha","a1.example.org"),("Gamma","c1.example.org")).PreserveSelection(old),"a vanished chosen server is not replaced");
            Throws(()=>Listed(Home,("Beta","b2.example.org"),("Beta","b3.example.org")).PreserveSelection(old),"two candidates for the chosen server are not guessed");
            Throws(()=>Pinned(Listed(Home,("Alpha","a1.example.org"),("Gamma","c1.example.org"))),"a vanished pinned server is not replaced");
            Throws(()=>Pinned(old.Add(old with{Source="https://q.example.org/s"})),"a pin that fits two lists has to be chosen again");
            var timed=Listed(Home,("Gamma","c2.example.org"),("Alpha","a2.example.org"),("Beta","b2.example.org")).PreserveSelection(old.WithPing(Pinged(10,20,30)));
            Check(timed.Ping==null||timed.Ping.Ms.SequenceEqual([30,10,20]),"ping times stay with their servers after a refresh");
            // The provider brings the old address back next to the new one: the server in use must not change by itself.
            string? host=null,both=Error(()=>host=Listed(Home,("Beta","b1.example.org"),("Beta","b2.example.org")).PreserveSelection(moved).Selected.Host);
            Check(both!=null||host=="b2.example.org","an old address that returns does not take over the choice");
            var auto=(old with{Automatic=true,Area="DE"}).WithPing(Pinged(3,2,1));var next=Listed(Home,("Delta","d1.example.org")).PreserveSelection(old with{Automatic=true});
            Check(next.Automatic&&next.Nodes.Count==1,"the automatic choice survives when servers change");
            Is("a refresh keeps the chosen country",Listed(Home,("Alpha","a2.example.org")).PreserveSelection(auto).Area,"DE");
            var two=old.Add(Listed("https://q.example.org/s",("Alpha","x1.example.org"),("Beta","y1.example.org")));
            var part=two.Put(0,Listed(Home,("New","n1.example.org"),("Alpha","a2.example.org"),("New 2","n2.example.org"),("Beta","b2.example.org")).PreserveSelection(two.Take(0)));
            Is("a refresh of one list keeps the choice in it",$"{part.Selected.Host} {part.Nodes.Count}","b2.example.org 6");
            Throws(()=>two.Put(0,Listed(Home,("Alpha","a2.example.org")).PreserveSelection(two.Take(0))),"a server that vanished from one list is not taken from another");
            Is("the previous list is not touched by a refused refresh",$"{two.Selected.Host} {two.Nodes.Count}","b1.example.org 5");
            await Refused(()=>SubscriptionClient.Update(SubscriptionParser.Parse(Tls()),default),"a local list has nothing to refresh from");
            foreach(var (key,word) in new[]{("x-hwid-max-devices-reached","устройств"),("x-hwid-not-supported","HWID")}){string? why=await Error(()=>SubscriptionClient.Fetch(Home,false,default,
                new Fake(_=>{var r=Text(Tls());r.Headers.TryAddWithoutValidation(key,"true");return r;})));Check(why?.Contains(word)==true,"the provider's refusal is explained: "+key);}
            foreach(int status in (int[])[401,403,404,429,500,502])await Refused(()=>SubscriptionClient.Fetch(Home,false,default,new Fake(_=>Text(Tls(),status))),"a list with HTTP "+status+" is not taken");
            Is("HTTP 502 says nothing about the plan",(await Error(()=>SubscriptionClient.Fetch(Home,false,default,new Fake(_=>Text("",502)))))?.Contains("502"),true);
        }
        static void Several()
        {
            string Q="https://q.example.org/s",R="https://r.example.org/s";var a=Listed(Home,("Germany 1","a1.example.org"),("France 1","a2.example.org"))with{Title="A",Index=1};
            var b=Listed(Q,("Germany 2","b1.example.org"),("Japan 2","b2.example.org"),("France 2","b3.example.org"))with{Title="B",Index=2};
            var c=Listed(R,("Japan 3","c1.example.org"))with{Title="C"};
            static string Titles(Subscription s)=>string.Join(' ',s.Origins.Select(o=>o.Title));static string Hosts(Subscription s)=>string.Join(' ',s.Nodes.Select(n=>n.Host.Split('.')[0]));
            var all=a.Add(b).Add(c);
            Is("new lists stand after the others and keep the choice",$"{Titles(all)} | {Hosts(all)} | {all.Selected.Host}","A B C | a1 a2 b1 b2 b3 c1 | a2.example.org");
            Is("every server knows its list",string.Join(' ',Enumerable.Range(0,6).Select(i=>all.OriginOf(i).Title)),"A A B B B C");
            var middle=all.Take(1);Is("one list out of three",$"{middle.Title} {middle.Source} {Hosts(middle)}",$"B {Q} b1 b2 b3");
            var put=(all with{Index=5}).Put(1,Listed("https://z.example.org/s",("Spain","z1.example.org"))with{Title="Z"},true);
            Is("a replacement changes only its list",$"{Titles(put)} | {Hosts(put)} | {put.Selected.Host} | {put.Origins[1].Source}","A Z C | a1 a2 z1 c1 | c1.example.org | https://z.example.org/s");
            var less=(all with{Index=3}).Drop(0)!;
            Is("a removal keeps the choice in another list",$"{Titles(less)} | {Hosts(less)} | {less.Selected.Host}","B C | b1 b2 b3 c1 | b2.example.org");
            Check(c.Drop(0)==null,"nothing is left after the last list");less.Validate();put.Validate();
            var opened=all with{Automatic=true,Only=1};var after=opened.WithPing(Pinged(1,2,30,20,40,10)).Drop(0)!;
            Is("the opened list stays opened when another one is removed",after.WithPing(Pinged(30,20,40,10)).Choose().Host,"b2.example.org");
            Check(after.Ping==null||after.Ping.Ms.SequenceEqual([30,20,40,10]),"ping times stay with their servers after a removal");
            Is("also when a list is added or another one replaced",string.Join(' ',new[]{opened.Add(Listed(Home,("Peru","p1.example.org"))),
                opened.Put(0,Listed(Home,("Peru","p1.example.org")),true)}.Select(s=>s.WithPing(Pinged([..s.Nodes.Select(n=>(int?)(n.Host[0]=='b'?50:1))])).Choose().Host)),"b1.example.org b1.example.org");
            var twin=a.Add(a with{Title="Copy",Source=Q});Is("the same servers in two lists stay in both",$"{twin.Nodes.Count} {twin.OriginOf(1).Title} {twin.OriginOf(3).Title}","4 A Copy");
            Is("the choice is made in the opened copy",(twin with{Automatic=true,Only=1}).WithPing(Pinged(1,2,30,20)).Index,3);
            Is("the same servers after the first copy is removed",(twin with{Index=3}).Drop(0)!.Selected.Host,"a2.example.org");
            Folder(folder=>{var data=(all with{Automatic=true,Area="JP",Only=1}).WithPing(Pinged(1,null,3,4,5,6));new SubscriptionStore(folder).Save(data);
                Is("several lists read back as they were",JsonSerializer.Serialize(new SubscriptionStore(folder).Load()),JsonSerializer.Serialize(data));});
        }
        static void ChoiceOf()
        {
            var a=Listed(Home,("Germany 1","a1.example.org"),("France 1","a2.example.org"));
            var b=Listed("https://q.example.org/s",("Germany 2","b1.example.org"),("Japan 2","b2.example.org"));var auto=a.Add(b)with{Automatic=true};
            static string Pick(Subscription s,params int?[] ms)=>s.WithPing(Pinged(ms)).Choose().Name;
            Is("the fastest of all lists",Pick(auto,40,30,20,10),"Japan 2");Is("the fastest of a country in all lists",Pick(auto with{Area="DE"},40,30,20,10),"Germany 2");
            Is("the fastest of the opened list",Pick(auto with{Only=0},40,30,20,10),"France 1");Is("a country in the opened list",Pick(auto with{Only=0,Area="DE"},40,30,20,10),"Germany 1");
            Throws(()=>Pick(auto with{Only=0},null,null,20,10),"does not leave the opened list");Throws(()=>Pick(auto with{Area="DE"},null,30,null,10),"does not leave the country");
            Throws(()=>Pick(auto,null,null,null,null),"no answers, no automatic connection");Throws(()=>auto.Choose(),"no test, no automatic connection");
            Is("a manual choice stays after a test",Pick(auto with{Automatic=false,Index=0},900,30,20,10),"Germany 1");
            var late=(a with{Expires=DateTimeOffset.UtcNow.AddDays(-1)}).Add(b)with{Automatic=true};Is("servers of an expired list are left out",Pick(late,1,2,20,10),"Japan 2");
            Is("also in a country",Pick(late with{Area="DE"},1,2,20,10),"Germany 2");Throws(()=>Pick(late with{Area="FR"},1,2,20,10),"a country only of the expired list");
            Is("a term that has not come",Pick((a with{Expires=DateTimeOffset.UtcNow.AddDays(1)}).Add(b)with{Automatic=true},1,2,20,10),"Germany 1");
            var now=DateTimeOffset.UtcNow;PingReport At(int seconds)=>new(now.AddSeconds(-seconds),false,[5,4,3,2,1]);
            Is("a test is good for two minutes and one state of Happ",string.Join(' ',At(119).Fresh(false,now),At(121).Fresh(false,now),At(1).Fresh(true,now)),"True False False");
            var five=Listed(Home,[..Enumerable.Range(1,5).Select(i=>(i%2==0?"Japan "+i:"Germany "+i,$"s{i}.example.org"))])with{Automatic=true};
            PingReport stale=new(now.AddMinutes(-9),false,[50,40,null,20,30]);
            Is("three fastest are tested again",string.Join(',',PingTest.Priority(five.WithPing(stale),false)),"3,4,1");
            Is("only those of the country",string.Join(',',PingTest.Priority((five with{Area="DE"}).WithPing(stale),false)),"4,0");
            Is("another state of Happ needs the full test",PingTest.Priority(five.WithPing(stale),true).Length%5,0);
        }
        // Looks for the words in every file, in both encodings of Windows programs.
        static void Leaks(string folder,string label,params string[] words)
        {
            var files=Directory.GetFiles(folder,"*",SearchOption.AllDirectories);
            string found=string.Join(' ',from f in files let data=File.ReadAllBytes(f) from w in words where data.AsSpan().IndexOf(Encoding.UTF8.GetBytes(w))>=0||
                data.AsSpan().IndexOf(Encoding.Unicode.GetBytes(w))>=0||data.AsSpan().IndexOf(Encoding.ASCII.GetBytes(B64(w)))>=0 select Path.GetFileName(f)+":"+w);
            Check(files.Length>0&&found=="",$"{label} is encrypted {found}");
        }
        static void StoredFiles()
        {
            Folder(folder=>
            {
                var store=new SubscriptionStore(folder);Check(store.Load()==null,"an empty folder has no subscription");
                string[] words=["TOKEN77","p.example.org",Id,"one.example.org","Stockholm","SECRETPW",Pub,Priv,"Provider"];
                var data=SubscriptionParser.Parse(Vless("Stockholm","one.example.org",$"security=reality&sni=a.example.org&sid=ab&pbk={Pub}")+"\ntrojan://SECRETPW@two.example.org:443#Paris")with{Title="Provider",Source=Home,Refresh=true,SendDeviceId=true,Index=1,Active=true};
                data=data with{Nodes=[..data.Nodes,..SubscriptionParser.Parse(WgFile()).Nodes]};
                store.Save(data);Is("a subscription reads back as it was",JsonSerializer.Serialize(new SubscriptionStore(folder).Load()),JsonSerializer.Serialize(data));
                Leaks(folder,"the subscription file",words);
                store.SavePending(Home);Is("the prepared link waits for the next start",new SubscriptionStore(folder).PendingUrl(),Home);Leaks(folder,"the prepared link",words);
                Is("the subscription and the link do not mix",new SubscriptionStore(folder).Load()?.Nodes.Count,3);
                Check(Directory.GetFiles(folder).All(f=>f.EndsWith(".dpapi")),"only *.dpapi files are kept");store.Clear();
                Check(new SubscriptionStore(folder).Load()==null,"a removed subscription does not come back");Leaks(folder,"what is left after a removal",words);
            });
        }
        static void Adoption()
        {
            Folder(folder=>
            {
                var store=new SubscriptionStore(folder);store.Save(Listed(Home,("Alpha","a1.example.org"))with{Title="Stable"});File.Move(store.FileName,store.StableFile);
                byte[] before=File.ReadAllBytes(store.StableFile);
                Check(store.FileName!=store.StableFile&&store.Pending!=store.StablePending,"the beta has its own files");store.Adopt();
                Is("the first start takes the stable subscription",new SubscriptionStore(folder).Load()?.Title,"Stable");
                var other=new SubscriptionStore(folder);other.Save(Listed(Home,("Beta","b1.example.org"))with{Title="Beta"});new SubscriptionStore(folder).Adopt();
                Is("a replacement in the beta stays",new SubscriptionStore(folder).Load()?.Title,"Beta");
                other.Clear();new SubscriptionStore(folder).Adopt();Check(new SubscriptionStore(folder).Load()==null,"a removal in the beta stays");
                Check(File.ReadAllBytes(store.StableFile).AsSpan().SequenceEqual(before),"the stable file is not changed by the beta");
            });
        }
        static void CountryChecks()
        {
            foreach(string line in (string[])["DE|🇩🇪 1|Германия|Germany #2|Frankfurt-3|Франкфурт","NL|🇳🇱|Нидерланды|Netherlands|Amsterdam|Амстердам 2","SE|🇸🇪|Швеция|Sweden|Stockholm|Стокгольм",
                "FI|🇫🇮|Финляндия|Finland|Helsinki|Хельсинки","FR|🇫🇷|Франция|France|Paris|Париж","GB|🇬🇧|Великобритания|United Kingdom|London|Лондон",
                "US|🇺🇸|США|United States|New York|Нью-Йорк|Los Angeles","JP|🇯🇵|Япония|Japan|Tokyo|Токио",
                "PL|🇵🇱|Польша|Poland|Warsaw|Варшава","TR|🇹🇷|Турция|Turkey|Istanbul|Стамбул","KZ|🇰🇿|Казахстан|Kazakhstan|Almaty|Алматы","CH|🇨🇭|Швейцария|Switzerland|Zurich|Цюрих",
                    "AT|🇦🇹|Австрия|Austria|Vienna|Вена","AU|🇦🇺|Австралия|Australia|Sydney|Сидней","SG|🇸🇬|Сингапур|Singapore","HK|🇭🇰|Гонконг|Hong Kong","CA|🇨🇦|Канада|Canada|Toronto|Торонто",
                    "ES|🇪🇸|Испания|Spain|Madrid|Мадрид","IT|🇮🇹|Италия|Italy|Milan|Милан",
                "LV|🇱🇻|Латвия|Latvia|Riga|Рига","EE|🇪🇪|Эстония|Estonia|Tallinn|Таллин","RU|🇷🇺|Россия|Russia|Moscow|Москва","AE|🇦🇪|ОАЭ|UAE|Dubai|Дубай","KR|🇰🇷|Южная Корея|South Korea|Seoul|Сеул",
                    "CZ|🇨🇿|Чехия|Czechia|Prague|Прага","IN|🇮🇳|Индия|India|Mumbai|Мумбаи","ID|🇮🇩|Индонезия|Indonesia|Jakarta|Джакарта",
                // Names that contain another country's name.
                "RO|Румыния|Romania|Bucharest","NG|Нигерия|Nigeria","AL|Tirana|Тирана","SK|Словакия|Slovakia","SI|Словения|Slovenia","HU|Венгрия|Budapest","VE|Венесуэла|Venezuela","UA|Украина|Kyiv","BY|Беларусь|Minsk|Минск"])
            {
                var names=line.Split('|');string wrong=string.Join(", ",names.Skip(1).Where(n=>Countries.Of(n).Code!=names[0]).Select(n=>$"{Esc(n)}={Countries.Of(n).Code}"));
                Check(wrong=="",$"country {names[0]} by flag, name and city{(wrong==""?"":", wrong: "+wrong)}");
            }
            // Somalia is not in the table. It must not be taken for Mali, which is inside its name.
            Check(new[]{"Somalia","Сомали"}.All(n=>Countries.Of(n).Code is "SO" or "?"),"Somalia is not taken for another country");
            string taken=string.Join(", ",new[]{"Server 1","Premium","VIP","Автовыбор","Быстрый сервер","Romantic","Роман","Incubator","Бригада","Indigo","Индиго","Прагматик","Malibu","Чадра",
                "Равенство","Fast 443","Parisa","Turkeys","Omania","Игровой","Остаток: 10 ГБ","No limits","For all","Best in town","🚀 Turbo","🏴"}.Where(n=>Countries.Of(n).Code!=Countries.Unknown.Code).Select(n=>$"{Esc(n)}={Countries.Of(n).Code}"));
            Check(taken=="","names without a country"+(taken==""?"":", wrong: "+taken));
        }
        static async Task Secrets()
        {
            string[] words=["TOKEN77","SECRETPW",Id,Id[..8],Priv,Peer,Pub,"p.example.org/s"];
            string? Leak(string? text)=>words.FirstOrDefault(w=>text?.Contains(w,StringComparison.OrdinalIgnoreCase)==true);
            void Clean(string label,string? text)=>Check(text!=null&&Leak(text)==null,$"{label} shows no secret{(text==null?" (was accepted)":Leak(text) is {} w?" ("+w+")":"")}");
            foreach(var (label,bad) in new[]{("unknown security",Vless("X","one.example.org","security=foo&pbk="+Pub)),("private address",Vless("X","127.0.0.1")),
                ("port",$"trojan://SECRETPW@one.example.org:99999#X"),("cipher","ss://"+B64("foo:SECRETPW")+"@ss.example.org:1#X"),("encoded list",B64(Vless("X","one.example.org","security=foo"))),
                ("cut JSON","{\"outbounds\":[{\"type\":\"trojan\",\"password\":\"SECRETPW\",\"server\":\"p.example.org/s"),("Clash",
                $"proxies:\n  - {{name: X, type: trojan, server: 10.0.0.1, port: 443, password: SECRETPW}}\n"),
                ("WireGuard file",WgFile().Replace("0.0.0.0/0","10.0.0.0/8")),("WireGuard key",WgFile().Replace(Peer,"x"+Priv)),("web page","<html>"+Home+"</html>"),
                    ("Amnezia key",Amnezia("{\"containers\":[],\"x\":\"SECRETPW\"}")),("application link","foo://add/"+Home),("Happ link","happ://crypt/TOKEN77")})Clean("refusal of "+label,
                    Error(()=>SubscriptionParser.Parse(bad)));
            foreach(string bad in (string[])["https://u:SECRETPW@p.example.org/s/TOKEN77","ftp://p.example.org/s/TOKEN77","https://127.0.0.1/TOKEN77",
                "https://p.example.org:99999/s/TOKEN77"])Clean("refusal of source "+bad.Split(':')[0],Error(()=>SubscriptionParser.Link(bad)));
            foreach(int status in (int[])[403,404,500])Clean("answer "+status,await Error(()=>SubscriptionClient.Fetch(Home,false,default,new Fake(_=>Text(Home,status)))));
            Clean("network failure",await Error(()=>SubscriptionClient.Fetch(Home,false,default,new Fake(_=>throw new HttpRequestException("No route to "+Home)))));
            Clean("redirect",await Error(()=>SubscriptionClient.Fetch(Home,false,default,new Fake(_=>Moved("https://127.0.0.1/s/TOKEN77")))));
            Clean("server check",NodeCheck.Describe(new HttpRequestException("failed "+Home+" "+Id)));Clean("engine output",Engines.Brief("FATAL[0000] start: "+Home+" "+Id));
            string print=Profile.NodeKey(SubscriptionParser.Parse(Vless("Secretname","one.example.org")).Nodes[0]);
            Check(print.Length>0&&!print.Contains("one.example.org")&&!print.Contains("Secretname")&&Leak(print)==null,"a rule keeps only a fingerprint of its server");
            // Servers without a name: the program has to call them something, but not by their secrets.
            var web=new Fake(_=>Text(string.Join('\n',$"vless://{Id}@one.example.org:443?security=reality&sni=a.example.org&pbk={Pub}","trojan://SECRETPW@one.example.org:443",
                "hysteria2://SECRETPW@one.example.org:443?insecure=1","ss://"+B64("aes-256-gcm:SECRETPW")+"@one.example.org:8388",$"tuic://{Id}:SECRETPW@one.example.org:443",
                $"wireguard://{Esc(Priv)}@one.example.org:51820?publickey={Esc(Peer)}&address=10.0.0.2")));
            var s=await SubscriptionClient.Fetch(Home,false,default,web);Is("servers without a name are read",s.Nodes.Count,6);
            foreach(var n in s.Nodes)Clean(n.Protocol+" without a name",string.Join('|',n.Name,n.Caption,n.Protocol,n.Transport,n.Security,n.Warning));
            Clean("subscription without a title",string.Join('|',s.Title,s.Choice,s.Usage,(s with{Automatic=true}).WithPing(Pinged(1,2,3,4,5,6)).Choice));
        }
    }
}
