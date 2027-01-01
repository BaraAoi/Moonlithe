using Moonlithe;
using System.IO;
using System.Text.Json;

// Mistakes that the blind checks have found, each with the example that showed it.
internal static partial class Tests
{
    static void Found()
    {
        Throws(()=>Rule.Create("x","xray.exe",Route.Vpn),"the engine that always goes directly is no target");
        string folder=Directory.CreateDirectory(Path.Combine(".cache/tests",Guid.NewGuid().ToString("N"))).FullName,file=Path.Combine(folder,"settings.json");
        try
        {
            File.WriteAllText(file,"""{"PresetVersion":2,"Rules":[{"Name":"Old","Apps":["XRAY.exe"],"Mode":"Vpn"},{"Name":"Mixed","Apps":["xray.exe","v2rayN.exe"],"Mode":"Vpn"},{"Name":"Site","Domains":["example.org"],"Mode":"Vpn"}]}""");
            var old=Vault.Read(file);
            Check(string.Join(' ',old.Rules.Select(r=>r.Name+":"+string.Join(',',r.Targets())))=="Mixed:v2rayN.exe Site:example.org","settings with a rule for xray.exe from an earlier version still open");
        }
        finally{Directory.Delete(folder,true);}

        string[] names=["R&D.exe","Pirates!.exe","L'Escalier.exe","Game [x64].exe","Игра №1 (100%).exe","a+b=c@{d}~#$^`.exe"];
        foreach(string name in names)Check(Rule.Create("x",name,Route.Vpn).Apps is [var one] && one==name,"a program may be called "+name);
        foreach(string name in new[]{"a\tb.exe","a|b.exe","a<b>.exe","a\"b.exe","what?.exe",".exe","dir\\x.exe"})
            Throws(()=>Rule.NormalizeApp(name),"no program is called "+name.Replace('\t',' '));
        // The core reads these names as a regular expression.
        var plan=new Profile{Rules=[Rule.Create("x",string.Join('\n',names),Route.Direct)],Default=Route.Direct};
        Engines.Check(Routing.Build(plan,0)).GetAwaiter().GetResult();
        Check(true,"the core accepts all of these names");

        foreach(var (targets,text) in new[]{("one.example","one.example"),("one.example\ntwo.example","one.example  ·  two.example"),("one.example\ntwo.example\nthree.example","one.example  ·  two.example  +1")})
            Check(Rule.Create("x",targets,Route.Dpi).Summary==text,"the line of a rule counts all its targets: "+text);

        using(var config=JsonDocument.Parse(Routing.Build(plan,0)))
            Check(config.RootElement.GetRawText().Contains("\"240.0.0.0/4\"") && plan.Preview("240.0.0.1","").Match=="Локальная сеть","reserved addresses go directly, as the preview says");

        foreach(var (text,left) in new[]{
            ("outbounds[1]: {\"password\":\"hunter2\",\"port\":443}","\"port\":443"),("auth failed password=hunter2, retry","retry"),
            ("obfs_password: \"hunter2\" is refused","is refused"),("{\"private_key\":\"a\\\"hunter2\"}","}"),("x?token=hunter2&a=1","&a=1")})
            Check(Engines.Brief(text) is var said && !said.Contains("hunter2") && said.Contains(left),"a message hides a short secret: "+text.Split('h')[0]);
        foreach(string text in new[]{"outbounds[0].password: unknown field","missing password","authentication failed: timeout","bypass=true"})
            Check(Engines.Brief(text)==text,"a message without a secret stays: "+text);

        const string link="https://p.example.org/s/TOKEN?key=a%2Bb%26c";
        foreach(string app in new[]{"happ://add/","hiddify://import/","v2raytun://import/","clash://install-config?url="})
        {
            Check(SubscriptionParser.Clean(app+link)==link,app+" keeps the address as it is");
            Check(SubscriptionParser.Clean(app+Uri.EscapeDataString(link))==link,app+" opens an encoded address once");
        }
        Check(SubscriptionParser.Link(SubscriptionParser.Clean("hiddify://import/https://p.example.org/s/TOKEN#My%20VPN")).AbsolutePath=="/s/TOKEN","a title with a space");

        foreach(var (name,code) in new[]{("North Korea","KP"),("Северная Корея 2","KP"),("South Korea","KR"),("Корея","KR"),("Laos 1","LA"),("Остров Мэн","IM"),
            ("LA-1","?"),("US LA 3","US"),("PS 5","?"),("KY-02","?"),("BM-1","BM"),("Los Angeles LA","US")})
            Check(Countries.Of(name).Code==code,$"«{name}» is {code}");
        foreach(string code in "LA BN BM JM BS GI IM KY GL PS YE SO CM KP".Split(' '))
        {
            var country=Countries.Of(char.ConvertFromUtf32(0x1F1A5+code[0])+char.ConvertFromUtf32(0x1F1A5+code[1])+" 1");
            Check(country.Code==code && Countries.Flag(code)!=null,"the flag of "+country.Name);
        }
        // The map paints the same table: a point inside a country belongs to it.
        foreach(var (code,lat,lon) in new[]{("LA",19.0,103.0),("YE",15.5,46.0),("KP",40.0,127.0),("GL",72.0,-40.0),("DE",51.0,10.0),("ZA",-29.0,25.0),("US",40.0,-100.0)})
            Check(Countries.World[(int)((Countries.North-lat)*Countries.PerDegree)*Countries.Columns+(int)((lon+180)*Countries.PerDegree)]==Countries.Get(code).Cell,"the map shows "+code);

        // A pinned certificate was not looked at, and with "insecure" nothing was checked at all.
        string hash=string.Concat(Enumerable.Repeat("a1B2",16)),clean=hash.ToLowerInvariant();
        var pinned=SubscriptionParser.Parse("hysteria2://pw@one.example.org:443?sni=a.example.org&insecure=1&pinSHA256="+string.Join(':',hash.Chunk(2).Select(c=>new string(c)))).Selected;
        Check(pinned.Pin==clean && pinned.NeedsRelay && !pinned.Weak && pinned.Warning=="","the pinned certificate of Hysteria2 is kept");
        string sidecar=Relay.Create().Configuration([pinned]);
        Check(sidecar.Contains($"\"pinnedPeerCertSha256\":\"{clean}\"") && !sidecar.Contains("nsecure"),"and Xray gets it");
        Check(SubscriptionParser.Parse($"proxies:\n  - {{name: A, type: hysteria2, server: one.example.org, port: 443, password: pw, skip-cert-verify: true, fingerprint: {hash}}}").Selected.Pin==clean,"also from Clash");
        Check(!SubscriptionParser.Parse("hysteria2://pw@one.example.org:443?sni=a.example.org").Selected.NeedsRelay,"without a pin nothing changes");
        Throws(()=>SubscriptionParser.Parse("hysteria2://pw@one.example.org:443?insecure=1&pinSHA256=abc"),"a pin that cannot be checked");

        // Wrong values of "fragment" would have kept Xray from starting.
        string? Mask(string value)=>SubscriptionParser.Parse(Tls().Split('#')[0]+"&fragment="+Uri.EscapeDataString(value)+"#A").Selected.Mask;
        string? wanted=Mask("100-200,10-20,tlshello");
        Check(wanted!.Contains("\"packets\":\"tlshello\",\"length\":\"100-200\",\"delay\":\"10-20\""),"a split hello: "+wanted);
        Check(Mask("tlshello,100-200,10-20")==wanted && Mask("100-200,10-20,tlshello,5")==wanted,"in another order and with a fourth value");
        Check(Mask("100-200,10-20,1-3")!.Contains("\"packets\":\"1-3\""),"packets by number");
        Check(new[]{"a,b,tlshello","100-200","100-200,tlshello","1,2,x",""}.All(x=>Mask(x)==null),"nonsense is left out");

        var record=SubscriptionParser.Parse(Tls()) with {Source="https://one.example.org/sub/secret"};
        Check(!record.ToString().Contains("secret") && !$"{record with {Active=true}}".Contains("secret"),"the text of a subscription does not contain its link");
    }
}
