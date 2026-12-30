using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace Moonlithe;

internal sealed record Subscription
{
    public string Title {get;init;}="Подписка VLESS";
    public string? Source {get;init;}
    public List<VlessNode> Nodes {get;init;}=[];
    public int Index {get;init;}
    public bool Automatic {get;init;}
    public bool Refresh {get;init;}
    public int Interval {get;set;}=12;
    public bool Active {get;init;}
    public int Skipped {get;init;}
    public DateTimeOffset Updated {get;init;}
    public DateTimeOffset? Expires {get;set;}
    public long? Total {get;set;}
    public long? Download {get;set;}
    public long? Upload {get;set;}
    public bool DeviceLimit {get;init;}
    public bool SendDeviceId {get;init;}

    [JsonIgnore] public VlessNode Selected=>Nodes[Index];
    [JsonIgnore] public string Choice=>Automatic?"Автовыбор":Selected.Caption;
    [JsonIgnore] public bool Expired=>Expires<=DateTimeOffset.UtcNow;
    [JsonIgnore] public string Usage
    {
        get
        {
            static string Size(long bytes)=>$"{bytes/1073741824.0:0.##} ГБ";
            List<string> parts=[];
            if(Download!=null||Upload!=null)parts.Add("Использовано "+Size((Download??0)+(Upload??0))+(Total is long total?" из "+Size(total):""));
            else if(Total is long t)parts.Add("Лимит "+Size(t));
            if(Expires is DateTimeOffset end)parts.Add((Expired?"Истекла ":"До ")+end.ToLocalTime().ToString("dd.MM.yyyy"));
            return parts.Count>0?string.Join("    ·    ",parts):"Нет данных о сроке и трафике";
        }
    }

    internal void Validate()
    {
        if(Nodes.Count is <1 or >SubscriptionParser.MaxNodes || Index<0 || Index>=Nodes.Count || Interval is <1 or >168)
            throw new InvalidDataException("Проверь список серверов подписки.");
        if(Source!=null)SubscriptionParser.Link(Source);
        if(Source==null && (Refresh||SendDeviceId))throw new InvalidDataException("Источник для обновлений не задан.");
        foreach(var n in Nodes)n.Validate();
    }

    internal Subscription PreserveSelection(Subscription old)
    {
        int position=Nodes.FindIndex(n=>n.Identity==old.Selected.Identity);
        if(position<0)
        {
            var key=old.Selected.SelectionKey;
            var same=Enumerable.Range(0,Nodes.Count).Where(i=>Nodes[i].SelectionKey==key).Take(2).ToArray();
            if(same.Length==1)position=same[0];
        }
        if(position<0 && !old.Automatic)
            throw new InvalidDataException("Выбранный сервер исчез из списка. Оставил предыдущий профиль. Для замены импортируй список заново.");
        return this with {Source=old.Source,Index=Math.Max(0,position),Automatic=old.Automatic,Active=old.Active,
            Refresh=old.Refresh,SendDeviceId=old.SendDeviceId};
    }

    internal static async Task<int?[]> Measure(IEnumerable<VlessNode> nodes,CancellationToken cancel)
    {
        var list=nodes.ToArray();
        using var max=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        max.CancelAfter(TimeSpan.FromSeconds(25));
        int?[] ms=new int?[list.Length];
        // Repeated country aliases can represent one physical server.
        var groups=Enumerable.Range(0,list.Length).GroupBy(i=>(list[i].Host,list[i].Port));
        try
        {
            await Parallel.ForEachAsync(groups,new ParallelOptions{MaxDegreeOfParallelism=6,CancellationToken=max.Token},
                async (group,token)=>{
                    var latency=await list[group.First()].Latency(token);
                    foreach(var i in group)ms[i]=latency;
                });
        }
        catch(OperationCanceledException) when(!cancel.IsCancellationRequested){}
        return ms;
    }
    internal static int Fastest(int?[] ms)
    {
        int best=-1;
        for(int i=0;i<ms.Length;i++)
            if(ms[i]!=null && (best<0 || ms[i]<ms[best]))best=i;
        if(best<0)throw new InvalidDataException("Серверы не ответили на TCP-проверку. Проверь подключение или выбери сервер вручную.");
        return best;
    }
    internal async Task<VlessNode> Choose(CancellationToken cancel)
    {
        if(Expired)throw new InvalidDataException("Срок подписки истёк. Обнови список серверов.");
        if(!Automatic)return Selected;
        return Nodes[Fastest(await Measure(Nodes,cancel))];
    }
}

internal static class SubscriptionClient
{
    internal static readonly string[] Fields=["subscription-userinfo","profile-update-interval","profile-title",
        "x-hwid-active","x-hwid-max-devices-reached","x-hwid-limit","x-hwid-not-supported"];
    static SocketsHttpHandler Transport()=>new()
    {
        UseProxy=false,UseCookies=false,AllowAutoRedirect=false,AutomaticDecompression=DecompressionMethods.All,
        MaxResponseHeadersLength=32,ConnectTimeout=TimeSpan.FromSeconds(9),
        ConnectCallback=async (ctx,ct)=>{
            var target=ctx.DnsEndPoint;
            var addresses=await PublicTarget.Resolve(target.Host,ct);
            var socket=new Socket(SocketType.Stream,ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(addresses,target.Port,ct);
                return new NetworkStream(socket,ownsSocket:true);
            }
            catch{socket.Dispose();throw;}
        }
    };

    internal static async Task<Subscription> Fetch(string url,bool sendDevice,CancellationToken ct,
        HttpMessageHandler? testHandler=null)
    {
        var uri=SubscriptionParser.Link(url);
        using var client=new HttpClient(testHandler??Transport()){Timeout=TimeSpan.FromSeconds(18),
            MaxResponseContentBufferSize=SubscriptionParser.MaxBytes};
        using var request=new HttpRequestMessage(HttpMethod.Get,uri);
        request.Headers.UserAgent.ParseAdd("Moonlithe/0.3.1 (Windows; sing-box/1.14.12)");
        request.Headers.Accept.ParseAdd("application/json, text/plain, */*;q=0.1");
        // New installation identifier, scoped to this origin. Never read or imitate Happ's HWID.
        if(sendDevice)request.Headers.Add("x-hwid",SubscriptionStore.DeviceFor(uri));
        try
        {
            using var response=await client.SendAsync(request,ct);
            var headers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(string k in Fields)
                if(response.Headers.TryGetValues(k,out var v))headers[k]=string.Join(";",v);
            SubscriptionParser.CheckResponse((int)response.StatusCode,headers);
            var data=await response.Content.ReadAsByteArrayAsync(ct);
            return SubscriptionParser.Parse(new UTF8Encoding(false,true).GetString(data),headers)
                with {Source=url,SendDeviceId=sendDevice,Refresh=true};
        }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested)
        {throw new InvalidDataException("Провайдер не ответил за 18 секунд. Повтори попытку позже.");}
        catch(HttpRequestException){throw new InvalidDataException("Не удалось получить подписку по HTTPS. Проверь доступность адреса и размер ответа.");}
        catch(DecoderFallbackException){throw new InvalidDataException("Нужны данные в UTF-8.");}
    }
    internal static async Task CheckEngine(Subscription data)
    {
        data.Validate();
        // One parse-only call for all servers; no listeners, DNS lookups, or external traffic.
        string json=JsonSerializer.Serialize(new{
            dns=new {servers=new[]{new {type="local",tag="plain-doh"}}},
            outbounds=data.Nodes.Select((x,i)=>x.Outbound("node-"+i)).ToArray()
        });
        try{await Task.Run(()=>Engines.Check(json));}
        catch(InvalidDataException){throw new InvalidDataException("sing-box отклонил параметры сервера. Предыдущий профиль сохранён.");}
    }

    internal static async Task<Subscription> Update(Subscription old,CancellationToken cancel)
    {
        var next=await Fetch(old.Source??throw new InvalidDataException("Это локальный файл."),old.SendDeviceId,cancel);
        var merged=next.PreserveSelection(old);
        await CheckEngine(merged);
        return merged;
    }
}

// Separate from both settings.json and the public export of routing rules.
// All temporary files are ciphertext protected for the current Windows user.
internal sealed class SubscriptionStore
{
    internal const string EditorLock=@"Local\Moonlithe.SubscriptionManager";
    static readonly string DefaultFolder=Path.GetDirectoryName(Vault.DefaultPath)!;
    readonly string folder;
    internal SubscriptionStore(string? directory=null)=>folder=directory??DefaultFolder;
    internal string FileName=>Path.Combine(folder,"subscription.dpapi");
    internal string Pending=>Path.Combine(folder,"pending-vless.dpapi");
    const string Purpose="Moonlithe:vless:v1",PendingPurpose="Moonlithe:import:v1";

    static byte[] Read(string path,string tag)
    {
        if(new FileInfo(path).Length>4*1024*1024)throw new InvalidDataException("Профиль слишком большой.");
        return ProtectedData.Unprotect(File.ReadAllBytes(path),Encoding.UTF8.GetBytes(tag),DataProtectionScope.CurrentUser);
    }
    static void Write(string path,byte[] plain,string tag,bool replace=true)
    {
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            var data=ProtectedData.Protect(plain,Encoding.UTF8.GetBytes(tag),DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(tmp,data);
            File.Move(tmp,path,replace);
        }
        finally{CryptographicOperations.ZeroMemory(plain);if(File.Exists(tmp))File.Delete(tmp);}
    }

    internal Subscription? Load()
    {
        if(!File.Exists(FileName))return null;
        var plain=Read(FileName,Purpose);
        try
        {
            var data=JsonSerializer.Deserialize<Subscription>(plain)??throw new InvalidDataException("Не удалось прочитать подписку.");
            data.Validate();
            return data;
        }
        finally{CryptographicOperations.ZeroMemory(plain);}
    }
    internal void Save(Subscription data)
    {
        data.Validate();
        Write(FileName,JsonSerializer.SerializeToUtf8Bytes(data),Purpose);
    }
    internal void SavePending(string url)
    {
        SubscriptionParser.Link(url);
        Write(Pending,Encoding.UTF8.GetBytes(url),PendingPurpose);
    }
    internal string PendingUrl()
    {
        var plain=Read(Pending,PendingPurpose);
        try {var url=Encoding.UTF8.GetString(plain);SubscriptionParser.Link(url);return url;}
        finally{CryptographicOperations.ZeroMemory(plain);}
    }
    internal static string DeviceFor(Uri uri,string? directory=null)
    {
        string path=Path.Combine(directory??DefaultFolder,"subscription-installation.dpapi");
        const string purpose="Moonlithe:subscription-installation:v1";
        if(!File.Exists(path))
        {
            try{Write(path,RandomNumberGenerator.GetBytes(32),purpose,false);}
            catch(IOException) when(File.Exists(path)){}
        }
        byte[] key=Read(path,purpose);
        try{return Convert.ToHexString(HMACSHA256.HashData(key,Encoding.UTF8.GetBytes(uri.GetLeftPart(UriPartial.Authority))));}
        finally{CryptographicOperations.ZeroMemory(key);}
    }
}
