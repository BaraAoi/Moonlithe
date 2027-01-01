using Moonlithe;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

// The second half of EdgeTests.cs: servers, engines on disk and the choice of a strategy.
internal static partial class Tests
{
    static void EngineEdges()
    {
        LinkEdges();JsonEdges();RelayEdges();ChoiceEdges().GetAwaiter().GetResult();
        Folder(p=>FileEdges(p).GetAwaiter().GetResult());
        Folder(p=>CoreEdges(p).GetAwaiter().GetResult());
    }

    // One server that Moonlithe accepts, or null.
    static VpnNode? One(string text)
    {
        try{return SubscriptionParser.Parse(text).Nodes.Single();}catch(InvalidDataException){return null;}
    }
    // The first form works, the second differs in one setting that Moonlithe cannot carry out.
    static void Pair(string good,string bad,string label)
    {
        Check(One(good)!=null,label+": the ordinary form is accepted");
        Check(One(bad)==null,label+": refused, not ignored");
    }

    static void LinkEdges()
    {
        string link=$"vless://{Id}@one.example.org:443?type=tcp&security=tls&sni=a.example.org";
        Pair(link+"&vcn=a.example.org#A",link+"&vcn=b.example.org#A","another name in the certificate");
        Pair(link+"#A",link+"&sni=b.example.org#A","a parameter given twice");
        Pair(link.Replace("tcp","xhttp")+"&path=%2Fx#A",link.Replace("tcp","xhttp")+"&path=%2Fx&allowInsecure=1#A","an unchecked certificate, which Xray does not have");
        string key=Uri.EscapeDataString(Key()),guard=$"wireguard://{key}@one.example.org:51820?publickey={Uri.EscapeDataString(Key())}&address=10.0.0.2%2F32";
        Pair(guard+"&jc=0#W",guard+"&jc=4&jmin=40&jmax=70#W","AmneziaWG");
        string ss="ss://"+Convert.ToBase64String(Encoding.UTF8.GetBytes("aes-256-gcm:password")).TrimEnd('=')+"@one.example.org:8388";
        Pair(ss+"#S",ss+"?prefix=%16%03%01#S","a prefix of Shadowsocks");
        string real=$"vless://{Id}@one.example.org:443?type=tcp&security=reality&sni=a.example.org&fp=chrome&sid=ab&pbk=";
        Pair(real+"B"+new string('A',42)+"#R",real+new string('A',43)+"#R","an empty key of REALITY");

        // What the provider set reaches the engine, and the user is told about it.
        static JsonNode Tls(VpnNode n)=>JsonSerializer.SerializeToNode(n.Outbound())!["tls"]!;
        var loose=One(link+"&allowInsecure=1#A")!;
        Check((bool?)Tls(loose)["insecure"]==true && loose.Weak && loose.Warning!="" && Tls(One(link+"#A")!)["insecure"]==null,"only a server that asks for it goes without a check of its certificate");
        foreach(var (text,name) in new[]{("hy2://p@one.example.org:443?sni=a.example.org#H","Hysteria2"),("hysteria://one.example.org:443?auth=p&peer=a.example.org&upmbps=10&downmbps=10#H","Hysteria"),
            ("trojan://p@one.example.org:443?sni=a.example.org#T","Trojan"),($"tuic://{Id}:p@one.example.org:443?sni=a.example.org#U","TUIC"),("anytls://p@one.example.org:443?sni=a.example.org#N","AnyTLS"),
            (guard+"#W","WireGuard"),(ss+"#S","Shadowsocks"),("socks://dXNlcjpwYXNz@one.example.org:1080#K","SOCKS5"),(link+"#A","VLESS")})
            Check(One(text)?.Protocol==name,"the name of the protocol: "+name);
        // One address may serve several paths, for example behind a CDN.
        string web=link.Replace("tcp","ws");
        Check(SubscriptionParser.Parse($"{web}&path=%2Fa#W\n{web}&path=%2Fb#W").Nodes.Count==2,"servers that differ in the path are two servers");
        Check(SubscriptionParser.Parse($"{web}&path=%2Fa#W\n{web}&path=%2Fa#W") is {Nodes.Count:1,Skipped:1},"the same server twice is one server");
        string words=string.Join(' ',Enumerable.Repeat("Город",30));
        Check(One(link+"#"+Uri.EscapeDataString(words))?.Name is {Length:>40 and <=72} cut && words.StartsWith(cut),"a long name is cut");
        Check(VpnNode.Display(string.Concat(Enumerable.Repeat("ab ",23))+"xy🇩🇪🇩🇪","-") is {Length:<=72} half && !char.IsHighSurrogate(half[^1]),"a flag is not cut in half");
    }

    static void JsonEdges()
    {
        static string With(string json,string path,string value)
        {
            var root=JsonNode.Parse(json)!;var at=root;string[] keys=path.Split('.');
            foreach(string k in keys[..^1])at=at[k]??(at[k]=new JsonObject());
            if(value=="")at.AsObject().Remove(keys[^1]);else at[keys[^1]]=JsonNode.Parse(value);
            return root.ToJsonString();
        }
        string key="B"+new string('A',42);
        string sing="""{"type":"vless","tag":"A","server":"one.example.org","server_port":443,"uuid":"@ID@","tls":{"enabled":true,"server_name":"a.example.org","utls":{"enabled":true,"fingerprint":"chrome"},"reality":{"enabled":true,"public_key":"@KEY@","short_id":"ab"}}}""".Replace("@ID@",Id).Replace("@KEY@",key);
        Pair(sing,With(sing,"multiplex",""" {"enabled":true} """),"multiplex");
        Pair(sing,With(sing,"detour","\"other\""),"a chain of sing-box");
        string bare=With(sing,"tls.reality.short_id","");
        Pair(bare,With(bare,"tls.reality.public_key",""),"REALITY of sing-box without a key");
        Check(One(sing)!.Security=="REALITY","REALITY of sing-box is kept");
        string old="""{"type":"hysteria","tag":"H","server":"one.example.org","server_port":443,"auth_str":"p","up_mbps":10,"down_mbps":10,"tls":{"enabled":true,"server_name":"a.example.org"}}""";
        Pair(old,With(old,"auth","\"cGFzcw==\""),"a binary key of Hysteria");
        string xray="""{"protocol":"vless","tag":"X","settings":{"address":"one.example.org","port":443,"id":"@ID@","encryption":"none"},"streamSettings":{"network":"tcp","security":"tls","tlsSettings":{"serverName":"a.example.org"}}}""".Replace("@ID@",Id);
        Pair(With(xray,"streamSettings.tlsSettings.verifyPeerCertByName","\"a.example.org\""),With(xray,"streamSettings.tlsSettings.verifyPeerCertByName","\"b.example.org\""),"another name in the certificate of Xray");
        Pair(xray,With(xray,"streamSettings.finalmask","""{"udp":[{"type":"salamander","settings":{"password":"p"}}]}"""),"a mask of UDP for a TCP server");
        string real=With(With(xray,"streamSettings.security","\"reality\""),"streamSettings.realitySettings",$$"""{"serverName":"a.example.org","fingerprint":"chrome","publicKey":"{{key}}"}""");
        Pair(real,With(real,"streamSettings.realitySettings.publicKey",""),"REALITY of Xray without a key");
        Pair(xray,With(xray,"mux",""" {"enabled":true} """),"mux of Xray");
        static string Clash(string more)=>$"proxies:\n  - {{name: C, type: trojan, server: one.example.org, port: 443, password: p, sni: a.example.org{more}}}\n";
        Pair(Clash(""),Clash(", dialer-proxy: other"),"a chain of Clash");
        Pair(Clash(""),Clash(", smux: {enabled: true}"),"smux of Clash");
    }

    static void RelayEdges()
    {
        string Xhttp(string extra)=>$"vless://{Id}@one.example.org:443?type=xhttp&security=tls&sni=a.example.org&fp=chrome&path=%2Fx&extra={Uri.EscapeDataString(extra)}#X";
        var relay=new Relay(1234,new string('A',64));
        JsonNode Stream(VpnNode n)=>JsonNode.Parse(relay.Configuration([n]))!["outbounds"]![0]!["streamSettings"]!;
        Pair(Xhttp("""{"xPaddingBytes":"100-200"}"""),Xhttp("""{"xPaddingBytes":"100-200","downloadSettings":{"address":"two.example.org","port":443}}"""),"a second server for downloads");
        var headers=Stream(One(Xhttp("""{"headers":{"Host":"evil.example.org","X-One":"1"}}"""))!)["xhttpSettings"]!["extra"]!["headers"]!.AsObject();
        Check(headers.Count==1 && (string?)headers["X-One"]=="1","the site is named once, other headers are kept");
        string pin=new('a',64),post=new('B',2603),key="B"+new string('A',42);
        var pinned=One($"vless://{Id}@one.example.org:443?type=tcp&security=tls&sni=a.example.org&fp=chrome&pcs={pin}#P")!;
        Check((string?)Stream(pinned)["tlsSettings"]!["pinnedPeerCertSha256"]==pin && !pinned.Weak,"the pinned certificate is checked by Xray");
        var quantum=One($"vless://{Id}@one.example.org:443?type=tcp&security=reality&sni=a.example.org&fp=chrome&sid=ab&pbk={key}&pqv={post}#Q")!;
        Check((string?)Stream(quantum)["realitySettings"]!["mldsa65Verify"]==post,"the post-quantum signature is checked by Xray");
    }

    // A file that does not end by itself for a long time.
    sealed class Endless(long size):Stream
    {
        internal long Sent;
        public override int Read(byte[] buffer,int offset,int count){int n=(int)Math.Min(count,size-Sent);Sent+=n;return n;}
        public override bool CanRead=>true;public override bool CanSeek=>false;public override bool CanWrite=>false;
        public override long Length=>throw new NotSupportedException();public override long Position{get=>Sent;set=>throw new NotSupportedException();}
        public override void Flush(){}public override long Seek(long a,SeekOrigin b)=>throw new NotSupportedException();
        public override void SetLength(long a)=>throw new NotSupportedException();public override void Write(byte[] a,int b,int c)=>throw new NotSupportedException();
    }

    static async Task FileEdges(string root)
    {
        var url=new Uri("https://github.com/x/y/releases/download/v9/file.exe");
        var endless=new Endless(64L*1024*1024);
        await Refused(()=>Releases.Download(new("file.exe",1000,new string('A',64),url),Path.Combine(root,"file.exe"),1_000_000,null,CancellationToken.None,
            new FakeGitHub(_=>new(HttpStatusCode.OK){Content=new StreamContent(endless)})),"a file without an end");
        Check(endless.Sent<2_000_000 && !Directory.EnumerateFiles(root).Any(),"and it is stopped at the announced size, not after "+endless.Sent);

        var store=new EngineStore(root);
        foreach(string text in new[]{"Mx program","xZ program","ZM program"})
        {
            byte[] data=Encoding.ASCII.GetBytes(text);bool stopped=false;
            await Refused(()=>store.FetchTelegram(new(EngineStore.TelegramSource,"v9",default,[]),new("a.exe",data.Length,Convert.ToHexString(SHA256.HashData(data)),url),
                ()=>{stopped=true;return Task.CompletedTask;},null,CancellationToken.None,new FakeGitHub(_=>Bytes(data))),"not a program: "+text);
            Check(!stopped && !File.Exists(TelegramProxy.Program(store.TelegramFolder)),"the running proxy is left alone: "+text);
        }

        // The state cannot be written: a folder stands in its place.
        store.Settings.Zapret=new(){Tag="old",Sha=new string('A',64)};
        Directory.CreateDirectory(Path.Combine(root,"engines.json"));
        foreach(Action work in new Action[]{()=>store.UseZapret(new(EngineStore.ZapretSource,"new",default,[]),null),store.ResetZapret})
        {
            bool failed=false;
            try{work();}catch(Exception e) when(e is IOException or UnauthorizedAccessException){failed=true;}
            Check(failed && store.Settings.Zapret.Tag=="old" && Zapret.Package==null && Directory.GetFiles(root,"*.tmp").Length==0,"a version that could not be saved is not taken as installed");
        }

        // While zapret starts with administrator rights, nobody may change a file that is already checked.
        string file=Path.Combine(root,"checked.lua");File.WriteAllText(file,"good");
        string hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
        using(new Zapret.Verified(root,[(hash,"checked.lua")]))
        {
            bool Blocked(Action work){try{work();return false;}catch(Exception e) when(e is IOException or UnauthorizedAccessException){return true;}}
            Check(Blocked(()=>File.WriteAllText(file,"evil")) && Blocked(()=>File.Delete(file)) && Blocked(()=>File.Move(file,file+"2")) && File.ReadAllText(file)=="good","a checked file cannot be replaced before the start");
        }
        File.WriteAllText(file,"evil");
        Throws(()=>new Zapret.Verified(root,[(hash,"checked.lua")]),"a changed file is noticed");
        File.WriteAllText(file,"good");
        Check(File.ReadAllText(file)=="good","a refusal does not keep the file locked");
        bool none=false;try{Zapret.TunnelExclusion(0);}catch(InvalidOperationException){none=true;}
        Check(none,"without the adapter of Moonlithe zapret does not start for all traffic");

        // The archive is only data: anything unusual in it stops the installation.
        using var pinned=File.OpenRead(".cache/zapret-discord-youtube-2.0.0.zip");
        byte[] Edit(Action<ZipArchive> change)
        {
            var copy=new MemoryStream();pinned.Position=0;pinned.CopyTo(copy);
            using(var zip=new ZipArchive(copy,ZipArchiveMode.Update,true))change(zip);
            return copy.ToArray();
        }
        byte[] Batch(string from,string to)=>Edit(zip=>
        {
            const string name="zapret-discord-youtube-2.0.0/general (ALT7).bat";
            string text;using(var reader=new StreamReader(zip.GetEntry(name)!.Open()))text=reader.ReadToEnd();
            if(!text.Contains(from))throw new ArgumentException(from);
            zip.GetEntry(name)!.Delete();using var writer=new StreamWriter(zip.CreateEntry(name).Open());writer.Write(text.Replace(from,to));
        });
        void Broken(byte[] zip,string label)=>Throws(()=>ZapretPackage.Read(new MemoryStream(zip)),label);
        Check(ZapretPackage.Read(new MemoryStream(Batch("--lua-desync=","--lua-desync="))).Strategies.Length==24,"an archive that was only packed again");
        Broken(Batch("--lua-desync=","--lua-desync=@"),"a strategy that names a file");
        Broken(Batch("--wf-tcp-out=","--wf-tcp-out=80 --lua-init=@..\\..\\evil.lua --wf-tcp-out="),"a profile that leaves its folder");
        Broken(Batch("--wf-tcp-out=","--wf-tcp-out=80 --name=$(calc) --wf-tcp-out="),"a profile with an unknown option");
        Broken(Edit(zip=>{using var s=zip.CreateEntry("other/bin/winws2.exe").Open();s.WriteByte(1);}),"an archive with two programs");
    }

    static async Task CoreEdges(string root)
    {
        // The engines of the test itself, copied, with one byte more.
        string real=Engines.Folder;
        Check(!root.StartsWith(real,StringComparison.OrdinalIgnoreCase),"the copy is somewhere else");
        var node=One($"vless://{Id}@one.example.org:443?type=tcp&security=tls&sni=a.example.org#A")!;
        try
        {
            Unsafe.AsRef(in Engines.Folder)=root;
            var none=await NodeCheck.Run(node,CancellationToken.None);
            foreach(string name in new[]{Engines.Dpi,Engines.Core,Engines.Xray})
            {
                string copy=Path.Combine(root,name);File.Copy(Path.Combine(real,name),copy);
                using(Engines.LockAndCheck(name)){}
                using(var file=File.OpenWrite(copy)){file.Position=file.Length;file.WriteByte(0);}
                Throws(()=>Engines.LockAndCheck(name).Dispose(),"a changed engine is refused: "+name);
            }
            await Refused(async ()=>(await Engines.StartProxy(Engines.FreePort(),false)).Dispose(),"a changed ByeDPI does not start");
            await Refused(async ()=>(await Engines.StartCore("{}")).Dispose(),"a changed sing-box does not start");
            await Refused(()=>Engines.CheckRelay("{}"),"a changed Xray does not start");
            var changed=await NodeCheck.Run(node,CancellationToken.None);
            foreach(var check in new[]{none,changed})
                Check(!check.Success && check.Detail.Length>0 && !check.Detail.Contains(root,StringComparison.OrdinalIgnoreCase) && !check.Detail.Contains(".exe") && !check.Detail.Contains("one.example.org"),"a check without an engine says what to do and shows no internals");
        }
        finally{Unsafe.AsRef(in Engines.Folder)=real;}
        using(Engines.LockAndCheck(Engines.Dpi))Check(Engines.Folder==real,"the engines are in their place again");
    }

    static async Task ChoiceEdges()
    {
        // The key of this cipher has to be 16 bytes long. Moonlithe does not know that, only the engine does.
        string Cipher(string password,int i)=>"ss://"+Uri.EscapeDataString("2022-blake3-aes-128-gcm:"+password)+$"@c{i}.example.org:8388#C{i}";
        string good=Convert.ToBase64String(new byte[16].Select((_,i)=>(byte)(i+1)).ToArray());
        var mixed=SubscriptionParser.Parse(string.Join('\n',Enumerable.Range(0,6).Select(i=>Cipher(i is 1 or 4?"short":good,i)))+"\nbroken://") with {Index=3};
        Check(mixed.Nodes.Count==6 && mixed.Skipped==1,"the sample holds two servers that only the engine refuses");
        var kept=await SubscriptionClient.CheckEngine(mixed);
        Check(kept.Nodes.Select(n=>n.Name).SequenceEqual(["C0","C2","C3","C5"]) && kept.Skipped==3 && kept.Selected.Name=="C3","servers that the engine refuses leave the list, the others and the choice stay");
        await Refused(()=>SubscriptionClient.CheckEngine(mixed with{Nodes=[mixed.Nodes[1],mixed.Nodes[4]],Index=0}),"a list without a single usable server");

        const string time="[2026-01-01 11:59:49.211] [info]  ",state=time+"[RTCConnection(12, default)] RTC connection state: ";
        DiscordRtc Read(params string[] lines)=>DiscordRtc.Parse(new StringReader(string.Join('\n',lines)),new(2026,1,1,12,0,0));
        Check(Read(state+"RTC_CONNECTING => DISCONNECTED") is {State:"UDP_FAILED",Failed:true},"a voice connection that stopped at UDP is a failure");
        Check(Read(state+"RTC_CONNECTED => DISCONNECTED") is {State:"DISCONNECTED",Failed:false},"leaving a channel is not a failure");
        static bool Voice(string address)=>DiscordRtc.Allowed(new Uri(address));
        Check(Voice("wss://voice-1.discord.media:2096/?v=8"),"the address of a voice server");
        foreach(string bad in new[]{"wss://voice-1.discord.media:2096/?v=8&token=abc","wss://voice-1.discord.media:2096/","wss://voice-1.discord.media:2096/x?v=8","wss://u@voice-1.discord.media:2096/?v=8",
            "https://voice-1.discord.media:2096/?v=8","wss://voice-1.discord.media.example.org:2096/?v=8","wss://voice-1.discord.media:2096/?v=8#x"})Check(!Voice(bad),"not asked: "+bad);

        // Another program that guesses the port and the password still gets nowhere but to the address of the test.
        foreach(bool video in new[]{false,true})
        {
            var rules=JsonNode.Parse(new PingTest(1234).Configuration(Demo().Nodes,video))!["route"]!["rules"]!.AsArray();
            string[] sites=video?["www.youtube.com","i.ytimg.com"]:["www.gstatic.com"];
            Check((string?)rules[^1]!["action"]=="reject" && rules[^1]!.AsObject().Count==1 && rules.Take(rules.Count-1).All(r=>(int?)r!["port"]==443 && (string?)r["network"]=="tcp" &&
                r["domain"] is JsonArray d && d.Select(x=>(string?)x).SequenceEqual(sites)),"the port of the ping test leads only to "+string.Join(" and ",sites));
        }
        // The list of results is one short: nothing may be chosen from it.
        ServiceTest[] tests=[new("Discord · API","https://discord.com/api/v10/gateway","gateway"),new("YouTube · главная","https://www.youtube.com/","page")];
        static ProbeResult[] Fine(int count)=>[..Enumerable.Range(0,count).Select(i=>new ProbeResult("t"+i,true,"",10))];
        Task<DpiSelection> Choose(int missing)=>DpiSelection.Run(tests,_=>Task.CompletedTask,(t,_,_)=>Task.FromResult(Fine(t.Length-missing)),(_,_,_,_,_)=>{},CancellationToken.None);
        Check((await Choose(0)).Winner.Passed==2,"a complete check chooses a strategy");
        await Refused(()=>Choose(1),"an incomplete check chooses nothing");

        // A strategy set by hand is not replaced, so its sites do not take part.
        var p=Settings.Factory().Profile();
        Check(ServiceProbe.ForProfile(p).Any(t=>!t.Discord) && ServiceProbe.ForProfile(p).Any(t=>t.Discord),"both services are checked");
        p.Rules.Single(r=>r.Name=="YouTube").Strategy="ALT7";
        Check(ServiceProbe.ForProfile(p) is {Length:>0} left && left.All(t=>t.Discord),"a rule with its own strategy does not take part in the automatic choice");
    }
}
