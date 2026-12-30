using Moonlithe;

internal static partial class Tests
{
    static async Task ModuleSwitch()
    {
        var board=new Switchboard();
        var nodes=Demo().Nodes;
        var profile=new Profile{Vless=nodes[0],Rules=[Rule.Create("App","example.exe",Route.Vpn),Rule.Create("Web","example.org",Route.Vpn)]};
        profile.Rules[0].ServerId=Profile.NodeKey(nodes[1]);
        profile.ResolvePins(nodes);
        foreach(var n in nodes)profile.Pins[Profile.NodeKey(n)]=n;
        int port=Engines.FreePort();
        var a=Routing.Build(profile,0,port,board);
        profile.Rules[0].Mode=Route.Direct;
        var b=Routing.Build(profile,0,port,board);
        Check(Switchboard.Compatible(a,b),"switch app without restart");
        await Engines.Check(a);
        using var core=await Engines.StartCore(a);
        await Task.Delay(350);
        int pid=core.Process.Id;
        await board.Apply(a,b);
        await board.Apply(b,a);
        Check(!core.Exited && core.Process.Id==pid,"two authenticated switches with same process");
        int primary=Engines.FreePort(),gentle=Engines.FreePort(),listen=Engines.FreePort();
        using var dpi=await Engines.StartProxy(primary,false);
        using var soft=await Engines.StartProxy(gentle,true);
        var second=new Switchboard();
        string Build()=>Routing.Build(profile,primary,listen,second,gentle);
        var original=Build();
        await Engines.Check(original);
        using var router=await Engines.StartCore(original);
        await Task.Delay(350);
        var old=original;
        async Task Apply()
        {
            var next=Build();
            Check(next!=old && Switchboard.Compatible(old,next),"compatible module change");
            await second.Apply(old,next);
            old=next;
        }
        profile.Rules[0].Mode=Route.Dpi;await Apply();
        profile.Rules[0].GentleDpi=true;await Apply();
        profile.Rules[0].Mode=Route.Vpn;await Apply();
        profile.Rules[1].Mode=Route.Direct;await Apply();
        profile.Rules[1].Mode=Route.Vpn;await Apply();
        profile.Vless=nodes[1];await Apply();
        Check(!router.Exited,"app, domain, DPI profile and server changes keep sing-box alive");
        var current=Settings.Factory().Profile();
        current.Vless=nodes[0];
        current.Rules.Last().Mode=Route.Vpn;
        var mixed=Rule.Create("Player","player.exe,player.example.org",Route.Vpn);
        current.Rules.Add(mixed);
        string Tun()=>Routing.Build(EnginePlan.Create(current).Tun,primary,board:second,gentlePort:gentle);
        var before=Tun();
        current.Rules[^1].Mode=Route.Dpi;
        current.Rules[1].Mode=Route.Vpn;
        var after=Tun();
        await Engines.Check(after);
        Check(Switchboard.Compatible(before,after),"Discord and mixed domain+app preserve VLESS tunnel shape");
    }
}
