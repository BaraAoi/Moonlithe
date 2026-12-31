namespace Moonlithe;

// Keep the local domain filters independent of the TUN. Only the worker converts
// these typed, revalidated rules into the command line of the privileged child.
internal sealed record EnginePlan(Profile Tun, string[] NativeArgs, string? StrategyName=null)
{
    internal bool Native => NativeArgs.Length!=0;
    internal bool Proxy => Tun.Uses(Route.Dpi);
    internal bool Tunnel => Proxy || Tun.Uses(Route.Vpn);
    internal string Label => string.Join(" + ",new[]{StrategyName,Proxy?"ByeDPI":null,
        Tun.Uses(Route.Vpn)?Tun.Node!=null?Tun.Node.Protocol:Tun.Vpn!=null?"WireGuard":"VPN заблокирован":null}.OfType<string>());

    internal static EnginePlan Create(Profile source)
    {
        source.Validated();
        if(source.AlternateDpi || !source.Uses(Route.Dpi))return new(source,[]);
        var tun=new Profile {Default=source.Default,Vpn=source.Vpn,Node=source.Node,Pins=source.Pins};
        var listed=new List<string>();
        bool voice=false;
        foreach(var r in source.Rules)
        {
            if(r.Mode!=Route.Dpi || r.Domains.Length==0){tun.Rules.Add(r);continue;}
            listed.AddRange(r.Domains);
            // The Discord preset denotes its public endpoints and voice protocols.
            // winws2 in this release cannot match arbitrary Windows process names.
            bool discord=r.Domains.Contains("discord.com") && r.Apps.Contains("Discord.exe",StringComparer.OrdinalIgnoreCase);
            voice|=discord;
            // A live selector can route the web part to winws2 and the
            // executable remainder to ByeDPI without splitting the rule.
            if(source.Node!=null && !discord && (r.Apps.Length>0 || r.Addresses.Length>0))
            {
                tun.Rules.Add(r);continue;
            }
            bool IsService(string name)=>discord && name.Equals("Discord.exe",StringComparison.OrdinalIgnoreCase);
            tun.Rules.Add(new Rule{Name=r.Name,Mode=Route.Direct,Domains=r.Domains,Apps=r.Apps.Where(IsService).ToArray()});
            var rest=r.Apps.Where(a=>!IsService(a)).ToArray();
            if(rest.Length!=0 || r.Addresses.Length!=0)
            {
                string name="app-"+tun.Rules.Count;
                while(source.Rules.Concat(tun.Rules).Any(x=>x.Name.Equals(name,StringComparison.OrdinalIgnoreCase))) name+="-";
                tun.Rules.Add(new Rule{Name=name,Mode=Route.Dpi,Apps=rest,Addresses=r.Addresses,GentleDpi=r.GentleDpi});
            }
        }
        if(listed.Count==0)return new(source,[]);
        var strategy=Strategies.Get(source.DpiStrategy);
        var args=source.OriginalZapret?Strategies.Original(strategy.Name):Scoped(source,listed,voice,strategy);
        if(args.Sum(s=>s.Length+3)>30000)throw new InvalidDataException("Список доменов слишком длинный для zapret. Сократи его или выбери ByeDPI в настройках.");
        return new(tun.Validated(),args,strategy.Name);
    }

    static string[] Scoped(Profile p,List<string> listed,bool voice,Strategy fallback)
    {
        var groups=p.Rules.Where(r=>r.Mode==Route.Dpi && r.Domains.Length>0)
            .GroupBy(r=>r.Strategy==Strategies.Auto?fallback.Name:r.Strategy).ToArray();
        if(groups.Length==1)return Arguments(p,listed,voice,Strategies.Get(groups[0].Key));
        var header=Arguments(p,listed,voice,fallback).TakeWhile(a=>!a.StartsWith("--name=")).Where(a=>!a.StartsWith("--blob=")).ToList();
        List<string> blocks=[];
        foreach(var group in groups.OrderByDescending(g=>g.SelectMany(r=>r.Domains).Max(x=>x.Length)))
        {
            var strategy=Strategies.Get(group.Key);
            var targets=group.SelectMany(r=>r.Domains).ToList();
            var parts=Arguments(p,targets,voice && targets.Contains("discord.com"),strategy);
            foreach(var option in parts.TakeWhile(x=>!x.StartsWith("--name=")))
                if(!option.StartsWith("--wf-tcp-out=") && !option.StartsWith("--wf-udp-out=") && !option.StartsWith("--blob=") && !header.Contains(option))
                    header.Add(option);
            if(strategy.Zero!=null)header.Add("--blob=z"+blocks.Count+":"+strategy.Zero);
            var suffix=blocks.Count;
            if(blocks.Count!=0)blocks.Add("--new");
            blocks.AddRange(parts.SkipWhile(a=>!a.StartsWith("--name=")).Select(a=>a.StartsWith("--lua-desync=")?
                a.Replace("=zero4","=z"+suffix):a));
        }
        return [..header,..blocks];
    }

    // Flowseal 2.0.0. Keep YouTube WS on the baseline and the previously shipped
    // ALT7. On the other strategies let the actual Google Video/TLS actions run.
    // No blanket IP/game profile. Include only requested domains, and make exceptions
    // for more specific direct / VPN rules, including re-enabled grandchildren.
    static string[] Arguments(Profile p,List<string> selected,bool voice,Strategy s)
    {
        const string voicePorts="19294-19344,50000-50100";
        const string mediaPorts="2053,2083,2087,2096,8443";
        const string tls="--payload=tls_client_hello";
        static bool Within(string d,string suffix)=>d==suffix || d.EndsWith("."+suffix,StringComparison.Ordinal);
        bool Included(string d)=>selected.Any(s=>Within(d,s)) && p.Preview(d,"").Mode==Route.Dpi;
        var google=Settings.YouTube.Split(',');
        const string update="stable.dl2.discordapp.net";
        string[] media=[..selected.Where(d=>Within(d,"discord.media"))];
        if(Included("discord.media"))media=["discord.media"];
        var youtube=selected.Where(d=>google.Any(g=>Within(d,g))).ToList();
        if(Included(update))youtube.Add(update);
        bool ws=Included("googlevideo.com") && s.Name is "GENERAL" or Strategies.Initial;
        var video=youtube.Where(d=>Within(d,"googlevideo.com")).ToArray();
        var other=s.Youtube==null?selected.ToArray():selected.Except(youtube).ToArray();
        List<string> args=["--wf-tcp-out=80,443"+(media.Length==0?"":","+mediaPorts),
            "--wf-udp-out=443"+(voice?","+voicePorts:"")];
        if(s.Zero!=null)args.Add("--blob=zero4:"+s.Zero);
        if(s.Name=="ALT5")args.AddRange(["--ipcache-hostname=1","--ipcache-lifetime=86400"]);
        if(ws)args.AddRange(["--wf-tcp-empty=1","--ipcache-hostname=1",
            "--lua-init=@..\\lua\\wssize-compensate.lua","--lua-init=@..\\lua\\wssize-retry.lua"]);
        args.AddRange(["--lua-init=@..\\lua\\blobs.lua","--lua-init=@..\\lua\\zapret-lib.lua",
            "--lua-init=@..\\lua\\zapret-antidpi.lua","--lua-init=@..\\lua\\quic-upgrade.lua"]);
        var exceptions=p.Domains().Where(x=>x.Rule.Mode!=Route.Dpi || !selected.Contains(x.Domain)).Select(x=>x.Domain).ToArray();
        void Add(string name,string filter,IEnumerable<string> targets,params string[] actions)
        {
            // Targets with different exclusion sets must use separate profiles.
            foreach(var group in targets.Distinct().OrderByDescending(x=>x.Length)
                .GroupBy(d=>string.Join(',',exceptions.Where(ex=>Within(ex,d)))))
            {
                args.AddRange(["--name="+name,filter,"--ipset-exclude=..\\lists\\ipset-exclude.txt",
                    "--hostlist-domains="+string.Join(',',group)]);
                if(group.Key!="")args.Add("--hostlist-exclude-domains="+group.Key);
                args.AddRange(actions);
                args.Add("--new");
            }
        }
        if(ws)Add("GooglevideoWS","--filter-tcp=443",["googlevideo.com"],"--payload=all","--in-range=-s1",
            "--lua-desync=wssize_first_retry","--lua-desync=wssize_compensate","--in-range=x",
            "--lua-desync=wssize:wsize=1:scale=1",tls,"--lua-desync=multidisorder:pos=1,midsld-1:ip_id=zero");
        Add("DomainQUIC","--filter-udp=443",selected,s.DomainQuic);
        if(voice)args.AddRange(["--name=DiscordVoice","--filter-udp="+voicePorts,
            p.VoiceStun?"--filter-l7=discord,stun":"--filter-l7=discord",
            "--ipset-exclude=..\\lists\\ipset-exclude.txt",..s.Voice(p.VoiceStun),"--new"]);
        Add("DiscordMedia","--filter-tcp="+mediaPorts,media,s.DiscordMedia??s.DomainTLS);
        if(s.Googlevideo!=null)Add("Googlevideo","--filter-tcp=443",video,s.Googlevideo);
        if(s.Youtube!=null)Add("Youtube","--filter-tcp=443",youtube,s.Youtube);
        Add("DomainTLS","--filter-tcp=80,443",other,s.DomainTLS);
        args.RemoveAt(args.Count-1); // no empty trailing profile
        return args.ToArray();
    }
}
