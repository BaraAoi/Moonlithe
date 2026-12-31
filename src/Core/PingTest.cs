using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace Moonlithe;

internal sealed record PingReport(DateTimeOffset Checked,bool ViaHapp,int?[] Ms)
{
    public bool Recheck {get;init;}
    [JsonIgnore] public int? Best=>Ms.Any(v=>v>0)?Subscription.Fastest(Ms):null;
    [JsonIgnore] public int Successes=>Ms.Count(v=>v>0);
    internal bool Fresh(bool viaHapp,DateTimeOffset now)=>!Recheck && ViaHapp==viaHapp && Best!=null &&
        Checked<=now && now-Checked<TimeSpan.FromMinutes(2);
    internal IEnumerable<int> Order()=>Enumerable.Range(0,Ms.Length).OrderBy(i=>Ms[i]??int.MaxValue);
}

internal readonly record struct PingResult(int Index,int? Milliseconds);

// One temporary authenticated loopback listener. Each SOCKS user is bound to
// exactly one typed outbound, even if several nodes share an IP and port.
internal sealed class PingTest
{
    internal const string Target="https://www.gstatic.com/generate_204";
    internal const string NoAnswer="Ни один сервер не прошёл тест пинга. Проверь сеть или повтори тест. Автовыбор не запустит VPN без ответа.";
    readonly int port;
    readonly string password=Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    internal PingTest(int port)=>this.port=port;
    static string Tag(int i)=>"probe-"+i;

    internal string Configuration(IReadOnlyList<VpnNode> nodes,bool youtube=false,Relay? relay=null)
    {
        if(nodes.Count is <1 or >Subscription.MaxTotal)throw new InvalidDataException("Проверь список серверов.");
        var rules=new List<object>();
        for(int i=0;i<nodes.Count;i++)
            rules.Add(new {auth_user=new[]{Tag(i)},network="tcp",domain=youtube?new[]{"www.youtube.com","i.ytimg.com"}:new[]{"www.gstatic.com"},port=443,
                action="route",outbound=Tag(i)});
        rules.Add(new {action="reject"});
        var (outbounds,endpoints)=VpnNode.Build(nodes,Tag,relay);
        return JsonSerializer.Serialize(new{
            log=new {level="info",timestamp=false},
            dns=new {servers=new[]{new {type="https",tag="plain-doh",server="1.1.1.1",
                tls=new{enabled=true,server_name="cloudflare-dns.com"}}}},
            inbounds=new[]{new {type="socks",tag="ping-in",listen="127.0.0.1",listen_port=port,
                users=nodes.Select((_,i)=>new {username=Tag(i),password}).ToArray()}},
            outbounds,endpoints,
            route=new {default_domain_resolver="plain-doh",rules}
        });
    }

    internal HttpClient Client(int index)
    {
        var proxy=new WebProxy($"socks5://127.0.0.1:{port}"){Credentials=new NetworkCredential(Tag(index),password)};
        return new HttpClient(new SocketsHttpHandler{Proxy=proxy,UseProxy=true,AllowAutoRedirect=false,
            UseCookies=false,MaxConnectionsPerServer=1,MaxResponseHeadersLength=16}){Timeout=Timeout.InfiniteTimeSpan};
    }

    // Three 204 responses on the same connection. The median suppresses the initial
    // TCP + TLS setup and one-off spikes. An early disconnect is not a low ping.
    internal static async Task<int?> Sample(HttpClient client,CancellationToken cancel)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(7));
        int[] values=new int[3];
        try
        {
            for(int i=0;i<values.Length;i++)
            {
                var timer=Stopwatch.StartNew();
                using var response=await client.GetAsync(Target,HttpCompletionOption.ResponseHeadersRead,limit.Token);
                if(response.StatusCode!=HttpStatusCode.NoContent)return null;
                values[i]=Math.Max(1,(int)Math.Round(timer.Elapsed.TotalMilliseconds));
            }
            Array.Sort(values);
            return values[1];
        }
        catch(Exception e) when (e is IOException or SocketException or HttpRequestException or OperationCanceledException)
        {cancel.ThrowIfCancellationRequested();return null;}
    }

    internal static async Task<int?[]> Collect(int count,Func<int,CancellationToken,Task<int?>> probe,
        IProgress<PingResult>? progress,CancellationToken cancel)
    {
        var ms=new int?[count];
        await Parallel.ForEachAsync(Enumerable.Range(0,count),
            new ParallelOptions{MaxDegreeOfParallelism=Math.Clamp(count/12,8,24),CancellationToken=cancel},async (index,ct)=>{
                ms[index]=await probe(index,ct);
                ct.ThrowIfCancellationRequested();
                progress?.Report(new(index,ms[index]));
            });
        cancel.ThrowIfCancellationRequested();
        return ms;
    }

    internal static int[] Priority(Subscription sub,bool viaHapp)=>
        sub.Ping is {Best:not null} p && p.ViaHapp==viaHapp && p.Checked<=DateTimeOffset.UtcNow
        ?sub.Ranked(p).Take(3).ToArray():[];

    // Keep an explicit server choice intact. A match is only eligible if
    // all tested addresses use this one YouTube rule and nothing unrelated.
    internal static Rule? YouTubeRule(Profile p)
    {
        var known=Settings.YouTube.Split(',');
        Rule? Match(string host)=>p.Domains().FirstOrDefault(d=>host==d.Domain ||
            host.EndsWith("."+d.Domain,StringComparison.Ordinal)).Rule;
        var r=Match("www.youtube.com");
        return r is {Mode:Route.Vpn,ServerId:"",Apps.Length:0,Addresses.Length:0} &&
            Match("i.ytimg.com")==r && r.Domains.All(known.Contains)?r:null;
    }

    internal static async Task<bool> VideoSample(HttpClient client,CancellationToken cancel)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(6));
        try
        {
            foreach(var address in new[]{"https://www.youtube.com/generate_204",
                "https://i.ytimg.com/vi/aqz-KE-bpKQ/hqdefault.jpg","https://www.youtube.com/generate_204"})
            {
                using var response=await client.GetAsync(address,HttpCompletionOption.ResponseHeadersRead,limit.Token);
                if(address.EndsWith("204"))
                {
                    if(response.StatusCode!=HttpStatusCode.NoContent)return false;
                }
                else
                {
                    if(response.StatusCode!=HttpStatusCode.OK || response.Content.Headers.ContentType?.MediaType!="image/jpeg")return false;
                    using var stream=await response.Content.ReadAsStreamAsync(limit.Token);
                    byte[] signature=new byte[3];
                    await stream.ReadExactlyAsync(signature,limit.Token);
                    if(signature[0]!=255 || signature[1]!=216 || signature[2]!=255)return false;
                }
            }
            return true;
        }
        catch(Exception ex) when(ex is IOException or HttpRequestException or SocketException or OperationCanceledException)
        {cancel.ThrowIfCancellationRequested();return false;}
    }

    internal static async Task<string?> VideoServer(Subscription sub,CancellationToken cancel)
    {
        sub.EnsureCurrent();
        var named=sub.Named().Select(x=>x.Node).ToHashSet();
        var candidates=Priority(sub,TunnelGuard.HappActive()).Select(i=>sub.Nodes[i]).Where(named.Contains).ToArray();
        if(candidates.Length==0)return null;
        var test=new PingTest(Engines.FreePort());
        using var core=await Engines.StartCore(candidates,relay=>test.Configuration(candidates,true,relay));
        using var life=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        async Task<bool> Probe(int i)
        {
            using var client=test.Client(i);
            return await VideoSample(client,life.Token);
        }
        var checks=Enumerable.Range(0,candidates.Length).Select(Probe).ToArray();
        try
        {
            for(int i=0;i<checks.Length;i++)
                if(await checks[i])return Profile.NodeKey(candidates[i]);
            return null;
        }
        finally
        {
            life.Cancel();
            try{await Task.WhenAll(checks);}catch(OperationCanceledException){}
        }
    }

    internal static async Task<PingReport> Run(Subscription sub,IProgress<PingResult>? progress,CancellationToken cancel,
        bool automatic=false,Action? fallback=null)
    {
        if(sub.Origins.All(x=>x.Expired))sub.EnsureCurrent();
        cancel.ThrowIfCancellationRequested();
        var viaHapp=TunnelGuard.HappActive();
        // The best servers of the last test first, then the chosen country or subscription, then everything.
        int[] top=automatic?Priority(sub,viaHapp):[],area=automatic && (sub.Area!=""||sub.Only!=null)?Enumerable.Range(0,sub.Nodes.Count).Where(sub.Allowed).ToArray():[];
        foreach(var part in new[]{top,area}.Where(x=>x.Length>0 && x.Length<sub.Nodes.Count))
        {
            var subset=sub with {Nodes=part.Select(i=>sub.Nodes[i]).ToList(),Index=0,Ping=null,Parts=null,Only=null,Area=""};
            var report=await Run(subset,null,cancel);
            if(report.ViaHapp!=viaHapp)throw new InvalidDataException("Сеть изменилась во время проверки.");
            if(report.Best!=null || part==area)
            {
                var mapped=new int?[sub.Nodes.Count];
                for(int i=0;i<part.Length;i++)mapped[part[i]]=report.Ms[i];
                return report with {Ms=mapped};
            }
            fallback?.Invoke();
        }
        var test=new PingTest(Engines.FreePort());
        using var core=await Engines.StartCore(sub.Nodes,relay=>test.Configuration(sub.Nodes,relay:relay));
        var values=await Collect(sub.Nodes.Count,async (index,ct)=>{
            using var client=test.Client(index);
            return await Sample(client,ct);
        },progress,cancel);
        if(core.Exited)throw new InvalidDataException("Движок остановился до окончания теста. Повтори проверку.");
        if(viaHapp!=TunnelGuard.HappActive())
            throw new InvalidDataException("Подключение Happ изменилось во время теста. Измерь пинг ещё раз.");
        return new(DateTimeOffset.UtcNow,viaHapp,values);
    }
}
