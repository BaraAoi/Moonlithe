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
// exactly one typed VLESS outbound, even if several nodes share an IP and port.
internal sealed class PingTest
{
    internal const string Target="https://www.gstatic.com/generate_204";
    internal const string NoAnswer="Ни один сервер не прошёл тест пинга. Проверь сеть или повтори тест. Автовыбор не запустит VPN без ответа.";
    readonly int port;
    readonly string password=Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    internal PingTest(int port)=>this.port=port;
    static string Tag(int i)=>"probe-"+i;

    internal string Configuration(IReadOnlyList<VlessNode> nodes)
    {
        if(nodes.Count is <1 or >SubscriptionParser.MaxNodes)throw new InvalidDataException("Проверь список серверов.");
        var rules=new List<object>();
        for(int i=0;i<nodes.Count;i++)
            rules.Add(new {auth_user=new[]{Tag(i)},network="tcp",domain="www.gstatic.com",port=443,
                action="route",outbound=Tag(i)});
        rules.Add(new {action="reject"});
        return JsonSerializer.Serialize(new{
            log=new {level="info",timestamp=false},
            dns=new {servers=new[]{new {type="https",tag="plain-doh",server="1.1.1.1",
                tls=new{enabled=true,server_name="cloudflare-dns.com"}}}},
            inbounds=new[]{new {type="socks",tag="ping-in",listen="127.0.0.1",listen_port=port,
                users=nodes.Select((_,i)=>new {username=Tag(i),password}).ToArray()}},
            outbounds=nodes.Select((node,i)=>node.Outbound(Tag(i))).ToArray(),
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
            new ParallelOptions{MaxDegreeOfParallelism=8,CancellationToken=cancel},async (index,ct)=>{
                ms[index]=await probe(index,ct);
                ct.ThrowIfCancellationRequested();
                progress?.Report(new(index,ms[index]));
            });
        cancel.ThrowIfCancellationRequested();
        return ms;
    }

    internal static int[] Priority(Subscription sub,bool viaHapp)=>
        sub.Ping is {Best:not null} p && p.ViaHapp==viaHapp && p.Checked<=DateTimeOffset.UtcNow
        ?p.Order().Where(i=>p.Ms[i]>0).Take(3).ToArray():[];

    internal static async Task<PingReport> Run(Subscription sub,IProgress<PingResult>? progress,CancellationToken cancel,
        bool automatic=false,Action? fallback=null)
    {
        sub.EnsureCurrent();
        cancel.ThrowIfCancellationRequested();
        var viaHapp=TunnelGuard.HappActive();
        var top=automatic?Priority(sub,viaHapp):[];
        if(top.Length>0 && top.Length<sub.Nodes.Count)
        {
            var subset=sub with {Nodes=top.Select(i=>sub.Nodes[i]).ToList(),Index=0,Ping=null};
            var report=await Run(subset,null,cancel);
            if(report.ViaHapp!=viaHapp)throw new InvalidDataException("Сеть изменилась во время проверки.");
            if(report.Best!=null)
            {
                var mapped=new int?[sub.Nodes.Count];
                for(int i=0;i<top.Length;i++)mapped[top[i]]=report.Ms[i];
                return report with {Ms=mapped};
            }
            fallback?.Invoke();
        }
        var test=new PingTest(Engines.FreePort());
        var json=test.Configuration(sub.Nodes);
        using var core=await Engines.StartCore(json);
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
