using Moonlithe;
using System.Text.Json;

internal static partial class Tests
{
    static async Task StrategyPolicy()
    {
        var p=Settings.Factory().Profile();
        var all=ServiceProbe.ForProfile(p);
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
        var failed=await DpiSelection.Run(all,Activate,NoService,(_,_,_,_,_)=>{},CancellationToken.None);
        Check(failed.Winner.Services==0 && failed.Trials.Length==24,"thumbnail alone cannot approve a strategy, report retained");
        using var cts=new CancellationTokenSource();
        changes.Clear();
        try {await DpiSelection.Run(all,Activate,Measure,(_,_,_,_,_)=>cts.Cancel(),cts.Token);throw new Exception("Did not cancel");}
        catch(OperationCanceledException){Check(changes.Count==0,"cancellation stops before next activation");}
    }
}
