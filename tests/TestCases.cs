using Moonlithe;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

internal static partial class Tests
{
    static string Key()=>Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    static string Config(string secret,string pub,string endpoint="198.51.100.10") =>
        $"[Interface]\nAddress = 10.77.42.2/32\nPrivateKey = {secret}\nMTU = 1380\n\n[Peer]\nEndpoint = {endpoint}:51820\nPublicKey = {pub}\nPresharedKey = {Key()}\nAllowedIPs = 0.0.0.0/0\nPersistentKeepalive = 25\n";

    // JSON writes «+» as \u002B, and every second key has one: the plain search alone would miss it.
    static bool Holds(string text,string secret)=>text.Contains(secret)||text.Contains(System.Text.Json.JsonEncodedText.Encode(secret).ToString());

    static partial void Policy()
    {
        Isolation();
        if(Environment.GetCommandLineArgs().Contains("--known-bugs")){KnownBugs();return;}
        Alt7Policy();
        StrategyPolicy().GetAwaiter().GetResult();
        EnginePolicy().GetAwaiter().GetResult();
        Subscriptions();
        Found();
        var state=Settings.Factory();
        var p=state.Profile();
        Check(p.Preview("https://www.youtube.com/watch?v=1","").Mode==Route.Dpi,"service subdomain");
        Check(p.Preview("notyoutube.com","").Mode==Route.Direct,"suffix boundary");
        Check(p.Preview("example.com","Discord.EXE").Mode==Route.Dpi,"case-insensitive executable");
        p.Default=Route.Vpn;
        p.Rules.Add(Rule.Create("Исключения","studio.youtube.com\n*.пример.рф\n203.0.113.1",Route.Direct));
        p.Rules.Add(Rule.Create("Browser","my test.exe",Route.Vpn));
        p.Validated();
        Check(p.Preview("some.domain.org","").Mode==Route.Vpn,"default");
        Check(p.Preview("192.168.1.1","Discord.exe").Mode==Route.Direct,"LAN always direct");
        Check(p.Preview("STUDIO.YouTube.com.","discord.exe").Mode==Route.Direct,"specific domain before process");
        Check(p.Preview("chat.googlevideo.com","my test.exe").Mode==Route.Dpi,"domain overrides app");
        Check(p.Preview("www.пример.РФ","").Mode==Route.Direct,"international domain");
        Check(p.Preview("203.0.113.1","").Mode==Route.Direct,"exact IPv4");
        Check(p.Preview("","MY TEST.EXE").Mode==Route.Vpn,"exe with space");
        Throws(()=>Rule.Create("Bad","*.*",Route.Direct),"reject wildcard blanket");
        Throws(()=>Rule.Create("Bad","https://user:pass@bad.example",Route.Vpn),"reject user info");
        Throws(()=>Rule.Create("Bad","ciadpi.exe",Route.Vpn),"prevent proxy recursion");
        var dup=state.Profile();dup.Rules.Add(Rule.Create("copy","YOUTUBE.com",Route.Direct));
        Throws(()=>dup.Validated(),"duplicate target");
        var secret=Key();
        var text=Config(secret,Key());
        var server=VpnConfig.Parse(text);
        Check(server.Port==51820 && server.Address.Single()=="10.77.42.2/32","parse server client file");
        Throws(()=>VpnConfig.Parse(text+"PostUp = something\n"),"reject commands");
        Throws(()=>VpnConfig.Parse(text+"[Peer]\n"),"reject extra peer");
        Throws(()=>VpnConfig.Parse(text.Replace("0.0.0.0/0","10.0.0.0/8")),"reject private-only profiles");
        Throws(()=>VpnConfig.Parse(text.Replace(secret,"bad")),"reject invalid key");
        Check(!Holds(Routing.Build(p,30100),secret),"no credentials for missing server");
        using var missing=JsonDocument.Parse(Routing.Build(p,30100));
        var decisions=missing.RootElement.GetProperty("route").GetProperty("rules").EnumerateArray().ToArray();
        Check(decisions[^1].GetProperty("action").GetString()=="reject","VPN does not become direct without a profile");
        foreach(string net in new[]{"tcp","udp"})foreach(string ip in new[]{BlindRoutes.Outside,BlindRoutes.Outside6})
            Check(BlindRoutes.WayOf(p,new("some.domain.org",ip,BlindRoutes.OtherExe,net))=="reject" && BlindRoutes.WayOf(p,new("",ip,@"C:\folder\My TEST.exe",net))=="reject","a site and a program for VPN are blocked without a profile: "+net+" "+ip);
        Check(decisions.Any(x=>x.TryGetProperty("process_path_regex",out var a)&&Regex.IsMatch(@"C:\folder\My TEST.exe",a[0].GetString()!)),"Windows process regex");
        p.Vpn=server;
        using var valid=JsonDocument.Parse(Routing.Build(p,30100));
        Check(Holds(Routing.Build(p,30100),secret),"the same search finds the key where it has to be");
        var o=valid.RootElement;
        Check(o.GetProperty("inbounds")[0].GetProperty("type").GetString()=="tun","TUN config");
        Check(o.GetProperty("endpoints")[0].GetProperty("type").GetString()=="wireguard","WireGuard endpoint");
        Check(o.GetProperty("outbounds")[1].GetProperty("server").GetString()=="127.0.0.1","DPI proxy is loopback-only");
        state.Server=Vault.Seal(server);
        Check(Vault.Open(state.Server).PrivateKey==secret,"Windows DPAPI roundtrip");
        var path=Path.Combine(Directory.CreateDirectory(".cache/tests").FullName,Guid.NewGuid()+".json");
        try{
            Vault.Save(state,path);
            Check(!Holds(File.ReadAllText(path),secret),"no plaintext keys");
            var read=Vault.Read(path);Check(read.Profile().Vpn!.PublicKey==server.PublicKey,"settings roundtrip");
            read.Default=Route.Dpi;Vault.Save(read,path);Check(Vault.Read(path).Default==Route.Dpi,"replace atomically");
            string beta=path+".beta";
            try
            {
                read.StartHidden=true;Vault.Save(read,path);
                var before=File.ReadAllBytes(path);
                var alternate=Vault.ReadBeta(beta,path);
                Check(!alternate.StartHidden && alternate.Default==Route.Dpi && alternate.Server==read.Server,"beta copies rules without adopting stable startup");
                alternate.Default=Route.Direct;Vault.Save(alternate,beta);
                Check(Vault.ReadBeta(beta,path).Default==Route.Direct && File.ReadAllBytes(path).SequenceEqual(before),"beta edits leave stable settings intact");
            }
            finally{File.Delete(beta);}
        }finally{if(File.Exists(path))File.Delete(path);}
        Windows();
    }
}
