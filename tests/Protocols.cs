using Moonlithe;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

internal static partial class Tests
{
    // A link as a provider writes it, and the inbound that has to understand it. Xray serves what sing-box cannot.
    sealed record Protocol(string Name,string Link,object Server,bool Xray=false,bool Udp=true);

    // Real traffic of every protocol. Both engines run as servers on loopback, the client is the configuration that
    // Moonlithe builds. Each server lets through one address of a test network, so a request that arrives has
    // certainly used its own protocol. Certificates and keys live in memory only.
    static async Task Protocols()
    {
        // Xray sends TCP and UDP to the same port. Windows may keep a port that is free for TCP from UDP, so try until both work.
        (TcpListener Tcp,UdpClient Udp) Both()
        {
            for(int i=0;;i++)
            {
                var tcp=new TcpListener(IPAddress.Loopback,0);tcp.Start();
                try{return (tcp,new UdpClient(new IPEndPoint(IPAddress.Loopback,((IPEndPoint)tcp.LocalEndpoint).Port)));}
                catch(SocketException) when(i<2000){tcp.Stop();}
            }
        }
        var (origin,datagrams)=Both();
        using var closing=origin;using var closed=datagrams;
        int port=((IPEndPoint)origin.LocalEndpoint).Port;
        using var stop=new CancellationTokenSource();
        var answers=Answer(datagrams,stop.Token);
        var used=new HashSet<int>{port};
        // Free for both, because some protocols listen on TCP and UDP at once.
        int Port()
        {
            for(int i=0;i<2000;i++)
            {
                int p=Engines.FreePort();
                try{using var udp=new UdpClient(new IPEndPoint(IPAddress.Loopback,p));}catch(SocketException){continue;}
                if(used.Add(p))return p;
            }
            throw new Exception("No free ports");
        }

        using var key=RSA.Create(2048);
        var request=new CertificateRequest("CN=example.org",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        var names=new SubjectAlternativeNameBuilder();names.AddDnsName("*.example.org");request.CertificateExtensions.Add(names.Build());
        using var certificate=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddHours(1));
        string cert=certificate.ExportCertificatePem(),secret=key.ExportPkcs8PrivateKeyPem(),pin="&pcs="+Convert.ToHexString(SHA256.HashData(certificate.RawData)).ToLowerInvariant();
        object Tls(params string[] alpn)=>alpn.Length==0?new {enabled=true,certificate=cert,key=secret}:new {enabled=true,certificate=cert,key=secret,alpn};
        object XrayTls(string[] alpn,string? ech=null)
        {
            Dictionary<string,object> tls=new() {["alpn"]=alpn,["certificates"]=new[]{new {certificate=cert.Split('\n'),key=secret.Split('\n')}}};
            if(ech!=null)tls["echServerKeys"]=ech;
            return tls;
        }
        async Task<string> Ask(string engine,string arguments)
        {
            using var locked=Engines.LockAndCheck(engine);
            using var run=Process.Start(new ProcessStartInfo(locked.Name,arguments){CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true})!;
            string text=await run.StandardOutput.ReadToEndAsync();await run.WaitForExitAsync();
            return text;
        }
        var pairs=Regex.Matches(await Ask(Engines.Xray,"vlessenc"),"\"(decryption|encryption)\": \"([^\"]+)\"").Select(m=>m.Groups[2].Value).ToArray();
        var ech=(await Ask(Engines.Xray,"tls ech --serverName cover.example.org")).Split('\n').Select(l=>l.Trim()).Where(l=>l.Length>40 && !l.Contains(' ')).ToArray();
        if(pairs.Length!=4 || ech.Length!=2)throw new Exception("Xray printed no keys");
        var (ours,theirs)=(await Pair(),await Pair());
        string psk=Key(),strong=Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),short_=Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));

        // It has to stay silent.
        const string Stranger="Hysteria2 with another certificate than pinned";
        var list=new List<Protocol>();
        void Sing(string name,Func<int,string> link,object inbound,bool udp=true)
        {
            int p=Port();var body=JsonSerializer.SerializeToNode(inbound)!.AsObject();
            body["tag"]="in"+list.Count;body["listen_port"]=p;if(body["type"]!.GetValue<string>()!="wireguard")body["listen"]="127.0.0.1";
            list.Add(new(name,link(p)+"#Check%20"+list.Count,body,false,udp));
        }
        void Xray(string name,Func<int,string> link,string decryption,object stream)
        {
            int p=Port();
            list.Add(new(name,link(p)+"#Check%20"+list.Count,new {tag="in"+list.Count,listen="127.0.0.1",port=p,protocol="vless",
                settings=new {decryption,clients=new[]{new {id=Id}}},streamSettings=stream},true));
        }
        string Vless(string host,int p,string rest)=>$"vless://{Id}@{host}.example.org:{p}?{rest}";
        string Vmess(string host,int p,string net,string path)=>"vmess://"+B64(JsonSerializer.Serialize(new{v="2",ps="",add=host+".example.org",port=p.ToString(),id=Id,aid="0",scy="auto",net,type="none",host=host+".example.org",path,tls="tls",sni=host+".example.org"}));
        object[] uuids=[new {uuid=Id}];

        Sing("VLESS WebSocket with early data",p=>Vless("ws",p,"type=ws&security=tls&sni=ws.example.org&path=%2Fray%3Fed%3D2048&fp=firefox"),
            new {type="vless",users=uuids,tls=Tls("http/1.1"),transport=new {type="ws",path="/ray",max_early_data=2048,early_data_header_name="Sec-WebSocket-Protocol"}});
        Sing("VLESS HTTPUpgrade",p=>Vless("up",p,"type=httpupgrade&security=tls&sni=up.example.org&path=%2Fup"),new {type="vless",users=uuids,tls=Tls("http/1.1"),transport=new {type="httpupgrade",path="/up"}});
        Sing("VLESS TLS with a split hello",p=>Vless("f",p,"type=tcp&security=tls&sni=f.example.org&fp=chrome"+pin+"&fm="+Uri.EscapeDataString("{\"tcp\":[{\"type\":\"fragment\",\"settings\":{\"packets\":\"tlshello\",\"length\":\"20-30\",\"delay\":\"0\"}}]}")),
            new {type="vless",users=uuids,tls=Tls("h2","http/1.1")});
        Sing("VMess WebSocket",p=>Vmess("m",p,"ws","/m"),new {type="vmess",users=new[]{new {uuid=Id,alterId=0}},tls=Tls("http/1.1"),transport=new {type="ws",path="/m"}});
        Sing("VMess HTTP/2",p=>Vmess("m2",p,"h2","/two"),new {type="vmess",users=new[]{new {uuid=Id,alterId=0}},tls=Tls("h2"),transport=new {type="http",path="/two"}});
        Sing("Trojan",p=>$"trojan://pass%2Fword@t.example.org:{p}?sni=t.example.org&type=tcp",new {type="trojan",users=new[]{new {password="pass/word"}},tls=Tls("h2","http/1.1")});
        Sing("Shadowsocks",p=>"ss://"+B64("chacha20-ietf-poly1305:secret").TrimEnd('=')+"@s.example.org:"+p,new {type="shadowsocks",method="chacha20-ietf-poly1305",password="secret"});
        Sing("Shadowsocks 2022 AES-256",p=>"ss://2022-blake3-aes-256-gcm:"+Uri.EscapeDataString(strong)+"@s2.example.org:"+p,new {type="shadowsocks",method="2022-blake3-aes-256-gcm",password=strong});
        Sing("Shadowsocks 2022 AES-128",p=>"ss://"+B64("2022-blake3-aes-128-gcm:"+short_)+"@s3.example.org:"+p,new {type="shadowsocks",method="2022-blake3-aes-128-gcm",password=short_});
        Sing("Hysteria2 with a mask and a port range",p=>$"hysteria2://pa%3Ass@h.example.org:{p},{p}-{p}/?sni=h.example.org&obfs=salamander&obfs-password=mask",
            new {type="hysteria2",users=new[]{new {password="pa:ss"}},obfs=new {type="salamander",password="mask"},tls=Tls("h3")});
        string pinned="&insecure=1&pinSHA256="+string.Join(':',Convert.ToHexString(SHA256.HashData(certificate.RawData)).Chunk(2).Select(c=>new string(c)));
        Sing("Hysteria2 with a pinned certificate",p=>$"hysteria2://pa%3Ass@hp.example.org:{p}/?sni=hp.example.org"+pinned,
            new {type="hysteria2",users=new[]{new {password="pa:ss"}},tls=Tls("h3")});
        Sing("Hysteria2 with a pin, a mask and a port range",p=>$"hy2://pa%3Ass@hq.example.org:{p},{p}-{p}/?sni=hq.example.org&obfs=salamander&obfs-password=mask"+pinned,
            new {type="hysteria2",users=new[]{new {password="pa:ss"}},obfs=new {type="salamander",password="mask"},tls=Tls("h3")});
        Sing(Stranger,p=>$"hysteria2://pa%3Ass@hx.example.org:{p}/?sni=hx.example.org&insecure=1&pinSHA256="+new string('A',64),
            new {type="hysteria2",users=new[]{new {password="pa:ss"}},tls=Tls("h3")});
        Sing("Hysteria",p=>$"hysteria://h1.example.org:{p}?protocol=udp&auth=secret&peer=h1.example.org&upmbps=50&downmbps=100&obfs=xplus&obfsParam=mask&alpn=hysteria",
            new {type="hysteria",up_mbps=100,down_mbps=50,obfs="mask",users=new[]{new {auth_str="secret"}},tls=Tls("hysteria")});
        Sing("TUIC",p=>$"tuic://{Id}:secret@u.example.org:{p}?sni=u.example.org&congestion_control=bbr&udp_relay_mode=native&alpn=h3",
            new {type="tuic",users=new[]{new {uuid=Id,password="secret"}},congestion_control="bbr",tls=Tls("h3")});
        Sing("AnyTLS",p=>$"anytls://secret@a.example.org:{p}?sni=a.example.org",new {type="anytls",users=new[]{new {password="secret"}},tls=Tls()});
        Sing("SOCKS5",p=>"socks://"+B64("user:secret")+"@p.example.org:"+p,new {type="socks",users=new[]{new {username="user",password="secret"}}});
        Sing("HTTP",p=>"http://user:secret@w.example.org:"+p,new {type="http",users=new[]{new {username="user",password="secret"}}},false);
        Sing("HTTPS",p=>$"https://user:secret@w2.example.org:{p}?sni=w2.example.org",new {type="http",users=new[]{new {username="user",password="secret"}},tls=Tls("http/1.1")},false);
        Sing("WireGuard",p=>$"wireguard://{Uri.EscapeDataString(ours.Secret)}@g.example.org:{p}?publickey={Uri.EscapeDataString(theirs.Public)}&presharedkey={Uri.EscapeDataString(psk)}&address=10.77.43.2%2F32&mtu=1380",
            new {type="wireguard",system=false,address=new[]{"10.77.43.1/24"},private_key=theirs.Secret,mtu=1380,peers=new[]{new {public_key=ours.Public,pre_shared_key=psk,allowed_ips=new[]{"10.77.43.2/32"}}}});
        object Xhttp(object tls)=>new {network="xhttp",security="tls",tlsSettings=tls,xhttpSettings=new {path="/x"}};
        foreach(string mode in new[]{"packet-up","stream-up","stream-one"})
            Xray("XHTTP "+mode,p=>Vless("x"+mode.Replace("-",""),p,$"type=xhttp&security=tls&sni=x.example.org&path=%2Fx&mode={mode}&alpn=h2"+pin),"none",Xhttp(XrayTls(["h2"])));
        Xray("XHTTP with a hidden name (ECH)",p=>Vless("ech",p,"type=xhttp&security=tls&sni=ech.example.org&path=%2Fx&alpn=h2&ech="+Uri.EscapeDataString(ech[0])+pin),"none",Xhttp(XrayTls(["h2"],ech[1])));
        Xray("gRPC multi",p=>Vless("gm",p,"type=grpc&security=tls&sni=gm.example.org&serviceName=Test&mode=multi&alpn=h2"+pin),"none",new {network="grpc",security="tls",tlsSettings=XrayTls(["h2"]),grpcSettings=new {serviceName="Test",multiMode=true}});
        Xray("TCP with an HTTP header",p=>Vless("hh",p,"type=tcp&headerType=http&security=none&host=cover.example.org&path=%2F"),"none",new {network="raw",security="none",rawSettings=new {header=new {type="http"}}});
        Xray("VLESS Encryption X25519",p=>Vless("e",p,"type=tcp&security=none&encryption="+pairs[1]),pairs[0],new {network="raw",security="none"});
        Xray("VLESS Encryption ML-KEM-768",p=>Vless("e2",p,"type=tcp&security=none&encryption="+pairs[3]),pairs[2],new {network="raw",security="none"});

        string Place(int i)=>"192.0.2."+(10+i);
        var singular=list.Select((p,i)=>(p,i)).Where(x=>!x.p.Xray).ToArray();var foreign=list.Select((p,i)=>(p,i)).Where(x=>x.p.Xray).ToArray();
        bool Endpoint(Protocol p)=>((JsonObject)p.Server)["type"]!.GetValue<string>()=="wireguard";
        string sing=JsonSerializer.Serialize(new{
            log=new{level="info"},outbounds=new[]{new {type="direct",tag="local"}},
            inbounds=singular.Where(x=>!Endpoint(x.p)).Select(x=>x.p.Server),
            endpoints=singular.Where(x=>Endpoint(x.p)).Select(x=>{var o=(JsonObject)x.p.Server.DeepCopy();o["listen_port"]=((JsonObject)x.p.Server)["listen_port"]!.DeepClone();return o;}),
            route=new{rules=singular.Select(x=>(object)new {inbound=new[]{"in"+x.i},ip_cidr=Place(x.i)+"/32",action="route",outbound="local",override_address="127.0.0.1",override_port=port}).Append(new {action="reject"})}
        });
        string xray=JsonSerializer.Serialize(new{
            log=new {loglevel="warning",access="none"},inbounds=foreign.Select(x=>x.p.Server),
            outbounds=new object[]{new {tag="blocked",protocol="blackhole"},new {tag="local",protocol="freedom",settings=new {redirect="127.0.0.1:"+port,finalRules=new[]{new {action="allow"}}}}},
            routing=new {domainStrategy="AsIs",rules=foreign.Select(x=>new {inboundTag=new[]{"in"+x.i},ip=new[]{Place(x.i)},outboundTag="local"})}
        });

        var nodes=list.Select(p=>SubscriptionParser.Parse(p.Link).Selected).ToArray();
        Check(nodes.Zip(list).All(x=>x.First.NeedsRelay==x.Second.Xray || x.Second.Name.Contains("split hello") || x.Second.Name.Contains("pin")),"each server gets its engine");
        var profile=new Profile{Default=Route.Direct,Node=nodes[0],Rules=[..nodes.Select((n,i)=>Rule.Create("Check "+i,Place(i),Route.Vpn))]};
        for(int i=0;i<nodes.Length;i++){string id=Profile.NodeKey(nodes[i]);profile.Pins[id]=nodes[i];profile.Rules[i].ServerId=id;}
        var relay=Relay.Create();int input=Port();
        // Names of the test servers lead to this computer, which a subscription is not allowed to do. Nothing else is changed.
        var client=JsonNode.Parse(Routing.Build(profile,0,input,relay:relay))!;
        foreach(var o in client["outbounds"]!.AsArray().Where(o=>o!["server"]?.GetValue<string>().EndsWith(".example.org")==true))
        {
            o!["server"]="127.0.0.1";
            if(o["tls"] is JsonObject tls)tls["certificate"]=cert;
        }
        foreach(var peer in client["endpoints"]!.AsArray().SelectMany(e=>e!["peers"]!.AsArray()))peer!["address"]="127.0.0.1";
        var carried=JsonNode.Parse(relay.Configuration(Relay.Needed(nodes)))!;
        foreach(var o in carried["outbounds"]!.AsArray().Where(o=>o!["settings"]?["address"]!=null))o!["settings"]!["address"]="127.0.0.1";

        using var singServer=await Engines.StartCore(sing);
        using var xrayServer=await Engines.StartRelay(xray,((JsonElement)JsonSerializer.SerializeToElement(foreign[0].p.Server)).GetProperty("port").GetInt32());
        using var sidecar=await Engines.StartRelay(carried.ToJsonString(),relay.Port);
        using var core=await Engines.StartCore(client.ToJsonString());
        var failed=new List<string>();
        for(int i=0;i<list.Count;i++)
        {
            var timer=Stopwatch.StartNew();
            if(list[i].Name==Stranger)
            {
                Check(!await Echo(input,Place(i),port,origin) && !await EchoUdp(input,Place(i),port,i),"nothing goes to a server with another certificate");
                continue;
            }
            bool tcp=await Echo(input,Place(i),port,origin),udp=!list[i].Udp || await EchoUdp(input,Place(i),port,i);
            Console.WriteLine($"{(tcp&&udp?"OK":"NO")}  {list[i].Name}: TCP {(tcp?"yes":"NO")}, UDP {(!list[i].Udp?"not in this protocol":udp?"yes":"NO")}, {timer.ElapsedMilliseconds} ms");
            if(!tcp || !udp)failed.Add(list[i].Name);
        }
        // An address that belongs to no server must not come back by any way.
        bool stranger=await EchoUdp(input,"192.0.2.250",port,250);
        stop.Cancel();await answers;
        foreach(var (name,child) in new[]{("server sing-box",singServer),("server Xray",xrayServer),("Xray",sidecar),("sing-box",core)})
            if(failed.Count>0 && child.Error!="")Console.WriteLine(name+": "+child.Error);
        Check(failed.Count==0,"real traffic of "+(list.Count-1)+" kinds of servers"+(failed.Count==0?"":", without "+string.Join(", ",failed)));
        Check(!stranger,"nothing arrives without a server");
    }
    static JsonNode DeepCopy(this object node)=>((JsonNode)node).DeepClone();

    // Sends every datagram back.
    static async Task Answer(UdpClient origin,CancellationToken stop)
    {
        while(!stop.IsCancellationRequested)
            try
            {
                var got=await origin.ReceiveAsync(stop);
                await origin.SendAsync(got.Buffer,got.RemoteEndPoint,stop);
            }
            catch(OperationCanceledException){return;}
            // Windows reports a closed port of an earlier sender on the next read.
            catch(SocketException){}
    }
    static async Task<bool> EchoUdp(int proxy,string address,int port,int mark)
    {
        using var limit=new CancellationTokenSource(6000);
        try
        {
            using var control=new TcpClient();await control.ConnectAsync(IPAddress.Loopback,proxy,limit.Token);
            var stream=control.GetStream();var reply=new byte[10];
            await stream.WriteAsync(new byte[]{5,1,0},limit.Token);await stream.ReadExactlyAsync(reply.AsMemory(0,2),limit.Token);
            await stream.WriteAsync(new byte[]{5,3,0,1,0,0,0,0,0,0},limit.Token);await stream.ReadExactlyAsync(reply,limit.Token);
            if(reply[1]!=0 || reply[3]!=1)return false;
            using var socket=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));
            var gate=new IPEndPoint(IPAddress.Loopback,reply[8]<<8|reply[9]);
            byte[] body=[(byte)mark,..RandomNumberGenerator.GetBytes(600)],packet=[0,0,0,1,..IPAddress.Parse(address).GetAddressBytes(),(byte)(port>>8),(byte)port,..body];
            // Datagrams may be lost while a connection is being opened.
            for(int attempt=0;attempt<4;attempt++)
            {
                await socket.SendAsync(packet,gate,limit.Token);
                using var wait=CancellationTokenSource.CreateLinkedTokenSource(limit.Token);wait.CancelAfter(1400);
                try{while(true)if((await socket.ReceiveAsync(wait.Token)).Buffer.AsSpan().EndsWith(body))return true;}
                catch(OperationCanceledException) when(!limit.IsCancellationRequested){}
            }
            return false;
        }
        catch(Exception e) when(e is IOException or SocketException or OperationCanceledException){return false;}
    }
}
