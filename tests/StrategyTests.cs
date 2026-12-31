using Moonlithe;
using System.Text.Json;
using System.IO;

internal static partial class Tests
{
    static async Task StrategyPolicy()
    {
        var p=Settings.Factory().Profile();
        await RtcTests(p);
        var modules=Settings.Factory().Profile();
        var mediaPlan=Settings.Factory().Profile();
        mediaPlan.Rules[1].Domains=mediaPlan.Rules[1].Domains.Where(d=>d!="discord.media").ToArray();
        mediaPlan.Rules.Add(Rule.Create("Media","discord.media",Route.Vpn));
        mediaPlan.Rules.Add(Rule.Create("Other","other.exe",Route.Vpn));
        MainWindow.AssignMedia(mediaPlan);
        Check(mediaPlan.Preview("node.discord.media","Discord.exe").Mode==Route.Dpi && mediaPlan.Preview("","other.exe").Mode==Route.Vpn &&
            EnginePlan.Create(mediaPlan).NativeArgs.Contains("--name=DiscordMedia"),"media handover keeps unrelated VPN");
        foreach(var name in Strategies.Names)
        {
            modules.OriginalZapret=true;modules.DpiStrategy=name;
            var args=EnginePlan.Create(modules).NativeArgs;
            Check(args.Any(x=>x.Contains("ipset-all")) && args.Any(x=>x.Contains("GameFilter")) && !args.Any(x=>x.Contains('%')||x.Contains(".bat")), "full "+name);
        }
        modules.OriginalZapret=false;
        modules.Rules[0].Strategy="ALT7";modules.Rules[1].Strategy="FAKE TLS AUTO";
        var mixed=EnginePlan.Create(modules).NativeArgs;
        Check(mixed.Contains("--name=GooglevideoWS") && mixed.Contains("--name=DiscordVoice") && !mixed.Any(x=>x.Contains("ipset-all")), "split zapret policies");
        var nodes=Demo().Nodes;
        var sites=new Profile{Rules=MainWindow.BrowserRules()}.Validated();
        Check(sites.Preview("www.anantagame.com","msedge.exe").Mode==Route.Vpn &&
            sites.Preview("ya.ru","msedge.exe").Mode==Route.Vpn && sites.Preview("notya.ru","msedge.exe").Mode==Route.Direct,
            "Edge templates remain scoped to the requested sites");
        Check(SiteCheck.IsChallenge("Вы не робот?","https://ya.ru/") &&
            !SiteCheck.IsChallenge("Yandex","https://yandex.ru/search/?text=captcha"),"recognize challenge pages in Edge");
        var proxy=EdgeSites.Config(Two().Choose(),Engines.FreePort());
        await Engines.Check(proxy);
        using(var parsed=JsonDocument.Parse(proxy))
        {
            var root=parsed.RootElement;
            var rules=root.GetProperty("route").GetProperty("rules");
            Check(root.GetProperty("inbounds")[0].GetProperty("listen").GetString()=="127.0.0.1" &&
                rules.GetArrayLength()==2 && rules[1].GetProperty("action").GetString()=="reject","Edge uses isolated loopback and rejects unrelated domains");
        }
        modules.Node=nodes[0];
        var first=Rule.Create("App one","editor.exe",Route.Vpn);
        var second=Rule.Create("App two","browser.exe,example.org",Route.Vpn);
        first.ServerId=Profile.NodeKey(nodes[0]);second.ServerId=Profile.NodeKey(nodes[1]);
        modules.Rules.AddRange([first,second]);
        modules.ResolvePins(nodes);
        var cfg=Routing.Build(EnginePlan.Create(modules).Tun,0);
        Check(cfg.Contains("v"+first.ServerId) && cfg.Contains("dns-v"+second.ServerId),"independent nodes with matching domain DNS");
        Throws(()=>modules.ResolvePins([]),"missing assigned node cannot silently change route");
        var listed=Catalog.Services.SelectMany(s=>s.All.Split(',')).ToArray();
        Check(listed.Length==listed.Distinct(StringComparer.OrdinalIgnoreCase).Count(),"no address is in the catalog twice");
        Check(Catalog.Services.Select(s=>s.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()==Catalog.Services.Count(),"names of services differ");
        // The whole catalog fits into one profile.
        new Profile{Rules=Catalog.Services.Select(s=>Rule.Create(s.Name,s.All,Route.Direct)).ToList()}.Validated();
        foreach(var site in Catalog.Services)
        {
            var made=Rule.Create(site.Name,site.Sites,Route.Dpi);
            Check(made.Apps.Length==0 && made.Domains.Length==site.Sites.Split(',').Length,"addresses of "+site.Name);
        }
        foreach(var bundle in Catalog.Services.Where(s=>s.Programs!=""))
        {
            var sampleRule=Rule.Create(bundle.Name,bundle.All,Route.Dpi);
            sampleRule.Strategy="ALT7";
            var samplePlan=EnginePlan.Create(new Profile{Rules=[sampleRule]});
            Check(sampleRule.Apps.Length>0 && samplePlan.Native && samplePlan.NativeArgs.Any(s=>s.StartsWith("--hostlist-domains=")),
                "application + native domains "+bundle.Name);
        }
        var all=ServiceProbe.ForProfile(p);
        var yt=all.Where(t=>!t.Discord).ToArray();
        var flaky=new DpiSample("ALT7",yt,yt.Select(t=>new ProbeResult(t.Name,t.Format!="204","",1)).ToArray());
        Check(flaky.Passed>0 && flaky.Services==0,"YouTube HTML without a working connectivity check is insufficient");
        Check(all.Length==8 && all.Any(t=>t.Format=="page") && all.Any(t=>t.Uri.Host=="redirector.googlevideo.com"),"real page and media route included");
        var request=new byte[20];
        request[1]=1;
        var response=request.ToArray();
        response[0]=1;
        Check(ServiceProbe.StunReply(request,response),"STUN transaction matched");
        response[19]=12;
        Check(!ServiceProbe.StunReply(request,response) && !ServiceProbe.StunReply(request,[]),"unrelated or short UDP rejected");
        p.Default=Route.Vpn;
        Check(!ServiceProbe.ForProfile(p).Any(t=>t.Format=="stun"),"no automatic STUN probe via VPN");
        p.Default=Route.Direct;
        Check(Strategies.Names.Distinct().Count()==24 && Strategies.Names[0]=="ALT7","24 named strategies, previously working first");
        Check(Zapret.TunnelExclusion(14)=="--wf-raw-filter=ifIdx!=14","skip own TUN on native filter");
        var commands=new HashSet<string>();
        foreach(var name in Strategies.Names)
        {
            p.DpiStrategy=name;
            var plan=EnginePlan.Create(p);
            commands.Add(string.Join(" ",plan.NativeArgs));
            Check(plan.Label==name && plan.Native && !plan.Tunnel && plan.NativeArgs.Contains("--name=DiscordVoice")
                && plan.NativeArgs.Contains("--filter-l7=discord,stun") && !plan.NativeArgs.Any(s=>s.Contains("unknown")||s.Contains("ipset-all")||s.Contains(".bat")||s.Contains('%'))
                && plan.NativeArgs.All(s=>s.StartsWith("--")&&!s.Contains(' ')),name+" scoped actions only");
            foreach(var (variant,profile) in Variants())
            {
                profile.DpiStrategy=name;
                profile.VoiceStun=false;
                var args=EnginePlan.Create(profile).NativeArgs;
                bool voice=variant!="YouTube",youtube=variant!="Discord";
                Check(args.Contains("--filter-l7=discord")==voice && !args.Contains("--payload=stun")
                    && !args.Contains("--payload=discord_ip_discovery,stun")
                    && args.Any(s=>s.Contains("discord.media"))==voice && args.Any(s=>s.Contains("youtube.com"))==youtube
                    && (variant!="Mixed" || args.Any(s=>s.StartsWith("--hostlist-exclude-domains=")&&s.Contains("studio.youtube.com"))),"scope "+name+" "+variant);
            }
        }
        Check(commands.Count>=20,"distinct scoped strategies");
        Check(ServiceProbe.ForProfile(p).Length==0,"manual choice skips probing");
        p.DpiStrategy="ALT7 --lua-init=bad";
        Throws(()=>EnginePlan.Create(p),"worker rejects untrusted strategy text");
        p.DpiStrategy=Strategies.Auto;
        p.AlternateDpi=true;
        Check(ServiceProbe.ForProfile(p).Length==0,"no probes in ByeDPI mode");
        p.AlternateDpi=false;
        p.Rules[0].Mode=Route.Vpn;
        p.Rules.Add(Rule.Create("exception","updates.discord.com",Route.Direct));
        var dc=ServiceProbe.ForProfile(p);
        Check(dc.Length==3 && dc.All(t=>t.Discord && t.Format!="updates"),"skip VPN and direct including subdomains");
        p.Rules[1].Mode=Route.Direct;
        p.Default=Route.Dpi;
        Check(ServiceProbe.ForProfile(p).Length==0,"no default route probes");
        var restored=JsonSerializer.Deserialize<Settings>("{}")!;
        Check(restored.DpiStrategy==Strategies.Auto && restored.VoiceStun,"upgrade old preferences");

        string active="";
        List<string> changes=[];
        Task Activate(string name){changes.Add(name);active=name;return Task.CompletedTask;}
        int count=0;
        Task<ProbeResult[]> Measure(ServiceTest[] targets,TimeSpan timeout,CancellationToken cancel)
        {
            count++;
            bool finalist=targets.Length==all.Length;
            int latency=active switch {"GENERAL"=>30,"ALT7"=>60,"ALT2"=>70,"ALT3"=>1,_=>120};
            return Task.FromResult(targets.Select(t=>new ProbeResult(t.Name,
                !(active=="ALT3" && t.Format=="page" || active=="GENERAL" && finalist && t.Format=="socket"),"",latency)).ToArray());
        }
        var result=await DpiSelection.Run(all,Activate,Measure,(_,_,_,_,_)=>{},CancellationToken.None);
        Check(count==27 && changes.Take(24).SequenceEqual(Strategies.Names) && result.Confirmations.Length==3,"each strategy plus three repeat tests");
        Check(result.Winner.Strategy=="ALT7" && active=="ALT7" && result.Winner.Latency==60,"main page and gateway ahead of latency, winner reactivated");
        Check(result.Trials.All(r=>r.Tests.Length==5) && result.Confirmations.All(r=>r.Tests.Length==8),"full verification for finalists");
        Task<ProbeResult[]> NoService(ServiceTest[] targets,TimeSpan timeout,CancellationToken token)
            =>Task.FromResult(targets.Select(t=>new ProbeResult(t.Name,t.Format=="image","",1)).ToArray());
        var shortRun=await DpiSelection.Run(all,Activate,Measure,(_,_,_,_,_)=>{},CancellationToken.None,result.Preferred);
        Check(shortRun.Trials.Length==0 && shortRun.Confirmations.Length==3 && shortRun.Winner.Strategy=="ALT7","priority strategies skip full sweep");
        var failed=await DpiSelection.Run(all,Activate,NoService,(_,_,_,_,_)=>{},CancellationToken.None,result.Preferred);
        Check(failed.Winner.Services==0 && failed.Trials.Length==24,"thumbnail alone cannot approve a strategy, report retained");
        using var cts=new CancellationTokenSource();
        changes.Clear();
        try {await DpiSelection.Run(all,Activate,Measure,(_,_,_,_,_)=>cts.Cancel(),cts.Token);throw new Exception("Did not cancel");}
        catch(OperationCanceledException){Check(changes.Count==0,"cancellation stops before next activation");}
    }

    static async Task RtcTests(Profile p)
    {
        var time=new DateTime(2026,1,1,12,0,0);
        const string prefix="[2026-01-01 11:59:49.211] [info]  ";
        const string entry=prefix+"[RTCControlSocket(default)] [CONNECT] wss://voice-123.discord.media:2096/";
        const string state=prefix+"[RTCConnection(12, default)] RTC connection state: ";
        DiscordRtc Read(string s)=>DiscordRtc.Parse(new StringReader(s),time);
        var rtc=Read(entry+"\n"+prefix+"[RTCControlSocket(default)] [WS CLOSED] (clean: false, code: 0)");
        Check(rtc.Failed && !rtc.Connected && rtc.Endpoint?.Port==2096,"real client socket failure is separate from network tests");
        Check(!Read(entry).Connected && Read(entry+"\n"+state+"RTC_CONNECTING => RTC_CONNECTED").Connected,"only explicit voice connection confirms RTC");
        Check(!Read(entry+"\n"+state.Replace("default","stream")+"RTC_CONNECTING => RTC_CONNECTED").Connected,"ignore streaming sockets");
        Check(Read(entry+"\n"+state+"RTC_CONNECTED => DISCONNECTED").State=="DISCONNECTED","leaving channel clears success");
        Check(DiscordRtc.Parse(new StringReader(entry),time.AddHours(3)).Endpoint==null,"expire old voice endpoints");
        foreach(var invalid in new[]{"localhost:2096","voice-123.discord.media.example.com:2096","voice-123.discord.media:80",
            "user@voice-123.discord.media:2096","127.0.0.1:2096","abc.discord.media:2096/foo"})
            Check(Read(entry.Replace("voice-123.discord.media:2096",invalid)).Endpoint==null,"reject untrusted voice address "+invalid);
        var tests=ServiceProbe.ForProfile(p,rtc);
        Check(tests.Count(t=>t.Format=="rtc")==1,"specific RTC address in automatic checks");
        var different=Settings.Factory().Profile();
        different.Rules.Add(Rule.Create("media exception","voice-123.discord.media",Route.Vpn));
        Check(ServiceProbe.ForProfile(different,rtc).All(t=>t.Format!="rtc"),"respect explicit RTC route exception");
        different.Rules[1].Mode=Route.Direct;
        Check(ServiceProbe.ForProfile(different,rtc).All(t=>!t.Discord),"skip voice for direct Discord rule");
        string active="";
        Task Activate(string s){active=s;return Task.CompletedTask;}
        Task<ProbeResult[]> Measure(ServiceTest[] list,TimeSpan _,CancellationToken cancel)
            =>Task.FromResult(list.Select(t=>new ProbeResult(t.Name,t.Format!="rtc" || active=="ALT7","",active=="ALT7"?900:5)).ToArray());
        var result=await DpiSelection.Run(tests,Activate,Measure,(_,_,_,_,_)=>{},CancellationToken.None);
        Check(active=="ALT7" && result.Winner.VoicePassed && result.Trials.All(t=>t.VoiceTested),"voice gateway outweighs fast web responses on all profiles");
    }
}
