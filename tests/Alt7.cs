using Moonlithe;

internal static partial class Tests
{
    static IEnumerable<(string,Profile)> Variants()
    {
        foreach(var service in new[]{"Both","YouTube","Discord"})
        {
            var p=Settings.Factory().Profile();
            if(service!="Both")foreach(var r in p.Rules.Where(x=>x.Name!=service))r.Mode=Route.Direct;
            yield return (service,p);
        }
        var mixed=Settings.Factory().Profile();
        mixed.Rules.Add(Rule.Create("nested","studio.youtube.com,cdn.discordapp.net",Route.Direct));
        mixed.Rules.Add(Rule.Create("nested again","media.studio.youtube.com",Route.Dpi));
        mixed.Rules.Add(Rule.Create("app","zen.exe,example.com,192.0.2.1",Route.Dpi));
        mixed.Rules.Add(Rule.Create("vpn","mail.example.com",Route.Vpn));
        yield return ("Mixed",mixed);
    }

    static async Task Alt7Parse()
    {
        var defaults=Settings.Factory().Profile();
        defaults.OriginalZapret=true;
        foreach(var name in Strategies.Names)
        {
            defaults.DpiStrategy=name;
            await Zapret.Validate(EnginePlan.Create(defaults));
            Check(true,"upstream "+name);
        }
        defaults.OriginalZapret=false;
        defaults.Rules[0].Strategy="ALT7";
        defaults.Rules[1].Strategy="FAKE TLS AUTO";
        await Zapret.Validate(EnginePlan.Create(defaults));
        foreach(var (name,p) in Variants())
        {
            foreach(var strategy in Strategies.Names)
            {
                p.DpiStrategy=strategy;
                await Zapret.Validate(EnginePlan.Create(p));
                Check(true,"winws2 loaded Lua (interception off): "+name+" "+strategy);
            }
        }
    }

    static async Task CheckServices()
    {
        var result=await ServiceProbe.Run();
        foreach(var item in result)Console.WriteLine(item);
        Check(result.All(x=>x.Success),"Discord and YouTube endpoints");
    }

    // Explicit, standalone integration test. Never part of the automatic build.
    static async Task Live()
    {
        using var session=new Session();
        try
        {
            Check(!Zapret.IsRunning(),"no competing instance");
            var plans=Variants().Take(3).ToArray();
            foreach(var (name,p) in new[]{plans[0],plans[1],plans[2],plans[0]})
            {
                await session.Apply(p);
                Check(session.Healthy && session.NativePid>0 && !Zapret.IsRunning(session.NativePid),"isolated live ALT7 "+name);
                var result=await ServiceProbe.Run();
                foreach(var item in result)Console.WriteLine(item);
                Check(result.Where(x=>name=="Both"||x.Name.StartsWith(name)).All(x=>x.Success),"selected services "+name);
            }
        }
        finally {await session.Stop();}
        Check(!Zapret.IsRunning(),"no network child after stop");
    }
    static void Alt7Policy()
    {
        using var locked=new Zapret.Verified();
        Check(true,"verified full native runtime");
        foreach(var (name,p) in Variants())
        {
            var plan=EnginePlan.Create(p);
            var args=plan.NativeArgs;
            bool discord=name!="YouTube",youtube=name!="Discord";
            Check(plan.Native && plan.Tunnel==(name=="Mixed") && plan.Proxy==plan.Tunnel,"engine selection "+name);
            Check(args.Contains("--name=DiscordVoice")==discord && args[1].Contains("50000-50100")==discord,"voice only when selected "+name);
            Check(args.Contains("--filter-l7=discord,stun")==discord && args.Contains("--payload=discord_ip_discovery,stun")==discord,"Discord discovery and STUN "+name);
            Check(args.Contains("--name=DiscordMedia")==discord && args.Any(x=>x.Contains("stable.dl2.discordapp.net"))==discord,"media and updates "+name);
            Check(args.Contains("--name=GooglevideoWS")==youtube && args.Contains("--wf-tcp-empty=1")==youtube,"YouTube WS "+name);
            Check(!args.Any(x=>x.Contains("Telegram")||x.Contains("steam")||x.Contains("chatgpt")),"other targets omitted "+name);
            Check(!args.Any(x=>x.Contains(".bat")||x.Contains("://")||x.Contains(" ")), "no shell script or arbitrary strings "+name);
            if(name=="Mixed")
            {
                Check(args.Any(x=>x.StartsWith("--hostlist-exclude-domains=")&&x.Contains("studio.youtube.com")),"nested direct exclusion");
                Check(args.Any(x=>x.StartsWith("--hostlist-exclude-domains=")&&x.Contains("mail.example.com")),"nested VPN exclusion");
                Check(plan.Tun.Preview("mail.example.com","zen.exe").Mode==Route.Vpn && plan.Tun.Preview("","zen.exe").Mode==Route.Dpi,"app and VPN retained");
            }
        }
        var standard=Settings.Factory().Profile();
        standard.AlternateDpi=true;
        Check(EnginePlan.Create(standard) is {Native:false,Proxy:true,Tunnel:true},"optional legacy engine");
        standard.AlternateDpi=false;
        foreach(var r in standard.Rules)r.Mode=Route.Direct;
        Check(EnginePlan.Create(standard) is {Native:false,Tunnel:false},"all direct launches nothing");
        standard.Rules[1].Mode=Route.Vpn;
        Check(EnginePlan.Create(standard) is {Native:false,Proxy:false,Tunnel:true},"VPN without native filter");
        var old=new Settings{Rules=[Rule.Create("Discord","Discord.exe,discord.com,discord.gg,discordapp.com,discordapp.net,discord.media,discordcdn.com,discordstatus.com",Route.Vpn),
            Rule.Create("Exception","discord.app",Route.Direct),Rule.Create("YouTube","www.youtube.com",Route.Direct)]};
        old.UpgradePresets();
        var upgraded=old.Profile();
        Check(upgraded.Preview("dis.gd","").Mode==Route.Vpn && upgraded.Preview("discord.app","").Mode==Route.Direct,"upgrade respects existing modes and exceptions");
        Check(upgraded.Rules[2].Targets().Count()==1,"preserve user edits");
        Throws(()=>Rule.Create("recursion","winws2.exe",Route.Dpi),"protect winws process");
    }
}
