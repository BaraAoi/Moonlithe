using Moonlithe;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;

internal static partial class Tests
{
    const string Id="7c0f2a4e-1b5d-4e8a-9f36-2d8b7a60c5e1";
    static string EncryptionKey()=>"mlkem768x25519plus.native.0rtt."+Convert.ToBase64String(new byte[1184]).TrimEnd('=').Replace('+','-').Replace('/','_');
    static string Fragmented(string mask)=>$"vless://{Id}@f.example.org:443?type=tcp&security=tls&sni=f.example.org&fp=chrome&fm={Uri.EscapeDataString(mask)}#Germany%203";

    // One server of every kind, as providers write them.
    static string[] EveryLink()=>[
        SampleUri(),Tls(),Grpc(),
        $"vless://{Id}@ws.example.org:443?type=ws&security=tls&sni=ws.example.org&host=cdn.example.org&path=%2Fray%3Fed%3D2048&fp=firefox#NL%201",
        $"vless://{Id}@up.example.org:443?type=httpupgrade&security=tls&sni=up.example.org&path=%2Fup#Finland",
        $"vless://{Id}@x.example.org:443?type=xhttp&security=tls&sni=x.example.org&path=%2Fx&mode=packet-up&extra={Uri.EscapeDataString("{\"xPaddingBytes\":\"100-200\"}")}#Japan",
        $"vless://{Id}@e.example.org:8443?type=tcp&security=none&encryption={EncryptionKey()}#Encrypted",
        Fragmented("{\"tcp\":[{\"type\":\"fragment\",\"settings\":{\"packets\":\"tlshello\",\"length\":\"20-30\",\"delay\":\"0\"}}]}"),
        "vmess://"+B64(JsonSerializer.Serialize(new{v="2",ps="🇫🇷 Paris",add="m.example.org",port="443",id=Id,aid="0",scy="auto",net="ws",type="none",host="m.example.org",path="/m",tls="tls",sni="m.example.org"})),
        "trojan://pass%2Fword@t.example.org:443?sni=t.example.org&type=tcp#Poland",
        "ss://"+B64("chacha20-ietf-poly1305:secret").TrimEnd('=')+"@s.example.org:8388#Sweden",
        "ss://"+B64("aes-256-gcm:se@cret@old.example.org:8388")+"#Old%20form",
        "hysteria2://pa%3Ass@h.example.org:443,20000-30000/?sni=h.example.org&obfs=salamander&obfs-password=mask&alpn=h3#Turkey",
        $"tuic://{Id}:secret@u.example.org:443?sni=u.example.org&congestion_control=bbr&udp_relay_mode=native&alpn=h3#Austria",
        "anytls://secret@a.example.org:443?sni=a.example.org#Spain",
        "socks://"+B64("user:secret")+"@p.example.org:1080#Proxy",
        "hysteria://h1.example.org:443?protocol=udp&auth=secret&peer=h1.example.org&upmbps=50&downmbps=100%20Mbps&obfs=xplus&obfsParam=mask&alpn=hysteria#Older",
        $"wireguard://{Uri.EscapeDataString(Key())}@g.example.org:51820?publickey={Uri.EscapeDataString(Key())}&address=10.7.0.2%2F32,fd00::2%2F128&reserved=1,2,3&mtu=1280#Guard",
        "http://user:secret@w.example.org:3128#Web",
        "https://user:secret@w2.example.org:8443?sni=w2.example.org#Web%20TLS"];

    const string ClashText="""
        mixed-port: 7890
        proxies:
          - {name: "🇩🇪 Берлин, 1", type: vless, server: c1.example.org, port: 443, uuid: 7c0f2a4e-1b5d-4e8a-9f36-2d8b7a60c5e1, tls: true, servername: c1.example.org, network: ws, ws-opts: {path: /ws, headers: {Host: c1.example.org}}}
          - name: 'It''s Oslo' # comment
            type: trojan
            server: c2.example.org
            port: 443
            password: "p#ss: \u0031"
            sni: c2.example.org
            alpn:
            - h2
            - http/1.1
          - name: Shadow
            type: ss
            server: c3.example.org
            port: 8388
            cipher: aes-128-gcm
            password: secret
            plugin: obfs
            plugin-opts:
              mode: tls
              host: example.com
          - {name: Broken, type: snell, server: c4.example.org, port: 1}
        proxy-groups:
          - {name: Auto, type: url-test, proxies: [Shadow]}
        """;

    static void Formats()
    {
        var all=SubscriptionParser.Parse(string.Join('\n',EveryLink()));
        Check(all.Nodes.Count==20 && all.Skipped==0,"links of every protocol");
        string Kinds(Subscription s)=>string.Join(' ',s.Nodes.Select(n=>n.Type+"/"+n.Network));
        Check(Kinds(all)=="vless/tcp vless/tcp vless/grpc vless/ws vless/httpupgrade vless/xhttp vless/tcp vless/tcp vmess/ws trojan/tcp shadowsocks/tcp shadowsocks/tcp hysteria2/tcp tuic/tcp anytls/tcp socks/tcp hysteria/tcp wireguard/tcp http/tcp http/tcp",
            "protocols and transports");
        Check(all.Nodes[9].Secret=="pass/word" && all.Nodes[10].Secret=="secret" && all.Nodes[11] is {Secret:"se@cret",Cipher:"aes-256-gcm"} &&
            all.Nodes[12] is {Secret:"pa:ss",Obfs:"mask",Ports:"443:443,20000:30000"} && all.Nodes[15].User=="user","passwords, port hopping and obfuscation");
        Check(all.Nodes[16] is {Up:50,Down:100,Secret:"secret",Obfs:"mask"} && all.Nodes[17] is {Reserved:"1,2,3",Guard:{Mtu:1280,HasV6:true},IsEndpoint:true} &&
            all.Nodes[18] is {Plain:true,Weak:true,User:"user"} && all.Nodes[19] is {Plain:false,Weak:false,Secret:"secret"},"speeds, reserved bytes and HTTP proxies");
        Check(all.Nodes.Where(n=>n.NeedsRelay).Select(n=>n.Host).SequenceEqual(new[]{"x.example.org","e.example.org","f.example.org"}),"only XHTTP, encryption and masks need Xray");
        Check(!all.Nodes[6].Weak && all.Nodes[15].Weak && !all.Nodes[10].Weak,"VLESS Encryption is not a plain connection");
        Check(all.Nodes.Select(n=>JsonSerializer.Deserialize<VpnNode>(JsonSerializer.Serialize(n))!).All(n=>{n.Validate();return true;}),"every server survives saving");

        // The same servers in the JSON of sing-box come back unchanged.
        var relay=Relay.Create();
        var direct=all.Nodes.Where(n=>!n.NeedsRelay).ToList();
        var back=SubscriptionParser.Parse(JsonSerializer.Serialize(new{outbounds=direct.Select((n,i)=>n.Outbound("n"+i)).ToArray()}));
        foreach(var (one,two) in back.Nodes.Zip(direct))one.Name=two.Name;
        Check(back.Nodes.Count==direct.Count && JsonSerializer.Serialize(back.Nodes)==JsonSerializer.Serialize(direct),"sing-box JSON of every protocol");
        Check(JsonSerializer.Deserialize<Relay>(JsonSerializer.Serialize(relay))==relay,"Xray settings reach the elevated process");
        Throws(()=>all.Nodes[5].Outbound(),"a server for Xray never starts without it");
        string config=relay.Configuration(Relay.Needed(all.Nodes));
        Check(config.Contains("20-30") && config.Contains("xPaddingBytes") && config.Contains("mlkem768x25519plus") && config.Contains("\"listen\":\"127.0.0.1\"") &&
            config.Contains("\"outboundTag\":\"blocked\""),"Xray gets its servers and refuses strangers");
        var renamed=JsonSerializer.Deserialize<VpnNode>(JsonSerializer.Serialize(all.Nodes[5]))!;renamed.Name="Other";
        Check(relay.Configuration([renamed]).Contains(JsonSerializer.Serialize(relay.Outbound("a",all.Nodes[5])).Split("uuid\":\"")[1][..36]),"a new label does not restart Xray");
        var hostile=SubscriptionParser.Parse(Fragmented("{\"tcp\":[{\"type\":\"fragment\",\"settings\":{\"packets\":\"tlshello\",\"length\":\"1-2\",\"file\":\"C:/secret\"}}],\"path\":\"C:/x\"}"));
        Check(!relay.Configuration(hostile.Nodes).Contains("C:/"),"unknown keys of a mask are dropped");
        Throws(()=>SubscriptionParser.Parse(Fragmented("{\"tcp\":[{\"type\":\"exec\",\"settings\":{}}]}")),"unknown masks are refused");

        var clash=SubscriptionParser.Parse(ClashText);
        Check(clash.Nodes.Count==3 && clash.Skipped==1 && clash.Nodes[0] is {Name:"🇩🇪 Берлин, 1",Path:"/ws"} && clash.Nodes[1] is {Name:"It's Oslo",Secret:"p#ss: 1",Alpn:"h2,http/1.1"} &&
            clash.Nodes[2].PluginOptions=="obfs=tls;obfs-host=example.com","Clash list");
        Check(SubscriptionParser.Parse(B64(ClashText)).Nodes.Count==3,"Clash list in Base64");
        var sip=SubscriptionParser.Parse("""{"version":1,"servers":[{"remarks":"NL","server":"q.example.org","server_port":8388,"method":"aes-256-gcm","password":"x"}]}""");
        Check(sip.Selected is {Name:"NL",Type:"shadowsocks"},"SIP008 list");
        var xray=SubscriptionParser.Parse(JsonSerializer.Serialize(new[]{new{remarks="Берлин",outbounds=new object[]{new{protocol="trojan",
            settings=new{servers=new[]{new{address="j.example.org",port=443,password="x"}}},streamSettings=new{network="ws",security="tls",
            tlsSettings=new{serverName="j.example.org"},wsSettings=new{path="/j",headers=new{Host="j.example.org"}}}},new{protocol="freedom"}}}}));
        Check(xray.Selected is {Name:"Берлин",Type:"trojan",Path:"/j",WebHost:"j.example.org"},"Xray profile with another protocol");

        OtherFormats();

        const string sub="https://example.org/sub/1";
        foreach(string wrapped in new[]{"happ://add/"+sub,"v2raytun://import/"+sub,"hiddify://import/"+sub+"#Name","clash://install-config?url="+Uri.EscapeDataString(sub),
            "sing-box://import-remote-profile?url="+Uri.EscapeDataString(sub)+"#Name","sub://"+B64(sub),"streisand://import/"+B64(sub)})
            Check(SubscriptionParser.Clean(wrapped).StartsWith(sub),"app link "+wrapped.Split(':')[0]);
        try{SubscriptionParser.Clean("happ://crypt5/example");throw new Exception("protected");}
        catch(InvalidDataException e){Check(e.Message==SubscriptionParser.ProtectedLink,"protected Happ link explains itself");}

        foreach(var (name,code) in new[]{("🇩🇪 Fast 1","DE"),("Амстердам 2","NL"),("Северная Македония","MK"),("us-03","US"),("[JP] Tokyo","JP"),("Сервер in 1","?"),("🇪🇺 Автовыбор","EU"),("Гонконг","HK")})
            Check(Countries.Of(name).Code==code,"country of "+name);
        Check(new[]{"DE","NL","US","JP","RU","EU","KZ"}.All(c=>Countries.Flag(c)!=null) && Countries.Flag("?")==null && Countries.World.Length==1440*560,"flags and map");
        Check(Countries.World[(int)((84-52.5)*4)*1440+(int)((180+13.4)*4)]==Countries.Get("DE").Cell,"Berlin is in Germany on the map");
        // A ring that crossed the 180th meridian once drew a line of Russia through Canada and Greenland.
        Check(Enumerable.Range(0,560).All(y=>Enumerable.Range((int)((180-140)*4),(int)(150*4)).All(x=>Countries.World[y*1440+x]!=Countries.Get("RU").Cell)),"no Russia between Alaska and Norway");

        var pool=SubscriptionParser.Parse(string.Join('\n',Tls("🇩🇪 A"),Tls("🇩🇪 B").Replace("security=tls","security=tls&allowInsecure=1"),Tls("🇫🇷 C")));
        var measured=(pool with {Automatic=true,Area="DE"}).WithPing(new(DateTimeOffset.Now,false,[90,20,10]));
        Check(measured.Best==0 && measured.Choose()==pool.Nodes[0] && measured.Choice.StartsWith("Германия"),"the fastest trusted server of the chosen country");
        Check((measured with {Area=""}).Best==2 && (measured with {Ping=new(DateTimeOffset.Now,false,[null,20,10])}).Best==1,"unprotected server only when nothing else answers");
        Throws(()=>(measured with {Area="JP"}).Validate(),"a country without servers cannot be chosen");

        // The provider hands out new addresses with every request.
        string Moving(string label,int host)=>Tls(label).Replace("@","@h"+host+".");
        var first=SubscriptionParser.Parse(Moving("Берлин 1",1)+"\n"+Moving("Париж 1",2)) with {Index=1};
        var second=SubscriptionParser.Parse(Moving("Берлин 1",3)+"\n"+Moving("Париж 1",4)).PreserveSelection(first);
        var third=SubscriptionParser.Parse(Moving("Берлин 1",5)+"\n"+Moving("Париж 1",6)).PreserveSelection(second);
        Check(third.Index==1 && third.Selected.Host.StartsWith("h6.") && Profile.NodeKey(third.Selected)==Profile.NodeKey(first.Selected),"choice and rules survive new addresses");
    }

    // The key of AmneziaVPN: four bytes of length, then zlib.
    static string AmneziaKey(object content)
    {
        var plain=JsonSerializer.SerializeToUtf8Bytes(content);
        using var packed=new MemoryStream();
        packed.Write([(byte)(plain.Length>>24),(byte)(plain.Length>>16),(byte)(plain.Length>>8),(byte)plain.Length]);
        using(var zip=new System.IO.Compression.ZLibStream(packed,System.IO.Compression.CompressionLevel.Optimal,true))zip.Write(plain);
        return "vpn://"+Convert.ToBase64String(packed.ToArray()).TrimEnd('=').Replace('+','-').Replace('/','_');
    }
    static void OtherFormats()
    {
        void Refused(string text,string message,string label)
        {
            try{SubscriptionParser.Parse(text);}catch(InvalidDataException e){Check(e.Message==message,label);return;}
            Check(false,label);
        }
        string mine=Key(),peer=Key(),file=Config(mine,peer);
        Check(SubscriptionParser.Parse("# Client\n"+file).Selected is {Type:"wireguard",Host:"198.51.100.10",Port:51820,Guard:{} one} && one.PrivateKey==mine && one.PublicKey==peer && one.Psk!=null,"file of a WireGuard client");
        Refused(file.Replace("MTU = 1380","MTU = 1380\nJc = 4\nS1 = 30"),ServerLinks.AmneziaWg,"file of AmneziaWG explains itself");

        object Container(string kind,string config)=>new Dictionary<string,object>{["container"]="amnezia-"+kind,[kind]=new {last_config=config}};
        string xray=JsonSerializer.Serialize(new{inbounds=new[]{new {listen="127.0.0.1",port=10808,protocol="socks"}},outbounds=new[]{new {protocol="vless",
            settings=new {vnext=new[]{new {address="203.0.113.5",port=443,users=new[]{new {id=Id,flow="xtls-rprx-vision",encryption="none"}}}}},
            streamSettings=new {network="tcp",security="reality",realitySettings=new {serverName="cover.example.org",publicKey=PublicFixture(),shortId="ab12",fingerprint="chrome"}}}}});
        string guard=JsonSerializer.Serialize(new{config=file,hostName="198.51.100.10"});
        var own=SubscriptionParser.Parse(AmneziaKey(new{description="Мой VPS",containers=new[]{Container("awg","{}"),Container("xray",xray),Container("wireguard",guard)}}));
        Check(own.Nodes.Count==2 && own.Nodes[0] is {Name:"Мой VPS",Type:"vless",Host:"203.0.113.5",Security:"REALITY"} && own.Nodes[1] is {Name:"Мой VPS",Type:"wireguard",Port:51820},"Amnezia key with Xray and WireGuard");
        Refused(AmneziaKey(new{containers=new[]{Container("awg","{}")}}),ServerLinks.AmneziaWg,"Amnezia key with AmneziaWG only");
        Refused(AmneziaKey(new{api_config=new {service_type="amnezia-premium"}}),SubscriptionParser.AmneziaPremium,"Amnezia Premium key explains itself");
        Refused("vpn://"+B64("broken"),"Не удалось прочитать ключ Amnezia. Скопируй его целиком.","damaged Amnezia key");

        Check(!SubscriptionParser.IsLink("http://user:secret@w.example.org:3128#Web") && SubscriptionParser.IsLink("http://example.org/list"),"an HTTP proxy is not the address of a list");
        Refused("wireguard://"+Uri.EscapeDataString(mine)+"@g.example.org:1?publickey="+Uri.EscapeDataString(peer)+"&address=10.7.0.2&reserved=1,2,300",SubscriptionParser.Unavailable,"wrong reserved bytes");

        var clash=SubscriptionParser.Parse($$$"""
            proxies:
              - {name: Guard, type: wireguard, server: k1.example.org, port: 51820, ip: 10.7.0.2, private-key: {{{mine}}}, public-key: {{{peer}}}, reserved: [1, 2, 3], udp: true}
              - {name: Older, type: hysteria, server: k2.example.org, port: 443, auth-str: secret, up: 30 Mbps, down: 1 Gbps, sni: k2.example.org}
              - {name: Web, type: http, server: k3.example.org, port: 443, username: user, password: secret, tls: true, sni: k3.example.org}
              - {name: Socks, type: socks5, server: k4.example.org, port: 1080}
              - {name: Changed, type: wireguard, server: k5.example.org, port: 1, ip: 10.7.0.2, private-key: {{{mine}}}, public-key: {{{peer}}}, amnezia-wg-option: {jc: 4}}
            """);
        Check(clash.Nodes.Count==4 && clash.Skipped==1 && clash.Nodes[0] is {Reserved:"1,2,3",Guard.Address:["10.7.0.2/32"]} && clash.Nodes[1] is {Up:30,Down:1000,Secret:"secret"} &&
            clash.Nodes[2] is {Type:"http",Plain:false,User:"user"} && clash.Nodes[3] is {Type:"socks",User:null},"WireGuard, Hysteria and proxies in a Clash list");

        var foreign=SubscriptionParser.Parse(JsonSerializer.Serialize(new{outbounds=new object[]{
            new {protocol="wireguard",tag="Guard",settings=new {secretKey=mine,address=new[]{"10.7.0.2/32"},peers=new[]{new {publicKey=peer,endpoint="x1.example.org:2408"}},reserved=new[]{1,2,3},mtu=1280}},
            new {protocol="hysteria",tag="Second",settings=new {version=2,address="x2.example.org",port=443},streamSettings=new {network="hysteria",security="tls",tlsSettings=new {serverName="x2.example.org"},hysteriaSettings=new {version=2,auth="secret"}}},
            new {protocol="socks",tag="Socks",settings=new {servers=new[]{new {address="x3.example.org",port=1080,users=new[]{new {user="user",pass="secret"}}}}}},
            new {protocol="freedom"}}}));
        Check(foreign.Nodes.Count==3 && foreign.Nodes[0] is {Type:"wireguard",Port:2408,Reserved:"1,2,3"} && foreign.Nodes[1] is {Type:"hysteria2",Secret:"secret"} && foreign.Nodes[2] is {Type:"socks",User:"user",Secret:"secret"},
            "WireGuard, Hysteria2 and SOCKS5 of Xray");
        var old=SubscriptionParser.Parse(JsonSerializer.Serialize(new{outbounds=new object[]{new {type="wireguard",tag="Guard",server="y.example.org",server_port=2408,private_key=mine,peer_public_key=peer,local_address=new[]{"10.7.0.2/32"}}}}));
        Check(old.Selected is {Type:"wireguard",Port:2408},"WireGuard of an older sing-box");
    }

    sealed class Redirects(string[] steps):HttpMessageHandler
    {
        internal readonly List<(string Url,bool Device)> Seen=[];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel)
        {
            Seen.Add((request.RequestUri!.AbsoluteUri,request.Headers.Contains("x-hwid")));
            if(Seen.Count>steps.Length)return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Tls())});
            var reply=new HttpResponseMessage(HttpStatusCode.Found);reply.Headers.Location=new Uri(steps[Seen.Count-1],UriKind.RelativeOrAbsolute);
            return Task.FromResult(reply);
        }
    }
    static async Task FormatsNetwork()
    {
        var moves=new Redirects(["/new","https://cdn.example.net/list"]);
        var moved=await SubscriptionClient.Fetch("https://example.org/sub",true,default,moves);
        Check(moved.Source=="https://example.org/sub" && moves.Seen.Select(x=>x.Device).SequenceEqual(new[]{true,true,false}),"redirects are followed, the device id stays with its site");
        foreach(string bad in new[]{"http://example.org/plain","https://127.0.0.1/","https://10.0.0.1/x"})
        {
            bool refused=false;
            try{await SubscriptionClient.Fetch("https://example.org/sub",false,default,new Redirects([bad]));}catch(InvalidDataException){refused=true;}
            Check(refused,"refuse redirect to "+bad);
        }
        var all=SubscriptionParser.Parse(string.Join('\n',EveryLink()));
        var relay=Relay.Create();
        await Engines.CheckRelay(relay.Configuration(Relay.Needed(all.Nodes)));
        var ready=await SubscriptionClient.CheckEngine(all);
        Check(ready.Nodes.Count==all.Nodes.Count,"sing-box and Xray accept every protocol");
        // The configuration of the tunnel itself. Parsing it needs no administrator rights.
        var tunnel=Settings.Factory().Profile();
        tunnel.Default=Route.Vpn;tunnel.Node=all.Nodes[6];
        foreach(var node in all.Nodes)tunnel.Pins[Profile.NodeKey(node)]=node;
        tunnel.Rules[0].Mode=Route.Vpn;tunnel.Rules[0].ServerId=Profile.NodeKey(all.Nodes[5]);
        string routes=Routing.Build(tunnel,1080,board:new Switchboard(),relay:relay);
        await Engines.Check(routes);
        Check(routes.Contains("\"type\":\"tun\"") && routes.Contains("|xray)") && routes.Contains($"\"server_port\":{relay.Port}"),"tunnel with servers of both engines, Xray stays outside of it");
        using var xray=await Relay.Start(relay,all.Nodes);
        Check(xray is {Exited:false},"Xray starts from the input stream");
    }
}
