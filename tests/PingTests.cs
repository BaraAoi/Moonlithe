using Moonlithe;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

internal static partial class Tests
{
    static PingReport DemoPings()=>new(DateTimeOffset.Now,false,[92,68,124,187,73,42,314,null]);

    static void PingPolicy()
    {
        var sub=Demo();
        var report=DemoPings();
        var auto=(sub with {Automatic=true}).WithPing(report);
        var manual=sub.WithPing(report);
        Check(PingTest.Priority(auto,false).SequenceEqual(new[]{5,1,4}) && PingTest.Priority(auto,true).Length==0,"top three for the same tunnel only");
        Check(report.Order().SequenceEqual(new[]{5,1,4,0,2,3,6,7}),"ping sort puts unavailable servers last");
        Check(auto.Choose()==sub.Nodes[5] && auto.Index==5 && auto.Choice.Contains("42 мс"),"automatic route and displayed ping agree");
        Check(manual.Choose()==sub.Selected,"manual choice survives ping");
        Check(auto.NeedsPing(true) && !auto.NeedsPing(false),"Happ sample not reused after changing networks");
        Check(!report.Fresh(false,report.Checked.AddMinutes(2)) && !report.Fresh(false,report.Checked.AddMinutes(-1)),"stale and future ping not used");
        Check(Subscription.Fastest([0,null,-1,155,155,300])==3,"stable ties and invalid latency ignored");
        var missing=auto.WithPing(report with {Ms=new int?[auto.Nodes.Count]});
        Throws(()=>missing.Choose(),"unresponsive servers are never auto-selected");
        Throws(()=>(auto with {Ping=report with {Ms=[1]}}).Validate(),"reject stale ping count");
        var path=Path.Combine(Directory.CreateDirectory(".cache/tests").FullName,Guid.NewGuid().ToString("N"));
        var store=new SubscriptionStore(path);
        try
        {
            store.Save(auto);
            var reloaded=store.Load()!;
            Check(reloaded.Automatic && reloaded.Choose().Identity==auto.Selected.Identity &&
                reloaded.Ping!.Ms.SequenceEqual(report.Ms),"encrypted ping results survive restart");
            var refreshed=sub.PreserveSelection(auto);
            Check(refreshed.NeedsPing(false) && PingTest.Priority(refreshed,false).SequenceEqual(new[]{5,1,4}),
                "refresh retains priority but requires new measurements");
            var reversed=(sub with {Nodes=sub.Nodes.AsEnumerable().Reverse().ToList()}).PreserveSelection(auto);
            Check(PingTest.Priority(reversed,false).SequenceEqual(new[]{2,6,3}),"priorities mapped by server after reorder");
        }
        finally{File.Delete(store.FileName);if(Directory.Exists(path))Directory.Delete(path);}
    }

    sealed class PingResponse(int failAt=-1):HttpMessageHandler
    {
        internal int Calls;
        // The connection is set up during the first answer, the second one is lucky, the third one is ordinary.
        internal readonly List<double> Took=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel)
        {
            if(request.RequestUri!.AbsoluteUri!=PingTest.Target)throw new Exception("unexpected ping target");
            var timer=System.Diagnostics.Stopwatch.StartNew();
            await Task.Delay(Calls switch{0=>400,1=>1,_=>120},cancel);
            Took.Add(timer.Elapsed.TotalMilliseconds);
            return new HttpResponseMessage(++Calls==failAt?HttpStatusCode.Redirect:HttpStatusCode.NoContent);
        }
    }

    // A server that takes the request and never answers.
    sealed class SilentResponse:HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel){await Task.Delay(Timeout.Infinite,cancel);throw new InvalidOperationException();}
    }

    static async Task PingNetwork()
    {
        // These two run next to all the others: they have to give up by themselves after 6 or 7 seconds.
        using var quiet=new HttpClient(new SilentResponse()){Timeout=Timeout.InfiniteTimeSpan};
        var silent=PingTest.Sample(quiet,default);var dark=PingTest.VideoSample(quiet,default);
        var video=Settings.Factory().Profile();
        video.Rules[0].Mode=Route.Vpn;
        Check(PingTest.YouTubeRule(video)==video.Rules[0],"auto video routing for dedicated VPN rule");
        video.Rules[0].ServerId=Profile.NodeKey(Demo().Nodes[0]);
        Check(PingTest.YouTubeRule(video)==null,"never change a pinned YouTube server");
        video.Rules[0].ServerId="";
        video.Rules.Add(Rule.Create("exception","i.ytimg.com",Route.Direct));
        Check(PingTest.YouTubeRule(video)==null,"respect YouTube preview exceptions");
        video.Rules.RemoveAt(video.Rules.Count-1);
        video.Rules[0].Apps=["browser.exe"];
        Check(PingTest.YouTubeRule(video)==null,"do not reassign the whole browser");
        foreach(int failure in new[]{0,1,2,3,-2,-3})
        {
            var answers=new VideoResponse(failure);
            using var videoClient=new HttpClient(answers);
            Check(await PingTest.VideoSample(videoClient,default)==(failure==0) && answers.Seen.Count==(failure<0?2:failure==0?3:failure) &&
                answers.Seen.SequenceEqual(new[]{"www.youtube.com","i.ytimg.com","www.youtube.com"}.Take(answers.Seen.Count)),"YouTube check stage "+failure);
        }
        var ok=new PingResponse();
        using(var client=new HttpClient(ok))
        {
            int? result=await PingTest.Sample(client,default);
            var took=ok.Took.Order().ToArray();
            Check(ok.Calls==3 && result>=(int)took[1] && result<took[2],$"the median of three HTTPS samples: {result} ms of {string.Join(", ",ok.Took.Select(x=>(int)x))}");
        }
        using(var client=new HttpClient(new PingResponse(2)))
            Check(await PingTest.Sample(client,default)==null,"redirect fails ping even after first success");
        var ms=await PingTest.Collect(4,async (index,ct)=>{
            await Task.Delay((4-index)*5,ct);
            return index==2?null:index+3;
        },null,default);
        Check(ms.SequenceEqual(new int?[]{3,4,null,6}),"concurrent ping results preserve server index");
        using var cancel=new CancellationTokenSource();
        try
        {
            await PingTest.Collect(8,(_,_)=>{cancel.Cancel();return Task.FromResult<int?>(1);},null,cancel.Token);
            throw new Exception("cancelled ping returned a partial report");
        }
        catch(OperationCanceledException){Check(true,"cancelled ping cannot replace the last report");}

        var test=new PingTest(Engines.FreePort());
        var json=test.Configuration(Demo().Nodes);
        await Engines.Check(test.Configuration(Demo().Nodes,true));
        await Engines.Check(json);
        var config=JsonNode.Parse(json)!;
        Check(config["inbounds"]![0]!["listen"]!.ToString()=="127.0.0.1" &&
            config["inbounds"]![0]!["users"]!.AsArray().Count==8 &&
            !json.Contains("\"type\":\"tun\"") && !json.Contains("\"type\":\"direct\"") &&
            config["route"]!["rules"]!.AsArray().Last()!["action"]!.ToString()=="reject","ping uses only authenticated local SOCKS and VLESS");
        // Exercise real SOCKS credentials and per-user routing without any external traffic.
        // Replace the VLESS servers with two independent local HTTP responders.
        using var a=new TcpListener(IPAddress.Loopback,0);
        using var b=new TcpListener(IPAddress.Loopback,0);
        a.Start();b.Start();
        var rules=config["route"]!["rules"]!.AsArray();
        config["outbounds"]=new JsonArray();
        for(int i=0;i<2;i++)
        {
            var rule=rules[i]!;
            var tag=rule["outbound"]!.GetValue<string>();
            config["outbounds"]!.AsArray().Add(new JsonObject{["type"]="direct",["tag"]=tag});
            rule["override_address"]="127.0.0.1";
            rule["override_port"]=((IPEndPoint)(i==0?a:b).LocalEndpoint).Port;
            rule["domain"]="fixture.invalid";
        }
        while(rules.Count>3)rules.RemoveAt(2);
        config["dns"]=null;
        config["route"]!.AsObject().Remove("default_domain_resolver");
        using var child=await Engines.StartCore(config.ToJsonString());
        using var bound=new CancellationTokenSource(6500);
        async Task Reply(TcpListener server,string message)
        {
            using var peer=await server.AcceptTcpClientAsync(bound.Token);
            using var stream=peer.GetStream();
            using var reader=new StreamReader(stream,Encoding.ASCII,leaveOpen:true);
            while(await reader.ReadLineAsync(bound.Token) is {Length:>0}){}
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 1\r\nConnection: close\r\n\r\n"+message),bound.Token);
        }
        var first=Reply(a,"a");var second=Reply(b,"b");
        using var left=test.Client(0);
        using var right=test.Client(1);
        const string fixture="http://fixture.invalid:443/";
        var values=await Task.WhenAll(right.GetStringAsync(fixture,bound.Token),left.GetStringAsync(fixture,bound.Token));
        await Task.WhenAll(first,second);
        Check(values.SequenceEqual(new[]{"b","a"}),"separate SOCKS credentials actually reach their own test server");
        Check(await silent.WaitAsync(TimeSpan.FromSeconds(30))==null && !await dark.WaitAsync(TimeSpan.FromSeconds(30)),"a silent server does not hold the test");
    }

    sealed class VideoResponse(int failure):HttpMessageHandler
    {
        int step;
        internal readonly List<string> Seen=[];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel)
        {
            ++step;Seen.Add(request.RequestUri!.Host);
            if(step==2)
            {
                var response=new HttpResponseMessage(HttpStatusCode.OK){
                    // A JPEG starts with three known bytes. A page with an apology may pass for a picture by its type only.
                    Content=new ByteArrayContent(failure switch{2=>[0,1,2],-2=>[255,1,2],-3=>[255,216,2],_=>[255,216,255]})};
                response.Content.Headers.ContentType=new("image/jpeg");
                return Task.FromResult(response);
            }
            return Task.FromResult(new HttpResponseMessage(step==failure?HttpStatusCode.BadGateway:HttpStatusCode.NoContent));
        }
    }
}
