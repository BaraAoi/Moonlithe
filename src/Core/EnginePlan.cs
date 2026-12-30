namespace Moonlithe;

// Keep the local domain filters independent of the TUN. Only the worker converts
// these typed, revalidated rules into the command line of the privileged child.
internal sealed record EnginePlan(Profile Tun, string[] NativeArgs)
{
    internal bool Native => NativeArgs.Length!=0;
    internal bool Proxy => Tun.Uses(Route.Dpi);
    internal bool Tunnel => Proxy || Tun.Uses(Route.Vpn);
    internal string Label => string.Join(" + ",new[]{Native?"ALT7":null,Proxy?"ByeDPI":null,
        Tun.Uses(Route.Vpn)?Tun.Vless!=null?"VLESS":Tun.Vpn!=null?"WireGuard":"VPN заблокирован":null}.OfType<string>());

    internal static EnginePlan Create(Profile source)
    {
        source.Validated();
        if(source.AlternateDpi || !source.Uses(Route.Dpi))return new(source,[]);
        var tun=new Profile {Default=source.Default,Vpn=source.Vpn,Vless=source.Vless};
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
            bool IsService(string name)=>discord && name.Equals("Discord.exe",StringComparison.OrdinalIgnoreCase);
            tun.Rules.Add(new Rule{Name=r.Name,Mode=Route.Direct,Domains=r.Domains,Apps=r.Apps.Where(IsService).ToArray()});
            var rest=r.Apps.Where(a=>!IsService(a)).ToArray();
            if(rest.Length!=0 || r.Addresses.Length!=0)
            {
                string name="app-"+tun.Rules.Count;
                while(source.Rules.Concat(tun.Rules).Any(x=>x.Name.Equals(name,StringComparison.OrdinalIgnoreCase))) name+="-";
                tun.Rules.Add(new Rule{Name=name,Mode=Route.Dpi,Apps=rest,Addresses=r.Addresses});
            }
        }
        if(listed.Count==0)return new(source,[]);
        var args=Alt7Arguments(source,listed,voice);
        if(args.Sum(s=>s.Length+3)>30000)throw new InvalidDataException("Список доменов слишком длинный для ALT7. Сократи его или выбери ByeDPI в настройках.");
        return new(tun.Validated(),args);
    }

    // Adapted from Flowseal general (ALT7), release 2.0.0, YouTube WS mode ws-disorder.
    // No blanket IP/game profile. Include only requested domains, and make exceptions
    // for more specific direct / VPN rules, including re-enabled grandchildren.
    static string[] Alt7Arguments(Profile p,List<string> selected,bool voice)
    {
        const string voicePorts="19294-19344,50000-50100";
        const string mediaPorts="2053,2083,2087,2096,8443";
        const string split="--lua-desync=multisplit:pos=2,sld+2,midsld+2,endhost-3:seqovl=600:seqovl_pattern=tls_google3";
        const string tls="--payload=tls_client_hello";
        static bool Within(string d,string suffix)=>d==suffix || d.EndsWith("."+suffix,StringComparison.Ordinal);
        bool Included(string d)=>selected.Any(s=>Within(d,s)) && p.Preview(d,"").Mode==Route.Dpi;
        var google=Settings.YouTube.Split(',');
        const string update="stable.dl2.discordapp.net";
        string[] media=[..selected.Where(d=>Within(d,"discord.media"))];
        if(Included("discord.media"))media=["discord.media"];
        var youtube=selected.Where(d=>google.Any(g=>Within(d,g))).ToList();
        if(Included(update))youtube.Add(update);
        bool ws=Included("googlevideo.com");
        var other=selected.Except(youtube).ToArray();
        List<string> args=["--wf-tcp-out=80,443"+(media.Length==0?"":","+mediaPorts),
            "--wf-udp-out=443"+(voice?","+voicePorts:"")];
        if(ws)args.AddRange(["--wf-tcp-empty=1","--ipcache-hostname=1",
            "--lua-init=@..\\lua\\wssize-compensate.lua","--lua-init=@..\\lua\\wssize-retry.lua"]);
        args.AddRange(["--lua-init=@..\\lua\\blobs.lua","--lua-init=@..\\lua\\zapret-lib.lua",
            "--lua-init=@..\\lua\\zapret-antidpi.lua","--lua-init=@..\\lua\\quic-upgrade.lua"]);
        var exceptions=p.Domains().Where(x=>x.Rule.Mode!=Route.Dpi).Select(x=>x.Domain).ToArray();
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
        Add("DomainQUIC","--filter-udp=443",selected,"--payload=quic_initial",
            "--lua-desync=fake:blob=quic_google:repeats=6","--lua-desync=quic_upgrade");
        // Generic STUN can use these ports too. Only touch Discord IP discovery.
        if(voice)args.AddRange(["--name=DiscordVoice","--filter-udp="+voicePorts,"--filter-l7=discord",
            "--ipset-exclude=..\\lists\\ipset-exclude.txt","--payload=discord_ip_discovery",
            "--lua-desync=fake:blob=ACTIVE_DISCORD:repeats=6","--new"]);
        Add("DiscordMedia","--filter-tcp="+mediaPorts,media,tls,split);
        Add("Youtube","--filter-tcp=443",youtube,tls,split+":ip_id=zero");
        Add("DomainTLS","--filter-tcp=80,443",other,"--payload=tls_client_hello,http_req",split);
        args.RemoveAt(args.Count-1); // no empty trailing profile
        return args.ToArray();
    }
}
