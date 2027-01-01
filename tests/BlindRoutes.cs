using Moonlithe;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static partial class Tests
{
    // Written from README only, without reading the program. The generated sing-box and winws2 settings are evaluated here,
    // the way these programs do it, so a check speaks about what happens to a connection and not about how the settings look.
    static class BlindRoutes
    {
        internal static void Run()
        {
            PriorityOf().GetAwaiter().GetResult();TargetNames();ModeChecks();StrategyChecks();PinnedServers();VoiceFilter();OriginalProfile();
            SettingsChecks();ControllerChecks().GetAwaiter().GetResult();MessageChecks();CatalogChecks();WireGuardFile();
        }

        internal static string Goes(Profile p,string ip)=>WayOf(p,new("",ip,""));

        // One connection. Host is what the program asked for, "" when only the address is known.
        internal sealed record Flow(string Host,string Ip,string App,string Net="tcp",int Port=443){internal readonly IPAddress Address=IPAddress.Parse(Ip);}
        // Reads a sing-box configuration: the first rule that matches decides. Anything unknown to it is an error, never a silent pass.
        internal sealed class TunnelCore
        {
            static readonly Dictionary<(string,string),bool> known=[];
            readonly Dictionary<string,JsonElement> outs=[],dnsServers=[];
            readonly (Func<Flow,bool> Fits,string Action,string To)[] routes,names;readonly string last,lastName;
            internal readonly Dictionary<string,string> Chosen=[];
            internal TunnelCore(string json)
            {
                var root=JsonDocument.Parse(json).RootElement;JsonElement dns=root.GetProperty("dns"),route=root.GetProperty("route");last=Text(route,"final");lastName=Text(dns,"final");
                foreach(var part in new[]{"outbounds","endpoints"})if(root.TryGetProperty(part,out var list))foreach(var o in list.EnumerateArray()){outs.Add(Text(o,"tag"),o);
                    if(Text(o,"type")=="selector")Chosen[Text(o,"tag")]=Text(o,"default");}
                foreach(var s in dns.GetProperty("servers").EnumerateArray())dnsServers.Add(Text(s,"tag"),s);
                static (Func<Flow,bool>,string,string)[] Read(JsonElement part,string to)=>[..part.GetProperty("rules").EnumerateArray().Select(r=>(Matcher(r),Text(r,"action"),r.TryGetProperty(to,out var t)?t.GetString()!:""))];
                routes=Read(route,"outbound");names=Read(dns,"server");
            }
            static string Text(JsonElement e,string name)=>e.GetProperty(name).GetString()!;
            static JsonElement[] Many(JsonElement e)=>e.ValueKind==JsonValueKind.Array?[..e.EnumerateArray()]:[e];
            static bool Like(string pattern,string text)=>known.TryGetValue((pattern,text),out var yes)?yes:known[(pattern,text)]=Regex.IsMatch(text,pattern,RegexOptions.CultureInvariant);
            static readonly IPNetwork[] home=[..new[]{"10.0.0.0/8","172.16.0.0/12","192.168.0.0/16","127.0.0.0/8","169.254.0.0/16","224.0.0.0/4","fc00::/7","fe80::/10","ff00::/8","::1/128"}.Select(IPNetwork.Parse)];
            static Func<Flow,bool> Matcher(JsonElement rule)
            {
                // Ways to name the destination are alternatives, all other kinds of conditions must hold together.
                List<Func<Flow,bool>> target=[],all=[];
                foreach(var p in rule.EnumerateObject())
                {
                    var values=Many(p.Value);var words=values.Where(v=>v.ValueKind==JsonValueKind.String).Select(v=>v.GetString()!).ToArray();
                    var numbers=values.Where(v=>v.ValueKind==JsonValueKind.Number).Select(v=>v.GetInt32()).ToArray();
                    switch(p.Name)
                    {
                        case "action" or "outbound" or "server" or "strategy" or "sniffer" or "timeout" or "method":break;
                        case "domain":target.Add(f=>words.Contains(f.Host));break;
                        case "domain_suffix":target.Add(f=>words.Any(w=>f.Host==w||f.Host.EndsWith("."+w,StringComparison.Ordinal)));break;
                        case "domain_regex":target.Add(f=>f.Host!=""&&words.Any(w=>Like(w,f.Host)));break;
                        case "ip_cidr":var nets=words.Select(w=>IPNetwork.Parse(w.Contains('/')?w:w+(w.Contains(':')?"/128":"/32"))).ToArray();
                        target.Add(f=>nets.Any(n=>n.Contains(f.Address)));break;
                        case "ip_is_private":target.Add(f=>home.Any(n=>n.Contains(f.Address)));break;
                        case "ip_version":all.Add(f=>numbers[0]==(f.Ip.Contains(':')?6:4));break;
                        case "network":all.Add(f=>words.Contains(f.Net));break;
                        case "port":all.Add(f=>numbers.Contains(f.Port));break;
                        case "process_path_regex":all.Add(f=>f.App!=""&&words.Any(w=>Like(w,f.App)));break;
                        case "process_name":all.Add(f=>f.App!=""&&words.Contains(Path.GetFileName(f.App)));break;
                        default:throw new NotSupportedException("Unknown condition "+p.Name);
                    }
                }
                return f=>(target.Count==0||target.Any(t=>t(f)))&&all.All(t=>t(f));
            }
            string Leave(string tag,string net)
            {
                var o=outs[tag];string type=Text(o,"type");if(type=="selector")return Leave(Chosen[tag],net);
                if(o.TryGetProperty("network",out var only)&&!Many(only).Any(n=>n.GetString()==net))return "reject"; // e.g. QUIC into a proxy that only takes TCP
                return type switch{"direct"=>"direct","socks"=>$"byedpi {Text(o,"server")}:{o.GetProperty("server_port")}","wireguard"=>"vpn "+Text(o.GetProperty("peers")[0],"address"),_=>"vpn "+Text(o,"server")};
            }
            internal string Route(Flow f)
            {
                foreach(var (fits,action,to) in routes)if(action!="sniff"&&fits(f))return action=="route"?Leave(to,f.Net):action;
                return Leave(last,f.Net);
            }
            // Who resolves a name: the computer, Cloudflare directly, a VPN server, or nobody.
            internal string Dns(string host)
            {
                var (_,action,to)=names.FirstOrDefault(n=>n.Fits(new(host,"203.0.113.200","")),(null!,"route",lastName));if(action!="route")return action;var s=dnsServers[to];
                if(Text(s,"type")=="local")return "local";
                string way=s.TryGetProperty("detour",out var d)?Leave(d.GetString()!,"tcp"):"direct",place=Text(s,"type")+" "+Text(s,"server");
                return way!="direct"?way:place=="https 1.1.1.1"?"cloudflare":place;
            }
        }
        internal static bool HasPort(string list,int port)=>list.Split(',').Select(x=>x.Split('-')).Any(x=>port>=int.Parse(x[0])&&port<=int.Parse(x[^1]));
        internal static string? Arg(IEnumerable<string> args,string name)=>args.FirstOrDefault(a=>a.StartsWith("--"+name+"=",StringComparison.Ordinal))?[(name.Length+3)..];
        internal static List<string[]> Blocks(string[] args){List<string[]> all=[];List<string> now=[];foreach(var a in args)if(a=="--new"){all.Add([..now]);now=[];}else now.Add(a);all.Add([..now]);return all;}
        // What zapret does to a site: the actions of the first winws2 profile for it, or null when its traffic is left alone.
        internal static string? Treated(string[] args,string host,string net="tcp",int port=443)
        {
            bool In(string? list)=>list is not null&&list.Split(',').Any(d=>host.EndsWith(d,StringComparison.Ordinal)&&(host.Length==d.Length||host[^(d.Length+1)]=='.'));
            if(args.Length==0||!HasPort(Arg(args,$"wf-{net}-out")??"0",port))return null;
            var p=Blocks(args).FirstOrDefault(p=>Arg(p,"filter-"+net) is {} ports&&HasPort(ports,port)&&Arg(p,"filter-l7") is null&&(Arg(p,"hostlist-domains") is not {} list||In(list))&&!In(Arg(p,"hostlist-exclude-domains")));
            if(p is null)return null;
            // Named pieces of data are compared by value, a plan may give them other names.
            string text=string.Join(' ',p.Where(a=>new[]{"--payload","--lua-desync","--in-range","--out-range"}.Any(a.StartsWith)));
            foreach(var blob in args.Where(a=>a.StartsWith("--blob=")).Select(a=>a[7..].Split(':',2)))text=Regex.Replace(text,$@"(?<=[=:]){blob[0]}(?=:|$| )",blob[1]);return text;
        }
        internal static VpnConfig Guard(bool six=false)=>VpnConfig.Parse(six?Config(Key(),Key()).Replace("10.77.42.2/32","10.77.42.2/32, fd00::2/128").Replace("0.0.0.0/0","0.0.0.0/0, ::/0"):Config(Key(),Key()));
        internal static Profile Rules(params Rule[] rules)=>new(){Rules=[..rules]};
        // What a click on "Включить" would run. Without a tunnel every connection stays the ordinary one.
        internal static (EnginePlan Plan,TunnelCore? Core) Planned(Profile p,Switchboard? board=null)
        {
            var plan=EnginePlan.Create(p.Validated());return (plan,plan.Tunnel?new(Routing.Build(plan.Tun,1111,0,board,2222)):null);
        }
        internal static string WayOf(Profile p,Flow f,Switchboard? board=null)=>Planned(p,board).Core?.Route(f) is {} way?way:"direct";
        internal const string Outside="203.0.113.77",Outside6="2001:db8:9::77",ZenExe=@"C:\Program Files\Zen\ZEN.EXE",OtherExe=@"D:\Tools\other.exe",Bye="byedpi 127.0.0.1:1111";

        static async Task PriorityOf()
        {
            const string blog="xn--e1afmkfd.xn--p1ai",v6=Outside6,zen=ZenExe;static Flow To(string host,string app="",string ip=Outside)=>new(host,ip,app);
            // Rules 0-2 are nested sites, 3 is programs with a site of their own, 4 is addresses, 5 is the common mode. Every list holds what belongs to its rule, look-alikes of the others included.
            Flow[][] lists=[[To("example.org"),To("www.example.org",zen),To("example.org",zen,v6),To(blog),To("www."+blog,zen),To("xa.example.org",zen)],
                [To("a.example.org",zen),To("ab.a.example.org")],[To("b.a.example.org",zen),To("z.y.b.a.example.org","",v6),To("b.a.example.org",zen,"203.0.113.5")],
                [To("mixed.example.net"),To("cdn.mixed.example.net",OtherExe),To("example.net",zen),To("notexample.org",zen),To("",zen),To("",@"d:\zen.exe",v6),To("",@"E:\a\Chat App (x86).exe"),To("",zen,"203.0.113.6")],
                [To("","","203.0.113.5"),To("",zen,"203.0.113.5"),To("",zen,"2001:db8::5"),To("notexample.org",zen,"203.0.113.5")],
                [To(""),To("example.net"),To("notexample.org"),To("example.org.evil.net"),To("xb.example.net",OtherExe,v6),To("",@"C:\x\notzen.exe"),To("",@"C:\zen.exe\other.exe"),
                    To("",@"C:\x\zen.exe.exe"),To("",@"C:\x\zen_exe.exe"),To("","","203.0.113.4"),To("","","2001:db8::6")]];
            (Flow Flow,int Rule)[] cases=[..lists.SelectMany((list,rule)=>list.Select(f=>(f,rule))),(To("a.example.org",zen,"192.168.1.9"),-1),(To("",zen,"192.168.1.9"),-1)];
            // The borders of the local network, inside a program that has its own rule.
            (Flow Flow,int Rule)[] edges=[..cases,..new[]{"10.0.0.0","10.255.255.255","172.16.0.0","172.31.255.255","192.168.0.0","192.168.255.255","127.0.0.1","169.254.0.1","224.0.0.251",
                "239.255.255.250","255.255.255.255","::1","fe80::1","fd00::1","ff02::fb"}.Select(ip=>(To("",zen,ip),-1)),
                ..new[]{"9.255.255.255","11.0.0.0","172.15.255.255","172.32.0.0","192.167.255.255","192.169.0.0","126.255.255.255","128.0.0.0","169.253.255.255","169.255.0.0","223.255.255.255",
                    "2001:db8::1"}.Select(ip=>(To("",zen,ip),3))];
            (string Net,int Port)[] doors=[("tcp",443),("tcp",80),("udp",443),("tcp",8443),("udp",50000)];
            VpnConfig four=Guard(),six=Guard(true);var node=Sub("A","https://a.example/x","Германия").Nodes[0];
            List<string> preview=[],route=[],dns=[],zapret=[],engines=[];HashSet<string> seen=[];
            void Bad(List<string> to,string label){if(to.Count<3)to.Add(label);else if(to.Count==3)to.Add("...");}
            for(int i=0;i<729+243;i++) // all 729 combinations of modes, and every third one again with only ByeDPI
            {
                bool alt=i>=729;int combo=alt?(i-729)*3+i%3:i,kind=i%4;var m=new Route[6];for(int k=0,v=combo;k<6;k++,v/=3)m[k]=(Route)(v%3);
                bool live=kind==3&&m.Contains(Route.Vpn); // the program looks for a server only when a rule needs one
                Rule[] rules=[Rule.Create("site","example.org\nПример.РФ",m[0]),Rule.Create("inner","a.example.org",m[1]),Rule.Create("deep","b.a.example.org",m[2]),
                    Rule.Create("app","zen.exe\nChat App (x86).exe\nmixed.example.net",m[3]),Rule.Create("ip","203.0.113.5\n2001:db8::5\n192.168.1.9",m[4])];
                // The order of the list must not matter.
                rules=[..rules[(i%5)..],..rules[..(i%5)]];if(i%2==1)Array.Reverse(rules);
                var p=new Profile{Default=m[5],AlternateDpi=alt,Vpn=kind==1?four:kind==2?six:null,Node=live?node:null,Rules=[..rules]}.Validated();
                string tag=$"[{string.Join(',',m)} vpn={kind} only ByeDPI={alt}] ",server=kind==3?"vpn "+node.Host:"vpn 198.51.100.10";
                var (plan,core)=Planned(p,live?new():null);
                bool bye=m[5]==Route.Dpi||m[3]==Route.Dpi||m[4]==Route.Dpi||alt&&m.Contains(Route.Dpi),native=!alt&&m[..4].Contains(Route.Dpi);
                if((plan.Tunnel,plan.Proxy,plan.Native)!=(bye||m.Contains(Route.Vpn),bye,native))Bad(engines,tag+$"tunnel={plan.Tunnel} ByeDPI={plan.Proxy} zapret={plan.Native}");
                foreach(var (f,rule) in i%9==0?edges:cases)
                {
                    bool asked=f.Host==""||f.Ip is Outside or Outside6; // the preview is asked by name and cannot know the address behind it
                    var mode=rule<0?Route.Direct:m[rule];bool domain=rule>=0&&rule<=3&&f.Host!=""&&!(rule==3&&!f.Host.Contains("mixed"));
                    if(asked&&p.Preview(f.Host!=""?f.Host:f.Ip,f.App).Item1 is var said&&said!=mode)Bad(preview,tag+$"{f.Host}{f.Ip} in {f.App}: expected {mode}, got {said}");
                    foreach(var (net,port) in doors)
                    {
                        var now=f with{Net=net,Port=port};
                        string want=mode==Route.Vpn?kind==0||kind==1&&f.Ip.Contains(':')?"reject":server:mode==Route.Dpi&&(alt||!domain)&&(port==443||port==80)?net=="udp"?"reject":Bye:"direct",got=core?.Route(now)??"direct";
                        if(alt&&got=="byedpi 127.0.0.1:2222")got=Bye; // README does not say which of its two profiles ByeDPI uses when it works alone
                        seen.Add(got);
                        if(got!=want)Bad(route,tag+$"{f.Host} {f.Ip} {net} {port} in {f.App}: expected {want}, got {got}");
                        if(port==443&&f.Host!=""&&rule>=0&&(Treated(plan.NativeArgs,f.Host,net,port)!=null)!=(domain&&!alt&&mode==Route.Dpi))Bad(zapret,tag+$"{f.Host} {net} {port}: {mode}");
                    }
                    if(core is null||!asked||rule<0||f.Host==""||f.App!="")continue;
                    string ask=mode switch{Route.Vpn=>kind==0?"reject":server,Route.Dpi when alt||!domain=>"cloudflare",_=>live&&domain?"cloudflare":"local"},answer=core.Dns(f.Host);
                    if(ask!=answer)Bad(dns,tag+$"{f.Host}: expected {ask}, got {answer}");
                }
                if(core is not null)foreach(var name in new[]{"printer","nas.local"})if(core.Dns(name)!="local")Bad(dns,tag+name+" left the local network");
            }
            foreach(var (bad,label) in new[]{(preview,"the preview follows local network, exact site, address, program, common mode"),
                (route,"the real configuration sends every connection where the preview says"),
                (zapret,"zapret touches exactly the sites in Anti-DPI, at any depth of exceptions"),(dns,"names are resolved by the side that carries the connection"),
                    (engines,"only the engines that the rules need are started")})Check(bad.Count==0,label+(bad.Count==0?"":": "+string.Join(" || ",bad)));
            Check(seen.SetEquals(["direct","reject",Bye,"vpn 198.51.100.10","vpn "+node.Host]),"the matrix met every outcome: "+string.Join(", ",seen));
            // The engines' own names: the preview must not promise more than the tunnel does. See KnownBugs for xray.exe.
            foreach(var (ip,app) in new[]{(Outside,@"C:\x\sing-box.exe"),(Outside,@"C:\x\ciadpi.exe")})
            {
                var p=Rules(new Rule{Name="p",Apps=[Path.GetFileName(app).ToLowerInvariant()],Mode=Route.Vpn});p.Vpn=four;
                string said,real;
                try{said=p.Validated().Preview(ip,app).Item1==Route.Vpn?"vpn 198.51.100.10":"direct";real=WayOf(p,new("",ip,app));}catch(InvalidDataException){said=real="refused";}Check(said==real,
                    $"preview and configuration agree on {ip} in {Path.GetFileName(app)}: {said} / {real}");
            }
            // sing-box itself accepts what was evaluated above.
            var full=Rules(Rule.Create("a","Chat App (x86).exe\nЯндекс.exe\nпример.рф",Route.Dpi),Rule.Create("b","2001:db8::5\nexample.org",Route.Vpn),Rule.Create("c","a.example.org",Route.Direct));
            foreach(var (label,config) in new[]{("no server",full),("WireGuard",new Profile{Rules=full.Rules,Vpn=six,Default=Route.Vpn}),("subscription",new Profile{Rules=full.Rules,Node=node,Default=Route.Dpi})})
            {
                string error="";
                try{await Engines.Check(Routing.Build(EnginePlan.Create(config.Validated()).Tun,1111,0,config.Node is null?null:new Switchboard(),2222));}catch(Exception e){error=e.Message;}
                Check(error=="","sing-box accepts the configuration with "+label+" "+error);
            }
        }

        static void TargetNames()
        {
            var p=Rules(Rule.Create("site","https://Example.ORG:8443/watch?v=1#x\nПРИМЕР.рф",Route.Dpi),Rule.Create("app","Zen.exe",Route.Vpn),Rule.Create("ip","2001:0DB8:0:0::5",Route.Vpn)).Validated();
            foreach(var text in new[]{"example.org","EXAMPLE.Org","example.org.","www.example.org","http://example.org/a/b?c","https://user.example.org:444/","пример.рф","Пример.РФ",
                "xn--e1afmkfd.xn--p1ai","https://вики.пример.рф/стр"})
                Check(p.Preview(text,"").Item1==Route.Dpi,"the preview understands "+text);
            foreach(var text in new[]{"myexample.org","example.org.net","example.com","org.example","прим.рф"})Check(p.Preview(text,"").Item1==Route.Direct,"a look-alike is another site: "+text);
            foreach(var text in new[]{"zen.exe","ZEN.EXE",@"D:\Other\zen.exe"})Check(p.Preview("",text).Item1==Route.Vpn,"a program is known by its file name: "+text);
            Check(p.Preview("2001:db8::5","").Item1==Route.Vpn&&p.Preview("[2001:db8::5]","").Item1==Route.Vpn&&p.Preview("2001:db8::50","").Item1==Route.Direct,"an IPv6 address is compared by value");
            var r=Rule.Create("many","example.org\r\n\r\n203.0.113.5\nZen.exe\n  example.net  \nEXAMPLE.org",Route.Vpn);
            Check(r.Domains.SequenceEqual(["example.org","example.net"])&&r.Addresses.SequenceEqual(["203.0.113.5"])&&r.Apps.SequenceEqual(["Zen.exe"]),"sites, addresses and programs are told apart, one per line");
            foreach(var bad in new[]{"","  \n ","exa mple.org","https://user:pass@example.org/","-a.example.org","zen.bat\\","a*.exe"})Throws(()=>Rule.Create("bad",bad,Route.Vpn),"refused as a target: "+System.Text.Json.JsonSerializer.Serialize(bad));
            foreach(var name in new[]{"notepad++.exe","Игра 2.exe","Chat App (x86).exe","my-tool_1.0.exe"})
            {
                string got;try{var q=Rules(Rule.Create("file",name,Route.Vpn));q.Vpn=Guard();got=WayOf(q,new("",Outside,@"C:\x\"+name));}catch(InvalidDataException e){got=e.Message;}
                Check(got=="vpn 198.51.100.10","any .exe file can be chosen for a rule: "+name+" / "+got);
            }
        }

        static void ModeChecks()
        {
            var vpn=Guard();
            // The example from README: a browser in VPN, YouTube in Anti-DPI, the studio direct.
            var p=Rules(Rule.Create("zen","zen.exe",Route.Vpn),Rule.Create("yt","youtube.com",Route.Dpi),Rule.Create("studio","studio.youtube.com",Route.Direct));p.Vpn=vpn;
            var (plan,core)=Planned(p);
            Check(core!.Route(new("news.example",Outside,ZenExe))=="vpn 198.51.100.10"&&core.Route(new("www.youtube.com",Outside,ZenExe))=="direct"&&
                core.Route(new("studio.youtube.com",Outside,ZenExe))=="direct","site exceptions work inside the browser");
            Check(Treated(plan.NativeArgs,"www.youtube.com")!=null&&Treated(plan.NativeArgs,"studio.youtube.com")==null&&Treated(plan.NativeArgs,"news.example")==null,"zapret handles youtube.com without the studio");
            // Everything direct needs nothing, even with a server at hand.
            p=Rules(Rule.Create("d","example.org\nzen.exe\n203.0.113.5",Route.Direct));p.Vpn=vpn;(plan,_)=Planned(p);
            Check(plan is{Tunnel:false,Proxy:false,Native:false}&&plan.NativeArgs.Length==0,"everything direct starts no network process");
            (plan,_)=Planned(Settings.Factory().Profile());Check(plan is{Tunnel:false,Proxy:false,Native:true},"standard Discord and YouTube need only winws2");
            // ByeDPI: exact ports, for a program, an address and the common mode.
            foreach(var (label,q,f) in new[]{("program",Rules(Rule.Create("x","chat.exe",Route.Dpi)),new Flow("",Outside,@"C:\chat.exe")),
                ("address",Rules(Rule.Create("x","203.0.113.5",Route.Dpi)),new Flow("","203.0.113.5","")),("common mode",new Profile{Default=Route.Dpi},new Flow("any.example",Outside6,""))})
            {
                (plan,core)=Planned(q);string Way(string net,int port)=>core!.Route(f with{Net=net,Port=port});
                Check(!plan.Native&&Way("tcp",80)==Bye&&Way("tcp",443)==Bye&&Way("udp",443)=="reject","ByeDPI takes TCP 80 and 443 and refuses QUIC: "+label);
                Check(new[]{("tcp",79),("tcp",81),("tcp",442),("tcp",444),("udp",442),("udp",444),("udp",80)}.All(x=>Way(x.Item1,x.Item2)=="direct"),"ByeDPI leaves the neighbouring ports alone: "+label);
            }
            // Two local ByeDPI profiles, chosen per rule.
            var soft=Rule.Create("soft","soft.exe",Route.Dpi);soft.GentleDpi=true;(_,core)=Planned(Rules(soft,Rule.Create("hard","hard.exe",Route.Dpi)));
            Check(core!.Route(new("",Outside,@"C:\soft.exe"))=="byedpi 127.0.0.1:2222"&&core.Route(new("",Outside,@"C:\hard.exe"))==Bye,"each program keeps its own ByeDPI profile");
            // Sites and a program in one rule: zapret for the sites everywhere, ByeDPI for the rest of the program.
            (plan,core)=Planned(Rules(Rule.Create("mix","example.org\nchat.exe",Route.Dpi)));
            Check(plan is{Native:true,Proxy:true,Tunnel:true}&&Treated(plan.NativeArgs,"www.example.org")!=null&&core!.Route(new("www.example.org",Outside,@"C:\chat.exe"))=="direct"&&
                core.Route(new("example.org",Outside,OtherExe,"udp"))=="direct","a mixed rule gives its sites to zapret in every program");
            Check(core!.Route(new("cdn.example",Outside,@"C:\chat.exe"))==Bye&&core.Route(new("cdn.example",Outside,OtherExe))=="direct"&&Treated(plan.NativeArgs,"cdn.example")==null,
                "a mixed rule gives the other web traffic of the program to ByeDPI");
            // Only ByeDPI.
            p=Rules(Rule.Create("s","example.org",Route.Dpi));p.AlternateDpi=true;(plan,core)=Planned(p);
            Check(plan is{Native:false,Proxy:true,Tunnel:true}&&plan.NativeArgs.Length==0&&core!.Route(new("example.org",Outside,"")).StartsWith("byedpi 127.0.0.1:")&&
                core.Route(new("example.org",Outside,"","udp"))=="reject"&&core.Dns("example.org")=="cloudflare"&&core.Dns("other.example")=="local","only ByeDPI switches zapret off and asks Cloudflare for its sites");
            // VPN without a server is refused, never sent directly.
            p=Rules(Rule.Create("v","example.org\nzen.exe\n203.0.113.5",Route.Vpn),Rule.Create("d","open.example.org",Route.Direct));(_,core)=Planned(p);
            Check(new Flow[]{new("example.org",Outside,""),new("",Outside,ZenExe,"udp",50000),new("","203.0.113.5","","tcp",22),new("example.org",Outside6,"")}.All(f=>core!.Route(f)=="reject")&&
                core!.Dns("example.org")=="reject","VPN targets without a server are refused");
            Check(core!.Route(new("open.example.org",Outside,ZenExe))=="direct"&&core.Route(new("other.example",Outside,""))=="direct","without a server other traffic goes on");
            // IPv4-only WireGuard.
            foreach(var six in new[]{false,true}){p=Rules(Rule.Create("v","example.org",Route.Vpn));p.Vpn=Guard(six);(_,core)=Planned(p);
                Check(p.Vpn.HasV6==six&&core!.Route(new("example.org",Outside6,""))==(six?"vpn 198.51.100.10":"reject")&&core.Route(new("other.example",Outside6,""))=="direct"&&
                core.Route(new("example.org",Outside,""))=="vpn 198.51.100.10","IPv6 through a profile "+(six?"with":"without")+" IPv6");}
            // "Everything else" in VPN keeps the exceptions until they are moved.
            p=new(){Default=Route.Vpn,Vpn=vpn,Rules=[Rule.Create("d","example.org\nbank.exe",Route.Direct),Rule.Create("z","youtube.com",Route.Dpi)]};(plan,core)=Planned(p);
            Check(core!.Route(new("example.org",Outside,""))=="direct"&&core.Route(new("x.example",Outside,@"C:\bank.exe"))=="direct"&&core.Route(new("youtube.com",Outside,""))=="direct"&&
                Treated(plan.NativeArgs,"youtube.com")!=null&&core.Route(new("x.example",Outside,"","udp",50000))=="vpn 198.51.100.10","all other connections in VPN keep the exceptions");
            Check(core.Dns("x.example")=="vpn 198.51.100.10"&&core.Dns("example.org")=="local","all other names are asked through the server");
            Check(core.Route(new("",Outside,ZenExe,"udp",53))=="hijack-dns","system DNS requests are handled by sing-box");
            foreach(var rule in p.Rules)rule.Mode=Route.Vpn;(plan,core)=Planned(p);
            Check(!plan.Native&&core!.Route(new("youtube.com",Outside,@"C:\bank.exe"))=="vpn 198.51.100.10","only VPN remains after the exceptions are moved");
            Check(Zapret.TunnelExclusion(17).Contains("!=17")&&Zapret.TunnelExclusion(4).Contains("!=4"),"winws2 skips the adapter of the tunnel");
        }

        static void StrategyChecks()
        {
            var all=Strategies.Names;Check(all.Distinct().Count()==24&&all[0]=="ALT7","24 strategies, ALT7 first");
            string Alone(string name,string host,string net)=>Treated(EnginePlan.Create(new Profile{DpiStrategy=name,Rules=[Rule.Create("x",host,Route.Dpi)]}.Validated()).NativeArgs,host,net)??"nothing";
            List<string> bad=[];
            for(int i=0;i<all.Length;i++)
            {
                // Three groups with three strategies, one of them inside another, and a site that follows the common choice.
                Rule[] rules=[Rule.Create("a","example.org",Route.Dpi),Rule.Create("b","in.example.org",Route.Dpi),Rule.Create("c","free.in.example.org",Route.Direct),Rule.Create("d","common.example.net",Route.Dpi)];
                string first=all[i],second=all[(i+1)%24],common=all[(i+7)%24];rules[0].Strategy=first;rules[1].Strategy=second;
                var args=EnginePlan.Create(new Profile{DpiStrategy=common,Rules=[..rules]}.Validated()).NativeArgs;
                foreach(var net in new[]{"tcp","udp"})foreach(var (host,name) in new[]{("example.org",first),("in.example.org",second),("common.example.net",common)})if(Treated(args,host,
                    net)!=Alone(name,host,net))bad.Add($"{host} {net} {name}");
                if(Treated(args,"free.in.example.org")!=null)bad.Add("exception "+first);
            }
            Check(bad.Count==0,"every group of sites gets its own strategy "+string.Join(", ",bad.Take(5)));
            Check(all.Select(n=>Alone(n,"example.org","tcp")).Distinct().Count()>12,"strategies really differ");
            Check(Alone("Auto","example.org","tcp")==Alone("ALT7","example.org","tcp")&&Alone("Auto","example.org","udp")==Alone("ALT7","example.org","udp"),"a site without test addresses gets ALT7 in the automatic mode");
            var windowed=all.Where(n=>Alone(n,"googlevideo.com","tcp").Contains("wssize")).Order();
            Check(windowed.SequenceEqual(["ALT7","GENERAL"]),"YouTube WS belongs to ALT7 and GENERAL: "+string.Join(", ",windowed));
            // The ordinary mode has no profile for traffic nobody named: each one lists sites or is the Discord voice filter.
            Check(all.All(n=>Blocks(EnginePlan.Create(new Profile{DpiStrategy=n,Rules=Settings.Factory().Rules}.Validated()).NativeArgs).All(a=>Arg(a,"hostlist-domains")!=null||
                Arg(a,"filter-l7")=="discord,stun")),"no strategy touches unnamed traffic");
            var s=Settings.Factory();s.Rules[0].Strategy="GENERAL";s.Rules[1].Strategy="Gone 9";
            Check(s.ForgetMissingStrategies()&&s.Rules[0].Strategy=="GENERAL"&&s.Rules[1].Strategy=="Auto"&&!s.ForgetMissingStrategies(),"a strategy missing in the new zapret becomes automatic");
        }

        static void PinnedServers()
        {
            var sub=Sub("A","https://a.example/x","Германия 1","Франция 2","Швеция 3") with{Index=1};
            Rule Pinned(string name,string targets,int node){var r=Rule.Create(name,targets,Route.Vpn);r.ServerId=Profile.NodeKey(sub.Nodes[node]);return r;}
            Profile Plan(IEnumerable<VpnNode> nodes){var p=new Profile{Node=sub.Nodes[0],Rules=[Pinned("browser","zen.exe",1),Pinned("site","example.org",2),
                Rule.Create("common","common.example",Route.Vpn)]};p.ResolvePins(nodes);return p;}
            foreach(var board in new[]{null,new Switchboard()})
            {
                var (_,core)=Planned(Plan(sub.Nodes),board);string kind=board is null?"":" with the controller";
                Check(core!.Route(new("other.example",Outside,ZenExe))=="vpn s1.a.example"&&core.Route(new("example.org",Outside,ZenExe))=="vpn s2.a.example"&&
                    core.Route(new("common.example",Outside,""))=="vpn s0.a.example","a site keeps its server inside a browser with another one"+kind);
                Check(core.Dns("example.org")=="vpn s2.a.example"&&core.Dns("common.example")=="vpn s0.a.example","names are asked through the server of the rule"+kind);
            }
            // A pinned server that is gone or ambiguous asks for a new choice; no other server and no direct way takes its place.
            foreach(var (label,nodes) in new (string,VpnNode[])[]{("gone",[sub.Nodes[0],sub.Nodes[1]]),("listed twice",[..sub.Nodes,sub.Nodes[2]]),("in an empty list",[])})
            {
                Throws(()=>Plan(nodes),"a pinned server "+label+" has to be chosen again");
                var p=new Profile{Node=sub.Nodes[0],Rules=[Pinned("site","example.org",2)]};try{p.ResolvePins(nodes);}catch(InvalidDataException){}
                string way;try{way=WayOf(p,new("example.org",Outside,""));}catch(InvalidDataException){way="reject";}Check(way=="reject","nothing replaces a pinned server "+label+": "+way);
            }
            // The provider moved its servers and changed their order.
            var next=Sub("A","https://a.example/x","Швеция 3","Германия 1","Франция 2");foreach(var n in next.Nodes)n.Host="new-"+n.Host;
            var kept=next.PreserveSelection(sub);var moved=Plan(kept.Nodes);moved.Node=kept.Selected;var (_,after)=Planned(moved);
            Check(kept.Selected.Name=="Франция 2"&&after!.Route(new("example.org",Outside,""))=="vpn new-s0.a.example"&&after.Route(new("",Outside,ZenExe))=="vpn new-s2.a.example"&&
                after.Route(new("common.example",Outside,""))=="vpn new-s2.a.example","the choice and the pins survive new addresses of the servers");
            var node=sub.Nodes[2];string id=Profile.NodeKey(node);
            Check(id!=Profile.NodeKey(sub.Nodes[1])&&id==Profile.NodeKey(node)&&!new[]{node.Host,node.Uuid,node.Uuid.Replace("-",""),node.PublicKey,node.Sni,
                node.Name}.Any(x=>id.Contains(x,StringComparison.OrdinalIgnoreCase)),"a rule keeps only a fingerprint of the server");
        }

        static void VoiceFilter()
        {
            const string ports="19294-19344,50000-50100";
            // The voice filter: what it looks at, or "" when these ports are not even captured.
            static string Voice(Profile p){var a=EnginePlan.Create(p.Validated()).NativeArgs;var v=Blocks(a).SingleOrDefault(x=>Arg(x,"filter-udp")==ports);bool caught=a.Length>0&&
                HasPort(Arg(a,"wf-udp-out")!,50050);return v is null?caught?"captured without a filter":"":caught?Arg(v,"filter-l7")+" / "+string.Join(',',v.Where(x=>x.StartsWith("--payload=")).Select(x=>x[10..])):"not captured";}
            const string on="discord,stun / discord_ip_discovery,stun";Rule Pair(Route mode=Route.Dpi,string targets="Discord.exe\ndiscord.com")=>Rule.Create("Discord",targets,mode);
            Check(Voice(Rules(Pair()))==on&&Voice(Settings.Factory().Profile())==on,"Discord.exe with discord.com turns on IP Discovery and STUN on "+ports);
            Check(Voice(Rules(Pair(Route.Dpi,"DISCORD.EXE\nhttps://Discord.com/app\ndiscord.gg")))==on,"letter case does not matter for the voice filter");
            var deaf=Strategies.Names.Where(n=>Voice(new(){DpiStrategy=n,Rules=[Pair()]})!=on).ToArray();
            Check(deaf.Length==0,"every strategy handles IP Discovery and STUN "+string.Join(", ",deaf));
            var mixed=Rules(Pair(),Rule.Create("v","zen.exe",Route.Vpn));mixed.Vpn=Guard();
            Check(Voice(mixed)==on&&WayOf(mixed,new("",Outside,@"C:\Discord.exe","udp",50050))=="direct","voice stays local while another rule uses VPN");
            var args=EnginePlan.Create(Rules(Pair()).Validated()).NativeArgs;var filter=Arg(Blocks(args).Single(x=>Arg(x,"filter-l7")!=null),"filter-udp")!;
            Check(new[]{19294,19344,50000,50100}.All(x=>HasPort(filter,x))&&!new[]{19293,19345,49999,50101,443}.Any(x=>HasPort(filter,x))&&
                !new[]{19293,19345,49999,50101}.Any(x=>HasPort(Arg(args,"wf-udp-out")!,x)),"the voice filter ends exactly at its ports");
            var quiet=Rules(Pair());quiet.VoiceStun=false;
            Check(Voice(quiet)=="discord / discord_ip_discovery"&&!string.Join(' ',EnginePlan.Create(quiet.Validated()).NativeArgs).Contains("stun"),"STUN can be switched off alone");
            var bye=Rules(Pair());bye.AlternateDpi=true;
            foreach(var (label,p) in new[]{("direct",Rules(Pair(Route.Direct),Rule.Create("y","youtube.com",Route.Dpi))),("VPN",Rules(Pair(Route.Vpn),Rule.Create("y","youtube.com",Route.Dpi))),
                ("a rule without Discord.exe",Rules(Pair(Route.Dpi,"discord.com\ndiscord.gg"))),("a rule without discord.com",Rules(Pair(Route.Dpi,"Discord.exe\ndiscord.gg"))),
                ("the pair split into two rules",Rules(Pair(Route.Dpi,"discord.com"),Rule.Create("app","Discord.exe",Route.Dpi))),
                    ("a similar name",Rules(Pair(Route.Dpi,"NotDiscord.exe\nnotdiscord.com"))),("only ByeDPI",bye),("the common mode",new Profile{Default=Route.Dpi})})
                Check(Voice(p)=="","no voice filter with "+label+" "+Voice(p));
            // "Голос без VPN · ALT7" prepares both rules, whatever they were before.
            var ready=Rules(Pair(Route.Vpn),Rule.Create("media","discord.media",Route.Direct));MainWindow.AssignMedia(ready);ready=ready.Validated();args=EnginePlan.Create(ready).NativeArgs;
            Check(Voice(ready)==on&&ready.Preview("discord.com","").Item1==Route.Dpi&&ready.Preview("frankfurt1.discord.media","Discord.exe").Item1==Route.Dpi&&
                Treated(args,"x.discord.media")==Treated(EnginePlan.Create(new Profile{DpiStrategy="ALT7",Rules=[Rule.Create("m","discord.media",Route.Dpi)]}.Validated()).NativeArgs,
                "x.discord.media"),"voice without VPN prepares discord.com and discord.media with ALT7");
        }

        static void OriginalProfile()
        {
            Profile Full(params Rule[] rules)=>new(){OriginalZapret=true,DpiStrategy="ALT7",Rules=[..rules]};
            foreach(var name in Strategies.Names)
            {
                var p=Full(Rule.Create("s","example.org",Route.Dpi));p.DpiStrategy=name;string text=string.Join(' ',EnginePlan.Create(p.Validated()).NativeArgs);
                Check(new[]{"list-general.txt","list-google.txt","list-exclude.txt","ipset-all.txt","ipset-exclude.txt","2053,2083,2087,2096,8443","19294-19344,50000-50100"}.All(text.Contains)&&
                    Regex.IsMatch(text,"(?i)game")&&!Regex.IsMatch(text,@"(?i)user\.txt|service|\.bat"),"the full profile brings lists, Discord, Google, addresses and games: "+name);
            }
            Check(!string.Join(' ',EnginePlan.Create(Rules(Rule.Create("s","example.org",Route.Dpi)).Validated()).NativeArgs).Contains("list-general"),"the general lists stay out of the ordinary mode");
            foreach(var (label,p) in new[]{("only a program",Full(Rule.Create("a","chat.exe",Route.Dpi))),("an address",Full(Rule.Create("a","203.0.113.5",Route.Dpi))),
                ("a direct site",Full(Rule.Create("a","example.org",Route.Direct))),("a VPN site",Full(Rule.Create("a","example.org",Route.Vpn)))})Check(!Planned(p).Plan.Native,
                "the full profile needs a site in Anti-DPI, not "+label);
            var both=Full(Rule.Create("s","youtube.com",Route.Dpi),Rule.Create("v","discord.com\nzen.exe",Route.Vpn));both.Vpn=Guard();var (plan,core)=Planned(both);
            Check(plan is{Native:true,Tunnel:true,Proxy:false}&&core!.Route(new("discord.com",Outside,""))=="vpn 198.51.100.10"&&core.Route(new("x.example",Outside,ZenExe))=="vpn 198.51.100.10"&&
                core.Route(new("youtube.com",Outside,ZenExe))=="direct","VPN rules come first with the full profile");
            both.AlternateDpi=true;Check(Planned(both).Plan is{Native:false,Proxy:true},"only ByeDPI also switches the full profile off");
        }

        static void SettingsChecks()
        {
            string secret=Key(),pub=Key(),conf=Config(secret,pub);var guard=VpnConfig.Parse(conf);
            Folder(folder=>
            {
                string beta=Path.Combine(folder,"beta.json"),stable=Path.Combine(folder,"stable.json");
                var mine=Settings.Factory();mine.Rules.Add(Rule.Create("mine","my.example.org\nzen.exe",Route.Vpn));mine.Server=Vault.Seal(guard);mine.StartHidden=true;
                mine.CloseToTray=false;mine.VoiceStun=false;mine.Default=Route.Vpn;Vault.Save(mine,stable);
                string text=File.ReadAllText(stable);Check(text.Contains("my.example.org")&&text.Contains("zen.exe"),"rules are stored openly");
                Check(!new[]{secret,pub,guard.Psk!,guard.Endpoint,"10.77.42.2"}.Any(x=>text.Contains(x)||text.Contains(JsonEncodedText.Encode(x).ToString())),"the server is not readable in the settings");
                Check(Convert.FromBase64String(mine.Server!).AsSpan(0,8).SequenceEqual<byte>([1,0,0,0,0xD0,0x8C,0x9D,0xDF])&&Vault.Open(Vault.Read(stable).Server!) is var o&&
                    (o.PrivateKey,o.PublicKey,o.Endpoint,o.Port)==(secret,pub,"198.51.100.10",51820),"the server is protected by Windows DPAPI and comes back whole");
                string export=JsonSerializer.Serialize(mine.Profile(false)),inside=JsonSerializer.Serialize(mine.Profile());
                Check(inside.Contains("198.51.100.10")&&export.Contains("my.example.org")&&!new[]{"198.51.100.10","10.77.42.2",JsonEncodedText.Encode(secret).ToString(),
                    JsonEncodedText.Encode(pub).ToString(),mine.Server![..40]}.Any(export.Contains),"exported rules carry no server and no keys");
                // The first start of the beta copies, later starts do not look at the stable version again.
                var first=Vault.ReadBeta(beta,stable);
                Check(first.Rules.Any(r=>r.Domains.Contains("my.example.org"))&&first.Default==Route.Vpn&&!first.CloseToTray&&!first.VoiceStun&&Vault.Open(first.Server!).PrivateKey==secret,
                    "the beta takes over the stable settings");
                Check(!first.StartHidden&&!Vault.ReadBeta(beta,stable).StartHidden,"the beta does not take over the start with Windows");
                first.Rules.RemoveAll(r=>r.Name=="mine");first.Server=null;Vault.Save(first,beta);Check(File.ReadAllText(stable)==text,"the beta leaves the stable settings alone");
                mine.Rules.Add(Rule.Create("later","later.example.org",Route.Direct));Vault.Save(mine,stable);var again=Vault.ReadBeta(beta,stable);
                Check(again.Server is null&&!again.Rules.Any(r=>r.Name is "mine" or "later"),"later changes stay in their own version");
                File.Delete(stable);Check(!Vault.ReadBeta(beta,stable).Rules.Any(r=>r.Name=="mine"),"the beta lives on without the stable version");
                // Damaged settings must neither pass for good ones nor be overwritten: the rules in them could still be saved by hand.
                foreach(var broken in new[]{"","{",text[..(text.Length/2)],"null","{\"Rules\":[{\"Domains\":[\"bad domain\"]}]}"}){File.WriteAllText(beta,broken);bool refused=false;
                    try{Vault.ReadBeta(beta,stable);}catch(Exception){refused=true;}Check(refused&&File.ReadAllText(beta)==broken,
                    "damaged settings are reported and kept: "+broken[..Math.Min(12,broken.Length)].ReplaceLineEndings(" "));}
            });
            Folder(folder=>
            {
                string beta=Path.Combine(folder,"b.json"),stable=Path.Combine(folder,"s.json");var fresh=Vault.ReadBeta(beta,stable);
                Check(fresh.Rules.Count==Settings.Factory().Rules.Count&&!fresh.StartHidden&&fresh.Server is null,"without a stable version the beta starts with the first set of rules");
                // Subscriptions: taken over once, then replaced and removed separately.
                var sub=Sub("A","https://a.example/secret-token","Германия 1","Франция 2");var store=new SubscriptionStore(folder);store.Save(sub);File.Move(store.FileName,store.StableFile);
                byte[] before=File.ReadAllBytes(store.StableFile);
                Check(!Encoding.UTF8.GetString(before).Contains("secret-token")&&!Encoding.UTF8.GetString(before).Contains("a.example"),"the link and the servers are not readable on disk");
                var next=new SubscriptionStore(folder);next.Adopt();
                Check(next.Load() is{} got&&got.Source==sub.Source&&got.Nodes.Select(n=>n.Host).SequenceEqual(sub.Nodes.Select(n=>n.Host)),"the beta takes over the stable subscription");
                next.Save(Sub("B","https://b.example/x","Швеция"));new SubscriptionStore(folder).Adopt();
                Check(new SubscriptionStore(folder).Load()?.Source=="https://b.example/x","a replaced subscription is not taken over again");
                next.Clear();new SubscriptionStore(folder).Adopt();
                Check(new SubscriptionStore(folder).Load() is null&&File.ReadAllBytes(store.StableFile).SequenceEqual(before),"a removed subscription stays removed and the stable one stays whole");
            });
            string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Moonlithe");
            Check(Real==(Path.Combine(root,"settings.json"),Path.Combine(root,"settings-ice-beta.json")),"the beta has its own settings file");
        }

        static async Task ControllerChecks()
        {
            var sub=Sub("A","https://a.example/x","Германия 1","Франция 2","Швеция 3");var board=new Switchboard();
            Profile Plan(int node=0,Route app=Route.Vpn,Route site=Route.Vpn,int pin=-1,string more="",string strategy="Auto",Action<Profile>? edit=null)
            {
                var p=new Profile{Node=sub.Nodes[node],Rules=[Rule.Create("app","app.exe",app),Rule.Create("site","example.org"+more,site)]};
                if(pin>=0)p.Rules[1].ServerId=Profile.NodeKey(sub.Nodes[pin]);p.Rules[1].Strategy=strategy;
                p.ResolvePins(sub.Nodes);foreach(var n in sub.Nodes)p.Pins[Profile.NodeKey(n)]=n;edit?.Invoke(p);return p;
                // the whole subscription is at hand, so that any server can be chosen
            }
            string Build(Profile p,Switchboard? own=null)=>Routing.Build(EnginePlan.Create(p.Validated()).Tun,1111,0,own??board,2222);
            static (string Place,string Secret) Door(string json){var api=JsonDocument.Parse(json).RootElement.GetProperty("experimental").GetProperty("clash_api");
                return (api.GetProperty("external_controller").GetString()!,api.GetProperty("secret").GetString()!);}
            var doors=Enumerable.Range(0,5).Select(_=>Door(Build(Plan(),new()))).ToArray();
            Check(doors.All(d=>Regex.IsMatch(d.Place,@"^127\.0\.0\.1:[1-9]\d{3,4}$")&&d.Secret.Length>=32)&&doors.Select(d=>d.Secret).Distinct().Count()==5,
                "the controller listens on 127.0.0.1 only, with a new secret for every session");
            Check(Door(Build(Plan()))==Door(Build(Plan(1,Route.Direct))),"the controller stays the same during a session");
            string now=Build(Plan());void Same(string label,Profile p)=>Check(Switchboard.Compatible(now,Build(p))&&Switchboard.Compatible(Build(p),now),"no restart after "+label);
            void Restart(string label,string next)=>Check(!Switchboard.Compatible(now,next)&&!Switchboard.Compatible(next,now),"restart after "+label);
            Same("nothing changed",Plan());Same("another common server",Plan(2));Same("a pinned server",Plan(pin:1));Same("a program switched to direct",Plan(app:Route.Direct));
            Same("a program switched to Anti-DPI",Plan(app:Route.Dpi));Same("a site switched to Anti-DPI",Plan(site:Route.Dpi));Same("a site switched to direct",Plan(site:Route.Direct));
            Check(Switchboard.Compatible(Build(Plan(site:Route.Dpi,strategy:"ALT7")),Build(Plan(site:Route.Dpi,strategy:"ALT2"))),"another zapret strategy leaves the tunnel alone");
            Restart("a new site",Build(Plan(more:"\nnew.example")));Restart("a new program",Build(Plan(more:"\nnew.exe")));Restart("a new address",Build(Plan(more:"\n203.0.113.5")));
            Restart("a new rule",Build(Plan(edit:p=>p.Rules.Add(Rule.Create("n","new.example",Route.Vpn)))));Restart("a removed rule",Build(Plan(edit:p=>p.Rules.RemoveAt(0))));
            Restart("a server removed from the subscription",Build(Plan(edit:p=>p.Pins.Remove(Profile.NodeKey(sub.Nodes[2])))));
            Restart("a server added to the subscription",Build(Plan(edit:p=>{var n=Sub("B","https://b.example/x","Польша").Nodes[0];p.Pins[Profile.NodeKey(n)]=n;})));
            Restart("a new key of a server",Build(Plan(edit:p=>{var n=JsonSerializer.Deserialize<VpnNode>(JsonSerializer.Serialize(sub.Nodes[1]))!;n.Uuid=Guid.NewGuid().ToString();p.Pins[Profile.NodeKey(sub.Nodes[1])]=n;})));
            Restart("a change to WireGuard",Build(new Profile{Vpn=Guard(),Rules=Plan().Rules}));
            // A stand-in for sing-box: what is asked of the controller must turn the old routes into the new ones.
            var door=Door(now);List<string> asked=[];using var stop=new CancellationTokenSource();var listener=new TcpListener(IPAddress.Loopback,int.Parse(door.Place.Split(':')[1]));
            listener.Start();
            async Task Serve(TcpClient client)
            {
                using var stream=client.GetStream();var buffer=new byte[65536];int size=0;
                while(await stream.ReadAsync(buffer.AsMemory(size),stop.Token) is var n and >0)
                {
                    string text=Encoding.UTF8.GetString(buffer,0,size+=n);int end=text.IndexOf("\r\n\r\n",StringComparison.Ordinal);
                    if(end<0||text.Contains("chunked")&&!text.EndsWith("0\r\n\r\n")||Regex.Match(text,@"Content-Length: (\d+)") is{Success:true} l&&size<end+4+int.Parse(l.Groups[1].Value))continue;
                    lock(asked)asked.Add(text);size=0;await stream.WriteAsync("HTTP/1.1 204 No Content\r\n\r\n"u8.ToArray(),stop.Token);
                }
            }
            _=Task.Run(async()=>{try{while(true)_=Serve(await listener.AcceptTcpClientAsync(stop.Token));}catch(OperationCanceledException){}});
            string then=Build(Plan(2,Route.Dpi,Route.Vpn,1));try{await board.Apply(now,then);}finally{stop.Cancel();listener.Stop();}
            TunnelCore old=new(now),want=new(then);
            foreach(var text in asked)if(Regex.Match(text,"^PUT /proxies/([^ ]+) ") is{Success:true} put)old.Chosen[Uri.UnescapeDataString(put.Groups[1].Value)]=Regex.Match(text,"\"name\":\"([^\"]+)\"").Groups[1].Value;
            Flow[] flows=[..new[]{("tcp",443),("udp",443),("tcp",80),("tcp",22)}.SelectMany(d=>new Flow[]{new("example.org",Outside,"",d.Item1,d.Item2),new("",Outside,@"C:\app.exe",d.Item1,d.Item2),
                new("else.example",Outside,"",d.Item1,d.Item2)})];
            Check(asked.Count>0&&flows.All(f=>old.Route(f)==want.Route(f))&&want.Route(flows[0])=="vpn s1.a.example"&&want.Route(flows[1])==Bye,"applied changes reach the running sing-box");
            Check(asked.All(t=>t.Contains("Authorization: Bearer "+door.Secret)),"every request to the controller carries the secret of the session");
        }

        static void MessageChecks()
        {
            string uuid=Guid.NewGuid().ToString(),key=Key(),url=PublicFixture();
            foreach(var (label,text,secret) in new[]{("a server link",$"parse vless://{uuid}@one.example.org:443?pbk={url}#x failed","one.example.org"),
                ("a subscription link","GET https://sub.example/s/tok123?a=b: 502","tok123"),("an http link","open HTTP://sub.example/tok456","tok456"),("a link with a password","dial trojan://hunter2@h.example:443","hunter2"),
                ("a UUID","user "+uuid+" rejected",uuid),("a UUID in capitals","user "+uuid.ToUpperInvariant()+" rejected",uuid.ToUpperInvariant()),("a WireGuard key","PrivateKey = "+key,key),
                    ("a REALITY key","\"public_key\":\""+url+"\"",url)})
            {
                string brief=Engines.Brief(text);Check(!brief.Contains(secret)&&brief.Length>0,"messages hide "+label+": "+brief.Replace(secret,"<shown>"));
            }
            Check(Engines.Brief("dial tcp 443: i/o timeout").Contains("i/o timeout"),"the reason of an error stays readable");
        }

        static void CatalogChecks()
        {
            var all=Catalog.Services.ToArray();
            Check(all.Length==123&&all.Select(s=>s.Name).Distinct().Count()==123&&Catalog.Groups.Sum(g=>g.Items.Length)==123,"the catalog has 123 different services");
            static string[] Split(string text)=>[..text.Split([',','\n'],StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)];
            var wrong=all.Where(s=>{var r=Rule.Create(s.Name,s.All,Route.Vpn);return Split(s.Sites).Length==0||!r.Domains.ToHashSet().SetEquals(Split(s.Sites))||
                !r.Apps.ToHashSet().SetEquals(Split(s.Programs))||r.Name!=s.Name||r.Mode!=Route.Vpn;}).Select(s=>s.Name).ToArray();
            Check(wrong.Length==0,"a click makes a rule with all addresses of the service "+string.Join(", ",wrong));
            // All services can be added side by side, and each of them then works for its own addresses.
            var p=new Profile{Rules=[..all.Select((s,i)=>Rule.Create(s.Name,s.All,(Route)(i%3)))]}.Validated();
            var lost=all.Where((s,i)=>Split(s.Sites).Any(d=>p.Preview("www."+d,"").Item1!=(Route)(i%3))||Split(s.Programs).Any(a=>p.Preview("",a).Item1!=(Route)(i%3))).Select(s=>s.Name).ToArray();
            Check(lost.Length==0,"no service takes the addresses of another one "+string.Join(", ",lost));
            // The first start.
            var first=Settings.Factory();var start=first.Profile();
            Check(new[]{"www.youtube.com","youtu.be","i.ytimg.com","r1.googlevideo.com","discord.com","gateway.discord.gg","cdn.discordapp.com"}.All(h=>start.Preview(h,"").Item1==Route.Dpi)&&
                start.Preview("","Discord.exe").Item1==Route.Dpi,"YouTube and Discord begin in the local bypass");
            Check(first.Default==Route.Direct&&start.Preview("example.org","chrome.exe").Item1==Route.Direct&&
                first.Rules.Where(r=>r.Mode!=Route.Direct).Select(r=>r.Name).Order().SequenceEqual(["Discord","YouTube"])&&first.Server is null&&!first.StartHidden,"everything else begins direct");
            Check(first.CloseToTray&&!first.AlternateDpi&&!first.OriginalZapret&&first.DpiStrategy=="Auto","the window closes to the tray and zapret chooses by itself");
        }

        static void WireGuardFile()
        {
            string secret=Key(),pub=Key(),good=Config(secret,pub);string Swap(string from,string to)=>good.Contains(from)?good.Replace(from,to):throw new ArgumentException(from);
            string Without(string name)=>Regex.Replace(good,$"(?m)^{name} = .*\n","");
            string interfacePart=good[..good.IndexOf("[Peer]",StringComparison.Ordinal)],peerPart=good[interfacePart.Length..];
            var v=VpnConfig.Parse(good);
            Check((v.Endpoint,v.Port,v.PrivateKey,v.PublicKey,v.Mtu,v.KeepAlive,v.HasV6)==("198.51.100.10",51820,secret,pub,1380,25,false)&&v.Address.SequenceEqual(["10.77.42.2/32"])&&
                good.Contains("PresharedKey = "+v.Psk),"a client file is read completely");
            foreach(var (label,text) in new[]{("no Interface",peerPart),("no Peer",interfacePart),("two Peers",good+"\n"+peerPart),("two Interfaces",interfacePart+good),("an empty file",""),
                ("only IPv6",Swap("10.77.42.2/32","fd00::2/128")),("no address",Without("Address")),("a wrong address",Swap("10.77.42.2/32","10.77.42.300/32")),
                ("no private key",Without("PrivateKey")),("no public key",Without("PublicKey")),("a short private key",Swap(secret,Convert.ToBase64String(new byte[31]))),
                    ("a long public key",Swap(pub,Convert.ToBase64String(new byte[33]))),("a key that is no Base64",Swap(secret,new string('!',44))),
                ("no Endpoint",Without("Endpoint")),("an Endpoint without a port",Swap(":51820","")),("port 0",Swap(":51820",":0")),("port 65536",Swap(":51820",":65536")),
                    ("no AllowedIPs",Without("AllowedIPs")),("only a part of the internet",Swap("0.0.0.0/0","10.0.0.0/8")),("only all of IPv6",Swap("0.0.0.0/0","::/0")),
                    ("AmneziaWG",Swap("MTU = 1380","Jc = 4\nJmin = 40\nJmax = 70")),
                ("PostUp",Swap("MTU = 1380","PostUp = calc.exe")),("PostDown",Swap("MTU = 1380","PostDown = calc.exe")),("PreUp",Swap("MTU = 1380","PreUp = calc.exe")),
                    ("PreDown",Swap("MTU = 1380","PreDown = calc.exe")),("postup in small letters",Swap("MTU = 1380","postup=calc.exe")),
                    ("PostUp in Peer",good+"PostUp = calc.exe\n")})Throws(()=>VpnConfig.Parse(text),"a WireGuard file is refused with "+label);
            foreach(var (label,text) in new[]{("port 1",Swap(":51820",":1")),("port 65535",Swap(":51820",":65535")),("a host name",Swap("198.51.100.10","vpn.example.org")),
                ("Windows line ends",good.Replace("\n","\r\n")),("IPv6 next to IPv4",Swap("0.0.0.0/0","0.0.0.0/0, ::/0").Replace("10.77.42.2/32","10.77.42.2/32, fd00::2/128")),
                ("no shared key",Without("PresharedKey"))}){string got="";try{got=VpnConfig.Parse(text).PrivateKey;}catch(InvalidDataException e){got=e.Message;}Check(got==secret,
                "a WireGuard file is accepted with "+label+(got==secret?"":": "+got));}
            // The rules of Moonlithe decide about DNS and ports, the file does not.
            string extra=Swap("MTU = 1380","MTU = 1380\nListenPort = 51999\nDNS = 9.9.9.9, corp.example");
            string Tunnel(string text)=>Routing.Build(EnginePlan.Create(new Profile{Default=Route.Vpn,Vpn=VpnConfig.Parse(text)}.Validated()).Tun,1111);
            Check(Tunnel(extra)==Tunnel(good)&&Tunnel(good).Contains("198.51.100.10"),"ListenPort and DNS of the file change nothing");
            Folder(folder=>{string file=Path.Combine(folder,"client.conf");File.WriteAllText(file,good);Check(VpnConfig.LoadFile(file).PublicKey==pub&&File.ReadAllText(file)==good,"importing leaves the original file in place");});
        }
    }
}
