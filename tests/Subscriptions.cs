using Moonlithe;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;

internal static partial class Tests
{
    static string B64(string text)=>Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
    static string PublicFixture()=>Key().TrimEnd('=').Replace('+','-').Replace('/','_');
    static string SampleUri(string name="Швеция",string host="one.example.org",string? key=null)
        =>$"vless://{Guid.NewGuid():D}@{host}:443?encryption=none&flow=xtls-rprx-vision&security=reality&type=tcp&fp=chrome&sni=test.example.org&pbk={key??PublicFixture()}&sid=1234#{Uri.EscapeDataString(name)}";
    static string Tls(string name="Франция",string host="two.example.org")=>$"vless://{Guid.NewGuid():D}@{host}:443?security=tls&sni=test.example.org#{Uri.EscapeDataString(name)}";
    static string Grpc()=>Tls("Финляндия").Replace("security=tls","security=tls&type=grpc&fp=firefox&encryption=none&mode=gun&serviceName=TestService&alpn=h2");
    static Subscription Demo()
    {
        var lines=string.Join('\n',SampleUri("🇸🇪 Швеция"),SampleUri("Германия 1"),SampleUri("Германия 2"),
            Tls(),SampleUri("Нидерланды"),SampleUri("Польша"),Grpc(),SampleUri("Болгария"));
        return SubscriptionParser.Parse(lines,new(){["profile-title"]="Тестовая подписка",
            ["subscription-userinfo"]="download=9663676416; upload=2147483648; total=107374182400; expire=1924992000"})
            with {Active=true,Refresh=true,Source="https://test.example.org/subscriptions/example",Updated=DateTimeOffset.Parse("2026-03-15T12:00:00Z")};
    }

    // Many countries, with addresses that lead nowhere.
    static Subscription DemoWorld()
    {
        string[] names=["🇩🇪 Франкфурт 1","🇩🇪 Франкфурт 2","🇩🇪 Берлин","🇳🇱 Амстердам 1","🇳🇱 Амстердам 2","🇳🇱 Роттердам","🇸🇪 Стокгольм 1","🇸🇪 Стокгольм 2","🇫🇷 Париж","🇫🇷 Марсель",
            "🇵🇱 Варшава","🇫🇮 Хельсинки 1","🇫🇮 Хельсинки 2","🇷🇺 Москва","🇹🇷 Стамбул","🇬🇧 Лондон","🇺🇸 Нью-Йорк","🇺🇸 Лос-Анджелес","🇯🇵 Токио","🇸🇬 Сингапур","🇭🇰 Гонконг","🇮🇳 Мумбаи","🇨🇦 Торонто","Резервный"];
        int?[] pings=[58,64,71,46,52,66,61,79,83,null,69,54,57,38,118,92,164,221,287,246,312,203,177,null];
        var lines=string.Join('\n',names.Select((n,i)=>i%4==3?Tls(n).Replace("two.",$"s{i}."):SampleUri(n,$"s{i}.example.org")));
        return (SubscriptionParser.Parse(lines,new(){["profile-title"]="Моя подписка",["subscription-userinfo"]="download=73663676416; upload=9147483648; total=214748364800; expire=1924992000"})
            with {Active=true,Refresh=true,Automatic=true,Source="https://test.example.org/subscriptions/example",Updated=DateTimeOffset.Parse("2026-03-15T12:00:00Z")})
            .WithPing(new(DateTimeOffset.Now,false,pings));
    }

    static void Subscriptions()
    {
        PingPolicy();
        Formats();
        SeveralSubscriptions();
        BlindChecks();
        Edges();
        string v=SampleUri(),tls=Tls();
        var parsed=SubscriptionParser.Parse("\ufeff"+v+"\n"+tls);
        var node=parsed.Selected;
        Check(parsed.Nodes.Count==2 && node.Name=="Швеция" && node.Security=="REALITY" && parsed.Nodes[1].Security=="TLS","VLESS TLS and REALITY links");
        var headers=new Dictionary<string,string>{{"PROFILE-Title","base64:"+B64("Подписка")},{"Profile-Update-Interval","6"},
            {"subscription-userinfo","upload=3; download=4; total=512; expire=1700000000"},{"X-HWID-Active","true"}};
        var encoded=SubscriptionParser.Parse(B64(v+"\nwireguard://none\n"+v).TrimEnd('='),headers);
        Check(encoded.Skipped==2 && encoded.Nodes.Count==1 && encoded.Title=="Подписка","base64 list, title, unsupported and duplicate entries");
        Check(encoded.DeviceLimit && encoded.Expired && encoded.Download==4 && encoded.Upload==3 && encoded.Total==512 && encoded.Interval==6,"provider metadata, HWID limit and expiry");
        Throws(()=>encoded.Choose(),"expired list cannot start");
        var endpoint=new{address=node.Host,port=443,users=new[]{new{id=node.Uuid,flow=node.Flow,encryption="none"}}};
        var streamSettings=new{network="tcp",security="reality",realitySettings=new{serverName=node.Sni,password=node.PublicKey,shortId="1234",fingerprint="chrome"}};
        object[] outbounds=[new{protocol="vless",settings=new{vnext=new[]{endpoint}},streamSettings},
            new{protocol="freedom",tag="ignored"}];
        var json=JsonSerializer.Serialize(new[]{new{remarks=node.Name,outbounds,inbounds=new[]{new{listen="0.0.0.0",port=8080}},
            routing=new{rules="not-from-provider"},dns=new{servers=new[]{"example.test"}}}});
        var xray=SubscriptionParser.Parse(json);
        var clean=JsonSerializer.Serialize(xray.Selected.Outbound());
        Check(xray.Selected.Identity==node.Identity && clean.Contains(node.PublicKey) && clean.Contains(node.Flow),"nested Xray VLESS and REALITY password field");
        Check(!clean.Contains("not-from-provider") && !clean.Contains("0.0.0.0") && !clean.Contains("example.test"),"discard all provider listeners, DNS and routes");
        var flat=JsonSerializer.Serialize(new{protocol="vless",settings=new{address=node.Host,port=443,id=node.Uuid},streamSettings});
        Check(SubscriptionParser.Parse(flat).Selected.Uuid==node.Uuid,"new flat Xray VLESS");
        Check(SubscriptionParser.Parse(clean).Selected.PublicKey==node.PublicKey,"sing-box outbound import");
        Throws(()=>SubscriptionParser.Parse(v.Replace("type=tcp","type=quic")),"no silent transport change");
        var g=Grpc();
        var grpc=SubscriptionParser.Parse(g).Selected;
        var wire=JsonSerializer.Serialize(grpc.Outbound());
        Check(grpc.GrpcService=="TestService" && wire.Contains("\"alpn\":[\"h2\"]") &&
            wire.Contains("\"service_name\":\"TestService\""),"gRPC TLS service and ALPN");
        Check(SubscriptionParser.Parse(wire).Selected.GrpcService=="TestService","sing-box gRPC import");
        var xGrpc=JsonSerializer.Serialize(new{protocol="vless",settings=new{address=node.Host,port=443,id=node.Uuid},
            streamSettings=new{network="grpc",security="tls",tlsSettings=new{serverName=node.Sni},grpcSettings=new{serviceName="TestService",multiMode=false}}});
        Check(SubscriptionParser.Parse(xGrpc).Selected.GrpcService=="TestService","Xray gRPC import");
        Check(SubscriptionParser.Parse(g.Replace("mode=gun","mode=multi")).Selected.NeedsRelay,"gRPC multi mode goes through Xray");
        Throws(()=>SubscriptionParser.Parse(g.Replace("TestService","service%0acmd")),"reject unsafe gRPC name");
        Throws(()=>SubscriptionParser.Parse(g.Replace("alpn=h2","alpn=http%2F1.1")),"reject incompatible gRPC ALPN");
        Throws(()=>SubscriptionParser.Parse(g.Replace("encryption=none","encryption=unsupported")),"do not downgrade encryption");
        Throws(()=>SubscriptionParser.Parse(g.Replace("mode=gun","mode=gun&flow=xtls-rprx-vision")),"reject Vision over gRPC");
        Check(SubscriptionParser.Parse(v+"\n"+g).PreserveSelection(parsed).Selected.Identity==node.Identity,"TCP profile survives addition of gRPC");
        var oldLabel=SubscriptionParser.Parse(Tls("Test 1.1/20 TB"));
        var changedLabel=SubscriptionParser.Parse(Tls("Test 1.2/20 TB"));
        Check(changedLabel.PreserveSelection(oldLabel).Selected.Name=="Test 1.2/20 TB","traffic counter can change on update");
        Throws(()=>SubscriptionParser.Parse(Tls("Other 1.2/20 TB")).PreserveSelection(oldLabel),"do not switch regions when counters change");
        Throws(()=>SubscriptionParser.Parse(Tls("Test 1.2/20 TB")+"\n"+Tls("Test 1.3/20 TB")).PreserveSelection(oldLabel),"reject ambiguous traffic labels");
        Throws(()=>SubscriptionParser.Parse(v.Replace("security=reality","security=none")),"REALITY key without REALITY");
        Throws(()=>SubscriptionParser.Parse(v.Replace(node.PublicKey,"=" ).Replace("sid=1234","sid=")),"no REALITY to TLS downgrade on invalid key");
        var open=SubscriptionParser.Parse(tls.Replace("security=tls","security=tls&allowInsecure=true")).Selected;
        Check(open.Insecure && open.Weak && open.Warning!="" && !parsed.Nodes[1].Weak,"a server without certificate checks is marked");
        Throws(()=>SubscriptionParser.Parse("happ://crypt5/example"),"Happ protected link not accepted");
        Throws(()=>SubscriptionParser.Parse("<html>sign in</html>"),"reject provider landing page");
        Throws(()=>SubscriptionParser.Parse(new string('x',SubscriptionParser.MaxBytes+1)),"enforce subscription size limit");
        Throws(()=>SubscriptionParser.Parse(string.Join("\n",Enumerable.Range(0,257).Select(i=>SampleUri("server-"+i)))),"enforce server count limit");
        foreach(var host in new[]{"127.0.0.1","169.254.169.254","[::1]","[::ffff:10.0.0.2]","router.local","10.0.0.1","192.168.0.1","100.64.0.1"})
        {
            Throws(()=>SubscriptionParser.Link("https://"+host+"/sub"),"reject private source "+host);
            Throws(()=>SubscriptionParser.Parse(SampleUri("test",host)),"reject private server "+host);
        }
        Check(SubscriptionParser.IsOpen("http://example.org/sub") && !SubscriptionParser.IsOpen("https://example.org/sub"),"HTTP subscriptions need a confirmation");
        Throws(()=>SubscriptionParser.Link("ftp://example.org"),"web subscriptions only");
        Throws(()=>SubscriptionParser.Link("https://name:pass@example.org"),"no credentials in authority");
        Check(!PublicTarget.Allowed(IPAddress.Parse("fe80::1")) && PublicTarget.Allowed(IPAddress.Parse("2606:4700:4700::1111")),"public IPv6 filtering");
        Check(Subscription.Fastest([null,33,8,27])==2,"lowest available latency");
        Throws(()=>Subscription.Fastest([null,null]),"no implicit unavailable fallback");
        var previous=parsed with {Index=1,Source="https://provider.example.org/subs/token-for-test",Active=true,Refresh=true};
        var reordered=SubscriptionParser.Parse(Tls()+"\n"+SampleUri()).PreserveSelection(previous);
        Check(reordered.Index==0 && reordered.Selected.Uuid!=previous.Selected.Uuid && reordered.Active && reordered.Refresh,"keep selected server through reorder and key rotation");
        Throws(()=>encoded.PreserveSelection(previous),"do not silently switch missing country");
        Check(TunnelGuard.IsHapp("happ-xray","Happ Tunnel",OperationalStatus.Up)
            && !TunnelGuard.IsHapp("happ-xray","Happ Tunnel",OperationalStatus.Down) && !TunnelGuard.IsHapp("Ethernet","Ethernet",OperationalStatus.Up),"detect active Happ adapter");
        var p=Settings.Factory().Profile();
        p.Default=Route.Vpn;p.Node=node;
        var plan=EnginePlan.Create(p);
        Check(plan.Native && plan.Tunnel && plan.Tun.Node==node && plan.Label.Contains("VLESS"),"combine ALT7 and selected server");
        string config=Routing.Build(plan.Tun,0);
        Check(config.Contains("\"type\":\"vless\"") && config.Contains("\"detour\":\"vpn\"") && config.Contains("\"packet_encoding\":\"xudp\""),"VLESS routing, XUDP and DNS detour");
        foreach(string net in new[]{"tcp","udp"})
            Check(BlindRoutes.WayOf(p,new("some.domain.org",BlindRoutes.Outside,BlindRoutes.OtherExe,net))=="vpn "+node.Host && BlindRoutes.WayOf(p,new("","192.168.1.1","",net))=="direct","the common mode leads to the chosen server, the home network stays direct: "+net);
        p.Vpn=VpnConfig.Parse(Config(Key(),Key()));
        Throws(()=>p.Validated(),"WireGuard and VLESS cannot both be active");
        Check(!Engines.Brief(previous.Source+" "+v+" "+node.Uuid).Contains("token-for-test") &&
            !Engines.Brief(v+" "+node.Uuid).Contains(node.Uuid),"diagnostic redaction of URL and UUID");
        var path=Path.Combine(Directory.CreateDirectory(".cache/tests").FullName,Guid.NewGuid().ToString("N"));
        var store=new SubscriptionStore(path);
        try
        {
            store.SavePending(previous.Source);store.Save(previous);
            Check(store.PendingUrl()==previous.Source && store.Load()?.Selected.Uuid==previous.Selected.Uuid,"DPAPI pending link and subscription roundtrip");
            Check(!File.ReadAllText(store.Pending).Contains("token-for-test")&&!File.ReadAllText(store.FileName).Contains(node.Uuid),"no plaintext secrets in subscription files");
            Throws(()=>store.Save(previous with {Index=1000}),"refuse invalid replacement");
            Check(store.Load()!.Selected.Uuid==previous.Selected.Uuid,"previous subscription survives failed replacement");
            string first=SubscriptionStore.DeviceFor(new Uri(previous.Source),path);
            Check(first.Length==64 && first==SubscriptionStore.DeviceFor(new Uri("https://provider.example.org/other"),path)
                && first!=SubscriptionStore.DeviceFor(new Uri("https://other.example.org/sub"),path),"opt-in identifier scoped to the provider origin");
            // The list and the link of the stable version are copied once and never written back.
            File.Move(store.FileName,store.StableFile);File.Move(store.Pending,store.StablePending);
            byte[] list=File.ReadAllBytes(store.StableFile),link=File.ReadAllBytes(store.StablePending);
            store.Adopt();
            Check(store.Load()?.Selected.Uuid==previous.Selected.Uuid && store.PendingUrl()==previous.Source,"beta takes the subscription of the stable version");
            store.Save(previous with {Title="Beta"});store.Adopt();
            Check(store.Load()!.Title=="Beta","a later start keeps the subscription of the beta");
            File.Delete(store.Pending);store.Clear();store.Adopt();
            Check(store.Load()==null && !File.Exists(store.Pending),"a subscription removed in the beta does not come back");
            Check(File.ReadAllBytes(store.StableFile).SequenceEqual(list) && File.ReadAllBytes(store.StablePending).SequenceEqual(link),"beta leaves the stable subscription intact");
            File.Delete(store.FileName);File.Delete(store.StableFile);File.Delete(store.StablePending);store.Adopt();
            Check(store.Load()==null && File.Exists(store.FileName),"a start without a subscription");
        }
        finally
        {
            foreach(string file in new[]{store.Pending,store.FileName,store.StablePending,store.StableFile,Path.Combine(path,"subscription-installation.dpapi")})File.Delete(file);
            if(Directory.Exists(path))Directory.Delete(path);
        }
    }

    sealed class FakeSource(string body,int status=200,string? header=null):HttpMessageHandler
    {
        internal bool PrivateRequest;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel)
        {
            PrivateRequest=request.RequestUri!.Scheme=="https" && !request.Headers.Contains("x-hwid") &&
                !request.Headers.Contains("x-device-model") && request.Headers.UserAgent.ToString().StartsWith("Moonlithe/");
            var response=new HttpResponseMessage((HttpStatusCode)status){Content=new StringContent(body)};
            if(header!=null)response.Headers.Add(header,"true");
            return Task.FromResult(response);
        }
    }
    sealed class SiteResponses(bool secondWorks):HttpMessageHandler
    {
        internal int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel)
        {
            Calls++;
            if(request.RequestUri!.Host=="www.gstatic.com")throw new HttpRequestException("private",new IOException("Unexpected EOF"));
            if(request.RequestUri.Host!="example.com")throw new Exception("unknown test site");
            return Task.FromResult(new HttpResponseMessage(secondWorks?HttpStatusCode.OK:HttpStatusCode.Forbidden));
        }
    }

    static async Task SubscriptionNetwork()
    {
        await PingNetwork();
        await FormatsNetwork();
        var fallback=new SiteResponses(true);
        using(var client=new HttpClient(fallback))
        {
            var passed=await NodeCheck.Through(client,default);
            Check(passed.Success && fallback.Calls==2 && passed.Detail.Contains("Example"),"second HTTPS site handles primary failure");
        }
        using(var client=new HttpClient(new SiteResponses(false)))
        {
            var report=await NodeCheck.Through(client,default);
            Check(!report.Success && report.Detail.Contains("закрыто") && report.Detail.Contains("403")
                && !report.Detail.Contains("private"),"HTTPS failure distinguishes EOF from status without disclosing logs");
        }
        Check(NodeCheck.Describe(new TaskCanceledException()).Contains("ожидания"),"timeout is reported separately");
        const string url="https://example.org/subs/token-for-test";
        var fake=new FakeSource(B64(SampleUri()+"\n"+Tls()+"\n"+Grpc()));
        var sub=await SubscriptionClient.Fetch(url,false,default,fake);
        Check(fake.PrivateRequest && sub.Refresh && !sub.SendDeviceId && sub.Source==url,"no device registration by default");
        foreach(var (status,header,expect) in new (int,string?,string)[]{
            (404,"x-hwid-not-supported",SubscriptionParser.Device),(200,"x-hwid-limit",SubscriptionParser.Limit),
            (403,"x-hwid-max-devices-reached",SubscriptionParser.Limit),(502,null,"HTTP 502"),(301,null,"перенаправляет")})
        {
            try{await SubscriptionClient.Fetch(url,false,default,new FakeSource("token-for-test",status,header));throw new Exception("Invalid response accepted");}
            catch(InvalidDataException e){Check(e.Message.Contains(expect)&&!e.Message.Contains("token-for-test"),"safe response "+(header??status.ToString()));}
        }
        await SubscriptionClient.CheckEngine(sub);
        Check(true,"sing-box validates VLESS TLS, REALITY and gRPC in one batch");
        await Engines.Check(Routing.Build(new Profile{Default=Route.Vpn,Node=sub.Selected},0));
        Check(true,"sing-box validates generated VLESS TUN without enabling it");
        await LocalVless();
    }

    // Only loopback listeners and one test-net address mapped by the server to the local HTTP fixture.
    // The certificate and its private key exist in memory only. Do not install any Windows trust roots.
    static async Task LocalVless()
    {
        using var origin=new TcpListener(IPAddress.Loopback,0);origin.Start();
        int port=((IPEndPoint)origin.LocalEndpoint).Port;
        using var rsa=RSA.Create(2048);
        var csr=new CertificateRequest("CN=test.example.org",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        var san=new SubjectAlternativeNameBuilder();san.AddDnsName("test.example.org");csr.CertificateExtensions.Add(san.Build());
        using var certificate=csr.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddHours(1));
        string cert=certificate.ExportCertificatePem();
        var tls=new {enabled=true,server_name="test.example.org",certificate=cert,key=rsa.ExportPkcs8PrivateKeyPem(),alpn=new[]{"h2","http/1.1"}};
        var testRule=new object[]{new {ip_cidr="192.0.2.90/32",action="route",outbound="local",override_address="127.0.0.1",override_port=port},new{action="reject"}};
        int serverPort=Engines.FreePort();
        var node=SubscriptionParser.Parse(Tls()).Selected;
        string Server(int listen,VpnNode n,object options)=>JsonSerializer.Serialize(new{
            log=new{level="info"},outbounds=new[]{new {type="direct",tag="local"}},
            inbounds=new[]{new{type="vless",tag="server",listen="127.0.0.1",listen_port=listen,users=new[]{new {uuid=n.Uuid,flow=n.Flow}},tls=options}},
            route=new{rules=testRule}
        });
        async Task RoundTrip(int server,VpnNode target,bool testTls)
        {
            int input=Engines.FreePort();
            var config=JsonNode.Parse(Routing.Build(new Profile{Default=Route.Vpn,Node=target},0,input))!;
            var outbound=config["outbounds"]![1]!;
            outbound["server"]="127.0.0.1";outbound["server_port"]=server;
            if(testTls)outbound["tls"]!["certificate"]=cert;
            using var client=await Engines.StartCore(config.ToJsonString());
            Check(await Echo(input,"192.0.2.90",port,origin),"VLESS "+target.Transport+" "+target.Security+" encrypted client/server roundtrip");
        }
        using var local=await Engines.StartCore(Server(serverPort,node,tls));
        await RoundTrip(serverPort,node,true);

        // Two independent TLS gateways forward to different fixtures. Switch
        // the pinned target and confirm which fixture receives each request.
        using(var otherOrigin=new TcpListener(IPAddress.Loopback,0))
        {
            otherOrigin.Start();
            int otherPort=((IPEndPoint)otherOrigin.LocalEndpoint).Port;
            int secondPort=Engines.FreePort();
            var other=SubscriptionParser.Parse(Tls("Second test location")).Selected;
            var config=JsonNode.Parse(Server(secondPort,other,tls))!;
            config["route"]!["rules"]![0]!["override_port"]=otherPort;
            using var secondServer=await Engines.StartCore(config.ToJsonString());
            int input=Engines.FreePort();
            var switches=new Switchboard();
            var profile=new Profile{Node=node,Rules=[Rule.Create("fixture","192.0.2.90",Route.Vpn)]};
            profile.Pins[Profile.NodeKey(other)]=other;
            string ClientConfig()
            {
                var json=JsonNode.Parse(Routing.Build(profile,0,input,switches))!;
                foreach(var outbound in json["outbounds"]!.AsArray().Where(o=>o!["type"]!.GetValue<string>()=="vless"))
                {
                    outbound!["server"]="127.0.0.1";
                    outbound["server_port"]=outbound["tag"]!.GetValue<string>()=="v"+Profile.NodeKey(other)?secondPort:serverPort;
                    outbound["tls"]!["certificate"]=cert;
                }
                return json.ToJsonString();
            }
            string a=ClientConfig();
            using var chooser=await Engines.StartCore(a);
            Check(await Echo(input,"192.0.2.90",port,origin),"automatic VLESS route reaches first fixture");
            profile.Rules.Single().ServerId=Profile.NodeKey(other);
            string b=ClientConfig();
            await switches.Apply(a,b);
            Check(await Echo(input,"192.0.2.90",port,otherOrigin),"pinned route reaches second fixture");
            await switches.Apply(b,a);
            Check(await Echo(input,"192.0.2.90",port,origin),"same core routes back to first fixture");
        }

        int grpcPort=Engines.FreePort();
        var grpc=SubscriptionParser.Parse(Grpc()).Selected;
        var grpcConfig=JsonNode.Parse(Server(grpcPort,grpc,tls))!;
        grpcConfig["inbounds"]![0]!["transport"]=new JsonObject{["type"]="grpc",["service_name"]="TestService"};
        using(var grpcServer=await Engines.StartCore(grpcConfig.ToJsonString()))
            await RoundTrip(grpcPort,grpc,true);

        // The same local TLS endpoint handles the REALITY server's handshake.
        using var locked=Engines.LockAndCheck(Engines.Core);
        using var proc=Process.Start(new ProcessStartInfo(locked.Name,"generate reality-keypair")
            {CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true})!;
        var keys=Regex.Matches(await proc.StandardOutput.ReadToEndAsync(),@"[a-zA-Z0-9_-]{43}");
        await proc.WaitForExitAsync();
        if(proc.ExitCode!=0 || keys.Count!=2)throw new Exception("No test REALITY keypair");
        var test=SubscriptionParser.Parse(SampleUri(key:keys[1].Value)).Selected;
        var reality=new {enabled=true,server_name=test.Sni,reality=new {enabled=true,private_key=keys[0].Value,
            short_id=new[]{test.ShortId},handshake=new {server="127.0.0.1",server_port=serverPort}}};
        int realPort=Engines.FreePort();
        using var realServer=await Engines.StartCore(Server(realPort,test,reality));
        await RoundTrip(realPort,test,false);
    }
}
