using Moonlithe;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

internal static partial class Tests
{
    // Answers for GitHub without a network.
    sealed class FakeGitHub(Func<Uri,HttpResponseMessage> answer) : HttpMessageHandler
    {
        internal readonly List<Uri> Seen=[];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel)
        {
            Seen.Add(request.RequestUri!);
            return Task.FromResult(answer(request.RequestUri!));
        }
    }
    static HttpResponseMessage Bytes(byte[] data)=>new(HttpStatusCode.OK){Content=new ByteArrayContent(data)};
    static HttpResponseMessage Moved(string to)
    {
        var r=new HttpResponseMessage(HttpStatusCode.Found);r.Headers.Location=new Uri(to);return r;
    }
    static async Task Refused(Func<Task> work,string label)
    {
        try{await work();}catch(InvalidDataException){Check(true,label);return;}
        throw new Exception("Expected rejection: "+label);
    }

    static async Task EnginePolicy()
    {
        LinkTests();
        string root=Path.Combine(Directory.CreateDirectory(".cache/tests").FullName,Guid.NewGuid().ToString("N"));
        try
        {
            await DownloadTests(root);
            await PackageTests(root);
            await TelegramTests(root);
        }
        finally
        {
            Zapret.Use(null);
            if(Directory.Exists(root))Directory.Delete(root,true);
        }
    }

    static void LinkTests()
    {
        var plain=ReleaseLink.Parse("https://github.com/Flowseal/tg-ws-proxy");
        Check(plain==EngineStore.TelegramSource && plain.Api.AbsoluteUri=="https://api.github.com/repos/Flowseal/tg-ws-proxy/releases/latest","repository link means the latest release");
        foreach(var same in new[]{" github.com/Flowseal/tg-ws-proxy ","https://www.github.com/Flowseal/tg-ws-proxy.git","https://github.com/Flowseal/tg-ws-proxy/releases/",
            "https://github.com/Flowseal/tg-ws-proxy/releases/latest","https://github.com/Flowseal/tg-ws-proxy?tab=readme#top"})
            Check(ReleaseLink.Parse(same)==plain,"same repository "+same.Trim());
        var tag=ReleaseLink.Parse("https://github.com/Flowseal/zapret-discord-youtube/releases/tag/2.0.0");
        Check(tag.Tag=="2.0.0" && tag.Api.AbsoluteUri.EndsWith("/releases/tags/2.0.0") && ReleaseLink.Parse(tag.ToString())==tag,"release page link");
        var file=ReleaseLink.Parse("https://github.com/Flowseal/tg-ws-proxy/releases/download/v1.12.0/TgWsProxy_windows.exe");
        Check(file.Asset=="TgWsProxy_windows.exe" && file.Tag=="v1.12.0" && file.SameRepository(plain) && ReleaseLink.Parse(file.ToString())==file,"direct file link");
        foreach(var bad in new[]{"","http://github.com/a/b","https://github.com/a","https://github.com.example.org/a/b","https://example.org/a/b",
            "https://user@github.com/a/b","https://github.com:8443/a/b","https://github.com/a/b/blob/main/x.exe","https://github.com/a/../b","https://github.com/a/%2e%2e",
            "https://github.com/a/b/releases/download/v1/..%2Fx.exe","file:///c:/x.zip","https://raw.githubusercontent.com/a/b/main/x"})
            Throws(()=>ReleaseLink.Parse(bad),"reject link "+bad);
        foreach(var bad in new[]{"https://github.com.evil.org/x","http://github.com/x","https://evilgithubusercontent.com/x","https://github.com:444/x"})
            Check(!Releases.Allowed(new Uri(bad)),"never download from "+bad);
    }

    static byte[] Answer(string tag,params object[] assets)=>JsonSerializer.SerializeToUtf8Bytes(new{tag_name=tag,published_at="2026-08-01T10:00:00Z",assets});
    static object Item(string name,byte[] data,string? sha=null)=>new{name,size=data.Length,
        digest="sha256:"+(sha??Convert.ToHexString(SHA256.HashData(data))).ToLowerInvariant(),browser_download_url="https://github.com/Flowseal/tg-ws-proxy/releases/download/v9/"+name};

    static async Task DownloadTests(string root)
    {
        byte[] data=RandomNumberGenerator.GetBytes(300_000);
        var link=EngineStore.TelegramSource;
        var release=Releases.Parse(link,Answer("v9",Item("TgWsProxy_windows.exe",data),Item("TgWsProxy_windows_arm64.exe",data),
            new{name="unsigned.exe",size=5,browser_download_url="https://github.com/x/y/releases/download/v9/unsigned.exe"},
            new{name="outside.exe",size=5,digest="sha256:"+new string('a',64),browser_download_url="https://example.org/outside.exe"}));
        Check(release.Tag=="v9" && release.Assets.Length==2,"files without a GitHub checksum or address are not offered");
        Check(EngineStore.PickTelegram(release,Architecture.X64).Name=="TgWsProxy_windows.exe" &&
            EngineStore.PickTelegram(release,Architecture.Arm64).Name=="TgWsProxy_windows_arm64.exe","file for this processor");
        Throws(()=>EngineStore.PickZapret(release),"no archive in a release of another project");
        Throws(()=>Releases.Parse(link,"[]"u8.ToArray()),"unexpected GitHub answer");
        Throws(()=>Releases.Parse(link,"<html>"u8.ToArray()),"not JSON");

        var asset=release.Assets[0];
        string path=Path.Combine(root,"file.exe");
        const string cdn="https://release-assets.githubusercontent.com/file";
        var good=new FakeGitHub(u=>u.Host=="github.com"?Moved(cdn):Bytes(data));
        double last=0;
        await Releases.Download(asset,path,1_000_000,p=>last=p,CancellationToken.None,good);
        Check(File.ReadAllBytes(path).SequenceEqual(data) && last==1 && good.Seen.Count==2,"verified download through the GitHub redirect");
        File.WriteAllText(path,"old");
        var changed=data.ToArray();changed[7]^=1;
        await Refused(()=>Releases.Download(asset,path,1_000_000,null,CancellationToken.None,new FakeGitHub(_=>Bytes(changed))),"wrong checksum");
        await Refused(()=>Releases.Download(asset,path,1_000_000,null,CancellationToken.None,new FakeGitHub(_=>Bytes([..data,1]))),"longer than announced");
        await Refused(()=>Releases.Download(asset,path,1_000_000,null,CancellationToken.None,new FakeGitHub(_=>Bytes(data[..^1]))),"shorter than announced");
        await Refused(()=>Releases.Download(asset,path,1000,null,CancellationToken.None,good),"over the size limit");
        var outside=new FakeGitHub(u=>u.Host=="github.com"?Moved("https://example.org/file"):Bytes(data));
        await Refused(()=>Releases.Download(asset,path,1_000_000,null,CancellationToken.None,outside),"redirect to another site");
        Check(outside.Seen.All(u=>u.Host=="github.com"),"other site was never asked");
        await Refused(()=>Releases.Download(asset,path,1_000_000,null,CancellationToken.None,new FakeGitHub(_=>Moved("https://github.com/again"))),"endless redirects");
        Check(File.ReadAllText(path)=="old" && Directory.GetFiles(root).Length==1,"failed downloads leave the old file and nothing else");
        await Refused(()=>Releases.Find(link,CancellationToken.None,new FakeGitHub(_=>new(HttpStatusCode.NotFound))),"repository without releases");
        await Refused(()=>Releases.Find(link,CancellationToken.None,new FakeGitHub(_=>new(HttpStatusCode.Forbidden))),"GitHub rate limit");
        await Refused(()=>Releases.Find(link,CancellationToken.None,new FakeGitHub(_=>throw new HttpRequestException())),"no network");
        var found=await Releases.Find(link,CancellationToken.None,new FakeGitHub(_=>Bytes(Answer("v9",Item("TgWsProxy_windows.exe",data)))));
        Check(found.Tag=="v9" && found.Assets.Single().Sha==Convert.ToHexString(SHA256.HashData(data)),"latest release found");
    }

    static async Task PackageTests(string root)
    {
        const string pinned=".cache/zapret-discord-youtube-2.0.0.zip";
        using var file=File.OpenRead(pinned);
        var package=ZapretPackage.Read(file,Zapret.BuiltInSha);
        string Json(object value)=>JsonSerializer.Serialize(value);
        using var embedded=typeof(Zapret).Assembly.GetManifestResourceStream("strategies.json")!;
        var expected=JsonSerializer.Deserialize<Strategy[]>(embedded)!.ToDictionary(s=>s.Name);
        Check(package.Strategies.Length==24 && package.Strategies.All(s=>Json(s)==Json(expected[s.Name])),"the same 24 strategies as the build script");
        Check(package.Strategies.All(s=>package.Originals[s.Name].SequenceEqual(Strategies.Original(s.Name))),"the same full profiles as the build script");
        using(var manifest=new StreamReader(typeof(Zapret).Assembly.GetManifestResourceStream("zapret.sha256")!))
        {
            var lines=manifest.ReadToEnd().Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).ToHashSet();
            Check(lines.IsSubsetOf(package.Files.Select(f=>f.Hash+"  "+f.Path)),"runtime files match the embedded manifest");
        }
        Throws(()=>ZapretPackage.Read(file,new string('A',64)),"archive with another checksum");
        Throws(()=>ZapretPackage.Read(new MemoryStream(RandomNumberGenerator.GetBytes(4000))),"not an archive");
        Throws(()=>ZapretPackage.Folder(root,@"..\..\Windows"),"checksum cannot be a path");

        // A later release: one strategy is gone, one is new.
        byte[] Edit(Action<ZipArchive> change)
        {
            var copy=new MemoryStream();
            file.Position=0;file.CopyTo(copy);
            using(var zip=new ZipArchive(copy,ZipArchiveMode.Update,true))change(zip);
            return copy.ToArray();
        }
        const string folder="zapret-discord-youtube-2.0.0/";
        void Rewrite(ZipArchive zip,string from,string to,Func<string,string> edit)
        {
            var entry=zip.GetEntry(folder+from)!;
            string text;using(var reader=new StreamReader(entry.Open()))text=reader.ReadToEnd();
            entry.Delete();
            using var writer=new StreamWriter(zip.CreateEntry(folder+to).Open());writer.Write(edit(text));
        }
        string Hash(byte[] data)=>Convert.ToHexString(SHA256.HashData(data));
        string Put(byte[] data){string p=Path.Combine(root,"next.zip");File.WriteAllBytes(p,data);return p;}
        byte[] next=Edit(zip=>{
            Rewrite(zip,"general (ALT12).bat","general (ALT99).bat",s=>s);
            using var evil=new StreamWriter(zip.CreateEntry("../../outside.txt").Open());evil.Write("x");
        });
        var installed=ZapretPackage.Install(Put(next),root);
        Check(installed.Sha==Hash(next) && File.Exists(Path.Combine(installed.Root,"bin","winws2.exe")) &&
            Directory.GetFiles(installed.Root,"*.bat",SearchOption.AllDirectories).Length==0 &&
            Directory.GetFiles(root,"outside.txt",SearchOption.AllDirectories).Length==0,"release unpacked without batch files or outside paths");
        var state=Settings.Factory();
        state.DpiStrategy="ALT12";state.Rules[0].Strategy="ALT12";state.Rules[1].Strategy="ALT7";
        Check(!state.ForgetMissingStrategies(),"built-in strategies are kept");
        Zapret.Use(installed);
        Check(Strategies.Names.Contains("ALT99") && !Strategies.Names.Contains("ALT12") && Zapret.Package==installed,"strategies of the new release");
        Throws(()=>state.Profile(),"strategy that is gone cannot be started");
        Check(state.ForgetMissingStrategies() && state.DpiStrategy==Strategies.Auto && state.Rules[0].Strategy==Strategies.Auto && state.Rules[1].Strategy=="ALT7","only missing strategies return to automatic");
        state.DpiStrategy="ALT99";
        Check(EnginePlan.Create(state.Profile()).Label=="ALT99","new strategy in the plan");
        string held=Path.Combine(installed.Root,"lua","blobs.lua");
        using(new Zapret.Verified())
        {
            bool blocked=false;try{File.AppendAllText(held,"x");}catch(IOException){blocked=true;}
            Check(blocked,"files of the new release are verified and cannot be changed meanwhile");
        }
        byte[] right=File.ReadAllBytes(held);File.AppendAllText(held,"x");
        Throws(()=>new Zapret.Verified().Dispose(),"a changed file of the new release is found");
        File.WriteAllBytes(held,right);
        Zapret.Use(null);
        Check(Strategies.Names.Contains("ALT12") && !Strategies.Names.Contains("ALT99"),"back to the built-in release");

        Throws(()=>ZapretPackage.Install(Put(Edit(zip=>zip.GetEntry(folder+"bin/winws2.exe")!.Delete())),root),"release of the first zapret");
        Throws(()=>ZapretPackage.Install(Put(Edit(zip=>zip.GetEntry(folder+"lua/blobs.lua")!.Delete())),root),"release without a required file");
        Throws(()=>ZapretPackage.Install(Put(Edit(zip=>Rewrite(zip,"general (ALT7).bat","general (ALT7).bat",s=>s.Replace("--lua-desync=","--lua-desync=$(x)")))),root),"unknown action text");
        Throws(()=>ZapretPackage.Install(Put(Edit(zip=>Rewrite(zip,"general (ALT7).bat","other.bat",s=>s))),root),"release without the default strategy");

        // The store keeps the choice and refuses files changed on disk.
        var store=new EngineStore(root);
        byte[] zipBytes=next;
        var asset=new ReleaseAsset("zapret-9.zip",zipBytes.Length,Hash(zipBytes),new("https://github.com/Flowseal/zapret-discord-youtube/releases/download/9/zapret-9.zip"));
        var release=new Release(EngineStore.ZapretSource,"9",DateTimeOffset.UtcNow,[asset]);
        var fetched=await store.FetchZapret(EngineStore.PickZapret(release),null,CancellationToken.None,new FakeGitHub(_=>Bytes(zipBytes)));
        Check(Zapret.Package==null,"download alone does not change the running version");
        store.UseZapret(release,fetched);
        Check(Zapret.Package?.Sha==asset.Sha && Strategies.Names.Contains("ALT99"),"downloaded release in use");
        Zapret.Use(null);
        store=new EngineStore(root);
        Check(store.Settings.Zapret.Tag=="9" && store.UseInstalledZapret()==null && Zapret.Package?.Sha==asset.Sha,"release restored at the next start");
        string script=Path.Combine(Zapret.Package!.Root,"lua","blobs.lua");
        File.AppendAllText(script,"-- changed");
        Check(store.UseInstalledZapret()!=null && Zapret.Package==null && Strategies.Names.Contains("ALT12"),"changed file is refused, built-in release works");
        fetched=await store.FetchZapret(asset,null,CancellationToken.None,new FakeGitHub(_=>Bytes(zipBytes)));
        Check(fetched?.Sha==asset.Sha && !File.ReadAllText(script).EndsWith("changed"),"second download repairs the files");
        File.AppendAllText(Path.Combine(root,"zapret",asset.Sha,"package.zip"),"x");
        Check(store.UseInstalledZapret()!=null && Zapret.Package==null,"changed archive is refused");
        var builtIn=asset with {Sha=Zapret.BuiltInSha};
        Check(await store.FetchZapret(builtIn,null,CancellationToken.None,new FakeGitHub(_=>throw new Exception("asked")))==null,"built-in release is not downloaded again");
        string part=Path.Combine(root,"zapret-"+Guid.NewGuid().ToString("N")+".zip"),foreign=Path.Combine(root,"zapret-notes.zip");
        File.WriteAllText(part,"x");File.WriteAllText(foreign,"x");
        store.Sweep();
        Check(!File.Exists(part) && File.Exists(foreign) && Directory.Exists(Path.Combine(root,"zapret",asset.Sha)),"only interrupted downloads are swept");
        File.Delete(foreign);
        store.ResetZapret();
        Check(!store.Settings.Zapret.Ready && !Directory.Exists(Path.Combine(root,"zapret",asset.Sha)),"reset removes the downloaded release");
        Check(!Directory.EnumerateFiles(root,"zapret-*.zip").Any() && !Directory.EnumerateFiles(root,"*.tmp").Any(),"no temporary files left");
    }

    static async Task TelegramTests(string root)
    {
        var store=new EngineStore(root);
        byte[] program=[(byte)'M',(byte)'Z',..RandomNumberGenerator.GetBytes(500)];
        var asset=new ReleaseAsset("TgWsProxy_windows.exe",program.Length,Convert.ToHexString(SHA256.HashData(program)),new("https://github.com/x/y/releases/download/v9/TgWsProxy_windows.exe"));
        var release=new Release(EngineStore.TelegramSource,"v9",DateTimeOffset.UtcNow,[asset]);
        bool stopped=false;
        await store.FetchTelegram(release,asset,()=>{stopped=true;return Task.CompletedTask;},null,CancellationToken.None,new FakeGitHub(_=>Bytes(program)));
        Check(stopped && new EngineStore(root).Settings.Telegram is {Tag:"v9",Ready:true} && File.Exists(TelegramProxy.Program(store.TelegramFolder)),"proxy stopped and replaced");
        byte[] text="not a program"u8.ToArray();
        stopped=false;
        await Refused(()=>store.FetchTelegram(release,asset with{Size=text.Length,Sha=Convert.ToHexString(SHA256.HashData(text))},()=>{stopped=true;return Task.CompletedTask;},null,CancellationToken.None,new FakeGitHub(_=>Bytes(text))),"not a Windows program");
        Check(!stopped && File.ReadAllBytes(TelegramProxy.Program(store.TelegramFolder)).SequenceEqual(program),"working proxy left alone");

        using var proxy=new TelegramProxy(store.TelegramFolder);
        Check(proxy.Read()==null,"no address before the first start");
        var made=proxy.Prepare();
        Check(made.Secret.Length==32 && proxy.Read()==made && proxy.Prepare()==made,"address is created once");
        Check(made.Link==$"tg://proxy?server=127.0.0.1&port={made.Port}&secret=dd{made.Secret}","Telegram link");
        string config=Path.Combine(store.TelegramFolder,"TgWsProxy_data","config.json");
        File.WriteAllText(config,"""{"host":"127.0.0.1","port":70000,"secret":"x"}""");
        Check(proxy.Read()==null,"broken address is not offered to Telegram");
        Throws(()=>proxy.Prepare(),"settings of the program are never overwritten");
        // The start below refuses a busy port first, so a fixed number would depend on the other programs of this computer.
        int port=Engines.FreePort();
        File.WriteAllText(config,JsonSerializer.Serialize(new{host="0.0.0.0",port,secret=made.Secret}));
        Check(proxy.Read()?.Link.Contains($"server=127.0.0.1&port={port}&")==true,"address follows the settings of the program");
        // The user's own copy, if it runs now, stops the start even earlier.
        bool external=proxy.External;Exception? stop=null;
        try{await proxy.Start(new string('A',64),CancellationToken.None);}catch(Exception e) when(e is InvalidDataException or InvalidOperationException){stop=e;}
        Check((stop is InvalidDataException || stop!=null && (external || proxy.External)) && !proxy.Running,"changed program is not started");
    }
}
