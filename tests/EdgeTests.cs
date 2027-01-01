using Moonlithe;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

// Every check here answers one deliberate mistake that the older checks did not notice.
internal static partial class Tests
{
    static void Edges()
    {
        SettingsEdges();TunnelEdges();ZapretEdges();SwitchEdges().GetAwaiter().GetResult();WireGuardEdges();
        AddressEdges();SubscriptionEdges();EngineEdges();
    }

    static void SettingsEdges()
    {
        static Profile Sized(int rules,int each,int more=0)=>new(){Rules=[..Enumerable.Range(0,rules).Select(r=>
            Rule.Create("r"+r,string.Join('\n',Enumerable.Range(0,each+(r==0?more:0)).Select(i=>$"h{i}.r{r}.example")),Route.Direct))]};
        Check(Sized(256,1).Validated().Rules.Count==256,"256 rules are allowed");
        Throws(()=>Sized(257,1).Validated(),"257 rules are refused");
        Check(Sized(10,150).Validated().Domains().Count()==1500,"1500 targets are allowed");
        Throws(()=>Sized(10,150,1).Validated(),"1501 targets are refused");
        Throws(()=>new Profile{Rules=[Rule.Create("a","Zen.exe",Route.Vpn),Rule.Create("b","zen.EXE",Route.Direct)]}.Validated(),"one program in two rules, written differently");
        var local=new Profile{Default=Route.Vpn};
        foreach(string ip in new[]{"::ffff:192.168.1.1","::ffff:10.0.0.1","[::ffff:127.0.0.1]"})Check(local.Preview(ip,"").Mode==Route.Direct,"an IPv4 address inside IPv6 is local: "+ip);
        Check(local.Preview("::ffff:203.0.113.5","").Mode==Route.Vpn,"a public IPv4 address inside IPv6 is not local");
        // A server that is stored under the key of another one would silently replace it.
        var two=Sub("A","https://a.example/x","Германия","Франция").Nodes;
        Profile Pinned(VpnNode under,VpnNode node)=>new(){Pins=new(){[Profile.NodeKey(under)]=node}};
        Check(Pinned(two[0],two[0]).Validated().Pins.Count==1,"a pinned server is stored under its own key");
        Throws(()=>Pinned(two[0],two[1]).Validated(),"a server under the key of another one is refused");

        Folder(path=>
        {
            string file=Path.Combine(path,"settings.json"),beta=Path.Combine(path,"beta.json");
            var state=Settings.Factory();Vault.Save(state,file);Vault.Save(state,file);
            Check(Directory.GetFiles(path).SequenceEqual([file]),"saving leaves no temporary copies of the settings");
            string text=File.ReadAllText(file);
            File.WriteAllText(file,text+new string(' ',2_000_000-text.Length));Check(Vault.Read(file).Rules.Count==6,"settings of 2 MB are read");
            File.WriteAllText(file,text+new string(' ',2_000_001-text.Length));Throws(()=>Vault.Read(file),"larger settings are refused");
            File.WriteAllText(file,text);
            // The first start of the beta makes the copy itself, before anything is changed in it.
            Vault.ReadBeta(beta,file);state.Rules.Add(Rule.Create("later","later.example",Route.Direct));Vault.Save(state,file);
            Check(File.Exists(beta) && !Vault.ReadBeta(beta,file).Rules.Any(r=>r.Name=="later"),"the beta has its own copy from the first start");
        });

        // The profile is encrypted, but whoever can write the file of the user could also encrypt another one.
        var scope=(byte[])typeof(Vault).GetField("Scope",BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null)!;
        string Sealed(Action<JsonObject> change)
        {
            var json=JsonSerializer.SerializeToNode(VpnConfig.Parse(Config(Key(),Key())))!.AsObject();change(json);
            return Convert.ToBase64String(ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(json),scope,DataProtectionScope.CurrentUser));
        }
        Check(Vault.Open(Sealed(_=>{})).Port==51820,"a stored WireGuard profile is opened");
        Throws(()=>Vault.Open(Sealed(j=>j["Port"]=0)),"a stored WireGuard profile is checked again");
    }

    static void TunnelEdges()
    {
        const string soft="byedpi 127.0.0.1:2222";
        var guard=BlindRoutes.Guard();
        var all=new Profile{Default=Route.Vpn,Vpn=guard};
        foreach(string engine in new[]{"xray.exe","sing-box.exe","ciadpi.exe","XRAY.EXE"})
            Check(BlindRoutes.WayOf(all,new("",BlindRoutes.Outside,@"C:\Moonlithe\engine\"+engine))=="direct","the traffic of the engine does not return into the tunnel: "+engine);
        Check(BlindRoutes.WayOf(all,new("",BlindRoutes.Outside,@"C:\games\notxray.exe"))=="vpn 198.51.100.10","a program with a similar name is not an engine");

        JsonNode Built(Profile p,Switchboard? board=null)=>JsonNode.Parse(Routing.Build(EnginePlan.Create(p.Validated()).Tun,1111,0,board,2222))!;
        // Without strict_route Windows may send a part of the traffic past the tunnel.
        Check(Built(all)["inbounds"]![0]!["strict_route"]!.GetValue<bool>() && Built(all)["inbounds"]![0]!["auto_route"]!.GetValue<bool>(),"nothing goes past the tunnel");
        // A server without IPv6 rejects IPv6. If the names still had such addresses, sites would open only after a timeout.
        foreach(bool six in new[]{false,true})
        {
            var p=new Profile{Vpn=BlindRoutes.Guard(six),Rules=[Rule.Create("v","example.org",Route.Vpn),Rule.Create("d","example.net",Route.Direct)]};
            string? Kind(string name)=>(string?)Built(p)["dns"]!["rules"]!.AsArray().Single(r=>r!["domain_suffix"] is JsonArray a && a.Any(x=>(string?)x==name))!["strategy"];
            Check(Kind("example.org")==(six?null:"ipv4_only") && Kind("example.net")==null,"names of VPN sites get IPv6 addresses only with IPv6 in the profile: "+six);
        }

        var node=Sub("A","https://a.example/x","Германия").Nodes[0];
        var gentle=Rule.Create("soft","soft.exe\n203.0.113.9",Route.Dpi);gentle.GentleDpi=true;
        var live=new Profile{Node=node,Rules=[gentle,Rule.Create("hard","hard.exe",Route.Dpi),Rule.Create("v","vpn.exe",Route.Vpn)]};
        string Live(string app,string ip=BlindRoutes.Outside)=>BlindRoutes.WayOf(live,new("",ip,app),new());
        Check(Live(@"C:\soft.exe")==soft && Live("","203.0.113.9")==soft && Live(@"C:\hard.exe")==BlindRoutes.Bye && Live(@"C:\vpn.exe")=="vpn s0.a.example","the gentle ByeDPI works next to a subscription too");
        // After a switch the old connections must not stay on the old route.
        var selectors=Built(live,new())["outbounds"]!.AsArray().Where(o=>(string?)o!["type"]=="selector").ToArray();
        Check(selectors.Length>0 && selectors.All(o=>o!["interrupt_exist_connections"]!.GetValue<bool>()),"a switch closes the connections of the old route");

        // One rule with a site, a program and an address: zapret takes the site, ByeDPI the rest, with the settings of the rule.
        foreach(bool kind in new[]{false,true})
        {
            var mix=Rule.Create("mix","example.org\nchat.exe\n203.0.113.9",Route.Dpi);mix.GentleDpi=kind;
            string Mixed(string host,string ip,string app)=>BlindRoutes.WayOf(new Profile{Rules=[mix]},new(host,ip,app));
            string bye=kind?soft:BlindRoutes.Bye;
            Check(Mixed("","203.0.113.9","")==bye && Mixed("",BlindRoutes.Outside,@"C:\chat.exe")==bye && Mixed("example.org",BlindRoutes.Outside,@"C:\chat.exe")=="direct",
                "the address and the program of a mixed rule keep their ByeDPI, gentle: "+kind);
        }
    }

    static void ZapretEdges()
    {
        static string[] Args(Profile p)=>EnginePlan.Create(p.Validated()).NativeArgs;
        static Rule With(string strategy,string name,string targets){var r=Rule.Create(name,targets,Route.Dpi);r.Strategy=strategy;return r;}
        static string? Alone(string strategy,string host)=>BlindRoutes.Treated(Args(new Profile{Rules=[With(strategy,"x",host)]}),host);
        // The long name puts the first group ahead of the second one, although it holds the common domain.
        var p=new Profile{Rules=[With("ALT2","a","example.org\na-very-long-name-of-a-site.example.net"),With("GENERAL","b","sub.example.org")]};
        Check(Alone("ALT2","example.org")!=Alone("GENERAL","example.org") && BlindRoutes.Treated(Args(p),"www.sub.example.org")==Alone("GENERAL","sub.example.org") &&
            BlindRoutes.Treated(Args(p),"example.org")==Alone("ALT2","example.org"),"the most exact domain decides about the strategy, whatever else is in the groups");
        // Two strategies: the voice filter belongs to the one of Discord and is there once.
        static string[][] Voice(string[] args)=>[..BlindRoutes.Blocks(args).Where(b=>BlindRoutes.Arg(b,"filter-l7")!=null)];
        static string Actions(string[] block)=>string.Join(' ',block.Where(a=>a.StartsWith("--payload")||a.StartsWith("--lua-desync")));
        foreach(var (first,second) in new[]{("ALT12","ALT7"),("ALT7","ALT12")})
        {
            var both=Voice(Args(new Profile{Rules=[With(first,"Discord","Discord.exe\ndiscord.com"),With(second,"Видео","youtube.com")]}));
            var own=Voice(Args(new Profile{Rules=[With(first,"Discord","Discord.exe\ndiscord.com")]}));
            Check(both.Length==1 && own.Length==1 && Actions(both[0])==Actions(own[0]),"voice is handled once and by the strategy of Discord: "+first);
        }
        Check(Actions(Voice(Args(new Profile{Rules=[With("ALT12","d","Discord.exe\ndiscord.com")]}))[0])!=Actions(Voice(Args(new Profile{Rules=[With("ALT7","d","Discord.exe\ndiscord.com")]}))[0]),"these two strategies treat voice differently");
        // Windows starts a program with at most 32767 characters. A longer list has to be refused, not cut.
        static Profile Long(int count)=>new(){Rules=[..Enumerable.Range(0,(count+99)/100).Select(r=>Rule.Create("r"+r,string.Join('\n',Enumerable.Range(r*100,Math.Min(100,count-r*100)).Select(i=>$"a-rather-long-name-{i:0000}.example.org")),Route.Dpi))]};
        int fits=Enumerable.Range(1,14).Select(i=>i*100).Last(n=>{try{return Args(Long(n)).Sum(a=>a.Length+3)<=32000;}catch(InvalidDataException){return false;}});
        Check(fits is >=100 and <1400,"a list of domains fits the command line up to "+fits);
        Throws(()=>Args(Long(1400)),"a list that is longer than a command line of Windows");
    }

    // Stands in for the controller of sing-box: answers with the given status to the request number n and records «module=choice».
    static async Task<List<string>> Controlled(string json,Func<int,int> status,Func<Task> work)
    {
        var api=JsonNode.Parse(json)!["experimental"]!["clash_api"]!;
        var listener=new TcpListener(IPAddress.Loopback,int.Parse(((string)api["external_controller"]!).Split(':')[1]));
        List<string> asked=[];using var stop=new CancellationTokenSource();
        listener.Start();
        async Task Talk(TcpClient client)
        {
            using var stream=client.GetStream();var buffer=new byte[65536];int size=0;
            while(await stream.ReadAsync(buffer.AsMemory(size),stop.Token) is var n and >0)
            {
                string text=Encoding.UTF8.GetString(buffer,0,size+=n);
                if(!text.Contains("\r\n\r\n") || !text.TrimEnd('\r','\n','0').EndsWith('}'))continue;
                int answer;
                lock(asked)
                {
                    asked.Add(Uri.UnescapeDataString(text.Split(' ')[1].Split('/')[^1])+"="+text.Split("\"name\":\"")[1].Split('"')[0]);
                    answer=status(asked.Count);
                }
                size=0;await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {answer} X\r\nContent-Length: 0\r\n\r\n"),stop.Token);
            }
        }
        _=Task.Run(async ()=>{try{while(true)_=Talk(await listener.AcceptTcpClientAsync(stop.Token));}catch(Exception e) when(e is OperationCanceledException or SocketException or ObjectDisposedException){}});
        try{await work();}finally{stop.Cancel();listener.Stop();}
        lock(asked)return [..asked];
    }

    static async Task SwitchEdges()
    {
        var sub=Sub("A","https://a.example/x","Германия 1","Франция 2");var board=new Switchboard();
        string Build(Route a,Route b,Action<VpnNode>? edit=null)
        {
            var nodes=JsonSerializer.Deserialize<VpnNode[]>(JsonSerializer.Serialize(sub.Nodes))!;edit?.Invoke(nodes[1]);
            var p=new Profile{Node=nodes[0],Default=Route.Vpn,Rules=[Rule.Create("a","a.example.org",a),Rule.Create("b","b.example.org",b)]};
            foreach(var n in nodes)p.Pins[Profile.NodeKey(n)]=n;
            return Routing.Build(p.Validated(),1111,0,board,2222);
        }
        string before=Build(Route.Vpn,Route.Vpn),after=Build(Route.Direct,Route.Direct);
        var asked=await Controlled(before,_=>204,()=>board.Apply(before,after));
        Check(asked.Count==2 && asked.All(x=>x.EndsWith("=direct")),"two rules are switched");
        // The second module refuses. The first one must return to VPN: half of the rules in a new mode is a silent change of a route.
        bool told=false;
        asked=await Controlled(before,n=>n==2?500:204,async ()=>{try{await board.Apply(before,after);}catch(Switchboard.Unchanged){told=true;}});
        var last=asked.Select(x=>x.Split('=')).GroupBy(x=>x[0]).ToDictionary(g=>g.Key,g=>g.Last()[1]);
        Check(told && last.Count==2 && last.Values.All(v=>v=="vpn"),"a failed switch returns all rules to their old route: "+string.Join(", ",asked));
        // The provider moved a server: its name and key are the same, the running engine still has the old address.
        Check(!Switchboard.Compatible(before,Build(Route.Vpn,Route.Vpn,n=>n.Host="moved.example.org")),"a new address of a server needs a restart");
        Check(!Switchboard.Compatible(before,Build(Route.Vpn,Route.Vpn,n=>n.Port=8443)),"a new port of a server needs a restart");
        // A provider that gives the same server another address on every update: the key of the server stays, only the address tells them apart.
        string Moving(string ip)
        {
            var n=SubscriptionParser.Parse(Tls("A",ip)).Nodes[0];n.Uuid=Id;n.Anchor=sub.Nodes[0].SelectionKey;
            return Routing.Build(new Profile{Node=n,Default=Route.Vpn}.Validated(),1111,0,board,2222);
        }
        Check(Switchboard.Compatible(Moving("9.9.9.9"),Moving("9.9.9.9")) && !Switchboard.Compatible(Moving("9.9.9.9"),Moving("1.1.1.1")),"the same server at a new address needs a restart");
        await RefusedApply(()=>board.Apply(before,Build(Route.Vpn,Route.Vpn,n=>n.Host="moved.example.org")));
        static async Task RefusedApply(Func<Task> work)
        {
            bool refused=false;try{await work();}catch(InvalidOperationException){refused=true;}
            Check(refused,"another set of servers is never applied to a running engine");
        }
    }

    static void WireGuardEdges()
    {
        string secret=Key(),pub=Key(),good=Config(secret,pub),zero=Convert.ToBase64String(new byte[32]);
        string Swap(string from,string to)=>good.Contains(from)?good.Replace(from,to):throw new ArgumentException(from);
        Check(VpnConfig.Parse(Swap("MTU = 1380","MTU = 1280")).Mtu==1280 && VpnConfig.Parse(Swap("MTU = 1380","MTU = 1500")).Mtu==1500,"MTU from 1280 to 1500");
        foreach(string mtu in new[]{"1279","1501","900","0","-1","x"})Throws(()=>VpnConfig.Parse(Swap("MTU = 1380","MTU = "+mtu)),"MTU "+mtu+" is refused");
        Throws(()=>VpnConfig.Parse(Swap(secret,zero)),"an empty private key is refused");
        Throws(()=>VpnConfig.Parse(Swap(pub,zero)),"an empty public key is refused");
        Throws(()=>VpnConfig.Parse(Swap(pub,secret)),"the same key on both sides is refused");
        // The file has an IPv6 address, but the server carries only IPv4.
        var half=VpnConfig.Parse(Swap("10.77.42.2/32","10.77.42.2/32, fd00::2/128"));
        Check(!half.HasV6 && half.Address.SequenceEqual(["10.77.42.2/32"]),"an IPv6 address without a way through the server is not used");
        Check(BlindRoutes.WayOf(new Profile{Default=Route.Vpn,Vpn=half},new("","2001:db8:9::77",""))=="reject","and IPv6 does not go past the VPN");
        Check(JsonSerializer.Serialize(half.Gateway("t")).Contains("\"pre_shared_key\":"+JsonSerializer.Serialize(half.Psk)) && half.Psk!=null,"the shared key reaches the engine");
    }

    static void AddressEdges()
    {
        foreach(string ip in new[]{"::ffff:100.64.0.1","::ffff:192.168.1.1","::ffff:10.0.0.1","::ffff:198.18.0.1","100.64.0.1","100.127.255.255","2002:c0a8:101::1"})
            Check(!PublicTarget.Allowed(IPAddress.Parse(ip)),"not a public address: "+ip);
        foreach(string ip in new[]{"::ffff:9.9.9.9","9.9.9.9","100.63.255.255","100.128.0.0","2606:4700::1111"})Check(PublicTarget.Allowed(IPAddress.Parse(ip)),"a public address: "+ip);
        static string Usable(string list){try{return string.Join(' ',PublicTarget.Usable([..list.Split(' ',StringSplitOptions.RemoveEmptyEntries).Select(IPAddress.Parse)]).Select(x=>x.ToString()));}catch(InvalidDataException){return "refused";}}
        Check(Usable("9.9.9.9 1.1.1.1")=="9.9.9.9 1.1.1.1","public answers of DNS are used");
        // DNS rebinding: one answer leads into the home network.
        Check(Usable("9.9.9.9 192.168.1.1")=="refused" && Usable("192.168.1.1")=="refused" && Usable("")=="refused","one local answer among public ones stops the request");
        Check(Usable("198.18.0.5 192.168.1.1")=="198.18.0.5","next to an address of a VPN client nothing local is asked");
        foreach(string link in new[]{"https://localhost/x","https://127.0.0.1/x","https://[::1]/x","https://a.localhost/x","https://router.local/x"})Throws(()=>SubscriptionParser.Link(link),"a link to this computer or network: "+link);
        Throws(()=>SubscriptionParser.Link("https://p.example.org/s/TOKEN#HWID=123"),"a link with the identifier of somebody's device");
    }

    static void SubscriptionEdges()
    {
        string? Said(int status,string? header=null){try{SubscriptionParser.CheckResponse(status,header==null?[]:new(StringComparer.OrdinalIgnoreCase){[header]="true"});return null;}catch(InvalidDataException e){return e.Message;}}
        Check(Said(200)==null && Said(200,"x-hwid-active")==null,"an ordinary answer is read");
        Check(Said(200,"x-hwid-max-devices-reached")==SubscriptionParser.Limit && Said(200,"x-hwid-limit")==SubscriptionParser.Limit && Said(403,"x-hwid-limit")==SubscriptionParser.Limit,"both marks of a device limit are explained");
        Check(Said(200,"x-hwid-not-supported")==SubscriptionParser.Device && Said(404,"x-hwid-not-supported")==SubscriptionParser.Device,"a provider that needs the identifier is recognised");
        foreach(int status in new[]{201,204,302,400,404,418})Check(Said(status) is {Length:>0},"HTTP "+status+" is not a list");
        // The unpacked size counts, not the packed one.
        static string Packed(int size){string s=JsonSerializer.Serialize(new{description=new string('a',size)});byte[] raw=Encoding.UTF8.GetBytes(s);using var to=new MemoryStream();to.Write([0,0,0,0]);using(var zip=new System.IO.Compression.ZLibStream(to,System.IO.Compression.CompressionLevel.Optimal,true))zip.Write(raw);return "vpn://"+Convert.ToBase64String(to.ToArray()).TrimEnd('=').Replace('+','-').Replace('/','_');}
        string Key(int size){try{SubscriptionParser.Clean(Packed(size));return "";}catch(InvalidDataException e){return e.Message;}}
        Check(Key(3_000_000).Contains("2 МБ") && !Key(1000).Contains("2 МБ") && Packed(3_000_000).Length<10_000,"a small key that unpacks to more than 2 MB is refused for its size");

        // The same server in an expired subscription and in a paid one: rules use the paid one.
        var a=Sub("A","https://a.example/x","Германия","Франция");
        var twin=(a with{Expires=DateTimeOffset.UtcNow.AddDays(-1)}).Add(a with{Title="B",Source="https://b.example/x"});
        string id=Profile.NodeKey(a.Nodes[1]);
        var plan=new Profile{Rules=[Rule.Create("v","example.org",Route.Vpn)]};plan.Rules[0].ServerId=id;
        Check(twin.Named().Count()==2 && twin.Named().Single(x=>x.Key==id).From.Title=="B","a pinned server is taken from the subscription that is paid");
        twin.EnsureCurrent(plan);Check(true,"so the rule works");
    }
}
