using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace Moonlithe;

// What a provider says about its list, and how the list is kept fresh.
internal record Origin
{
    public string Title {get;init;}="Подписка";
    // The user has given the name, so an update does not bring the one of the provider back.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public bool OwnTitle {get;init;}
    public string? Source {get;init;}
    public bool Refresh {get;init;}
    public int Interval {get;set;}=12;
    public int Skipped {get;init;}
    public DateTimeOffset Updated {get;init;}
    public DateTimeOffset? Expires {get;set;}
    public long? Total {get;set;}
    public long? Download {get;set;}
    public long? Upload {get;set;}
    public bool DeviceLimit {get;init;}
    public bool SendDeviceId {get;init;}

    [JsonIgnore] public bool Expired=>Expires<=DateTimeOffset.UtcNow;
    [JsonIgnore] internal bool Due=>Source!=null && Refresh && Updated.AddHours(Interval)<=DateTimeOffset.UtcNow;
    static string Size(long bytes)=>$"{bytes/1073741824.0:0.##} ГБ";
    [JsonIgnore] public string Traffic=>Download!=null||Upload!=null?"Использовано "+Size((Download??0)+(Upload??0))+(Total is long total?" из "+Size(total):""):Total is long limit?"Лимит "+Size(limit):"";
    [JsonIgnore] public string Term=>Expires is DateTimeOffset end?(Expired?"Истекла ":"До ")+end.ToLocalTime().ToString("dd.MM.yyyy"):"";
    [JsonIgnore] public string Usage
    {
        get
        {
            string both=string.Join("    ·    ",new[]{Traffic,Term}.Where(x=>x!=""));
            return both==""?"Нет данных о сроке и трафике":both;
        }
    }
    // The link is a password. A record would print it together with everything else.
    public sealed override string ToString()=>Title;
    protected void ValidateOrigin()
    {
        if(Title==null || Interval is <1 or >168)throw new InvalidDataException("Проверь список серверов подписки.");
        if(Source!=null)SubscriptionParser.Link(Source);
        if(Source==null && (Refresh||SendDeviceId))throw new InvalidDataException("Источник для обновлений не задан.");
    }
}

// One of several subscriptions. Its servers stand together in the common list.
internal sealed record Part : Origin
{
    public int Count {get;init;}
    public Part(){}
    internal Part(Origin about,int count):base(about)=>Count=count;
    internal void Validate(){ValidateOrigin();if(Count is <1 or >SubscriptionParser.MaxNodes)throw new InvalidDataException("Проверь список серверов подписки.");}
}

// One subscription, or several of them as one list: then Parts tells which servers belong to which.
// The choice, the ping, the map and the rules work with the common list and do not count subscriptions.
internal sealed record Subscription : Origin
{
    internal const int MaxTotal=1024;
    public List<VpnNode> Nodes {get;init;}=[];
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public List<Part>? Parts {get;init;}
    public int Index {get;init;}
    public bool Automatic {get;init;}
    // A country code: the automatic choice stays inside this country. Empty means the whole list.
    public string Area {get;init;}="";
    // The automatic choice stays inside this subscription. Null means all of them.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public int? Only {get;init;}
    public bool Active {get;init;}
    public PingReport? Ping {get;init;}

    public Subscription(){}
    Subscription(Origin about):base(about){}

    [JsonIgnore] public VpnNode Selected=>Nodes[Index];
    [JsonIgnore] internal IReadOnlyList<Origin> Origins=>Parts!=null?Parts:[this];
    int First(int part)=>Parts==null?0:Parts.Take(part).Sum(p=>p.Count);
    internal int PartOf(int node)
    {
        int part=0;
        if(Parts!=null)while(part<Parts.Count-1 && node>=Parts[part].Count)node-=Parts[part++].Count;
        return part;
    }
    internal Origin OriginOf(int node)=>Origins[PartOf(node)];
    bool Within(int i)=>(Area=="" || Countries.Of(Nodes[i]).Code==Area) && (Only==null || PartOf(i)==Only);
    // An expired subscription does not stop the others: its servers are just left out.
    internal bool Usable(int i)=>Parts==null || !OriginOf(i).Expired;
    internal bool Allowed(int i)=>Within(i) && Usable(i);
    // Servers without encryption or certificate checks are only taken when nothing else answers.
    internal IEnumerable<int> Ranked(PingReport ping)=>Enumerable.Range(0,Nodes.Count).Where(i=>ping.Ms[i]>0 && Allowed(i))
        .OrderBy(i=>Nodes[i].Weak).ThenBy(i=>ping.Ms[i]);
    // Old numbers do not move the choice away from a server that works: it waits for the next test.
    [JsonIgnore] internal int? Best=>Ping==null?null:Automatic && Ping.Recheck && Ping.Ms[Index]>0 && Allowed(Index)?Index:Ranked(Ping).Select(i=>(int?)i).FirstOrDefault();
    [JsonIgnore] public string Choice=>!Automatic?Selected.Caption:(Area==""?"Автовыбор":Countries.Get(Area).Name)+
        (Best is int best?$"   ·   {Nodes[best].Caption}   ·   {Ping!.Ms[best]} мс":"");
    // Servers that rules can point to. The same server may come from two subscriptions and is one server then.
    // Two alike inside one list stay ambiguous.
    internal IEnumerable<(string Key,VpnNode Node,Origin From)> Named()=>
        Enumerable.Range(0,Nodes.Count).GroupBy(i=>Profile.NodeKey(Nodes[i]))
            .Where(g=>g.GroupBy(PartOf).All(p=>p.Count()==1))
            .Select(g=>(g.Key,g.OrderByDescending(Usable).First())).Select(x=>(x.Key,Nodes[x.Item2],OriginOf(x.Item2)));

    internal void Validate()
    {
        if(Nodes.Count is <1 or >MaxTotal || Parts==null && Nodes.Count>SubscriptionParser.MaxNodes || Index<0 || Index>=Nodes.Count)
            throw new InvalidDataException(Nodes.Count>MaxTotal?$"Во всех подписках вместе может быть до {MaxTotal} серверов. Удали лишнюю подписку.":"Проверь список серверов подписки.");
        ValidateOrigin();
        if(Parts!=null)
        {
            foreach(var part in Parts)part.Validate();
            if(Parts.Count<2 || Parts.Sum(p=>p.Count)!=Nodes.Count)throw new InvalidDataException("Проверь список подписок.");
        }
        if(Only!=null && (Parts==null || Only<0 || Only>=Parts.Count))throw new InvalidDataException("Проверь список подписок.");
        if(Ping!=null && (Ping.Ms==null || Ping.Ms.Length!=Nodes.Count || Ping.Ms.Any(m=>m is <=0 or >60000)))
            throw new InvalidDataException("Проверь сохранённые результаты пинга.");
        foreach(var n in Nodes)n.Validate();
        if(Area==null || Area!="" && !Enumerable.Range(0,Nodes.Count).Any(Within))throw new InvalidDataException("В списке больше нет серверов выбранной страны. Выбери другую.");
    }

    // One of the lists as a subscription of its own.
    internal Subscription Take(int part)
    {
        if(Parts==null)return this;
        int from=First(part),count=Parts[part].Count;
        bool here=Index>=from && Index<from+count;
        return new(Parts[part]){Nodes=Nodes.GetRange(from,count),Active=Active,Automatic=Automatic||!here,Index=here?Index-from:0,
            Ping=Ping==null?null:Ping with {Ms=Ping.Ms[from..(from+count)]}};
    }
    // The choice follows its server to the new place, and what is known about the ping stays.
    Subscription Join(List<Subscription> lists,VpnNode chosen,int? only)
    {
        var nodes=lists.SelectMany(x=>x.Nodes).ToList();
        int index=nodes.IndexOf(chosen);
        var last=lists.Select(x=>x.Ping).OfType<PingReport>().MaxBy(x=>x.Checked);
        var ping=last==null?null:last with {Ms=lists.SelectMany(x=>x.Ping?.Ms??new int?[x.Nodes.Count]).ToArray(),
            Recheck=lists.Any(x=>x.Ping==null || x.Ping.Recheck)};
        bool several=lists.Count>1;
        var joined=new Subscription(several?new Origin{Title=Ui.Count(lists.Count,"подписка","подписки","подписок"),Updated=lists.Max(x=>x.Updated)}:lists[0])
        {
            Nodes=nodes,Parts=several?lists.Select(x=>new Part(x,x.Nodes.Count)).ToList():null,
            Index=Math.Max(0,index),Automatic=Automatic||index<0,Area=index<0 && !Automatic?"":Area,Only=several?only:null,Active=Active,Ping=ping
        };
        return index<0 && ping!=null?joined.WithPing(ping):joined;
    }
    List<Subscription> Lists()=>Enumerable.Range(0,Origins.Count).Select(Take).ToList();
    static string Free(string title,IEnumerable<Subscription> others)
    {
        string name=title;
        for(int n=2;others.Any(x=>x.Title==name);n++)name=$"{title} {n}";
        return name;
    }
    internal Subscription Add(Subscription next)
    {
        var lists=Lists();
        lists.Add(next with {Title=Free(next.Title,lists),Ping=null});
        return Join(lists,Selected,Only);
    }
    // next: the same subscription with a fresh list, or another one in its place.
    internal Subscription Put(int part,Subscription next,bool other=false)
    {
        var lists=Lists();
        bool here=PartOf(Index)==part;
        lists[part]=next with {Title=Free(next.Title,lists.Where((_,i)=>i!=part))};
        var joined=Join(lists,!here?Selected:other && !Automatic?new():next.Selected,Only);
        return other?joined.Loosen():joined;
    }
    internal Subscription Rename(int part,string name)
    {
        name=VpnNode.Display(name,"");
        if(name=="" || name==Origins[part].Title)return this;
        name=Free(name,Lists().Where((_,i)=>i!=part));
        return Parts==null?this with {Title=name,OwnTitle=true}:this with {Parts=Parts.Select((p,i)=>i==part?p with {Title=name,OwnTitle=true}:p).ToList()};
    }
    // Only the order changes: the chosen server, the limits and the ping go along with their subscription.
    internal Subscription Move(int from,int to)
    {
        if(Parts==null || from==to)return this;
        var order=Enumerable.Range(0,Parts.Count).ToList();
        order.RemoveAt(from);order.Insert(to,from);
        var places=order.SelectMany(p=>Enumerable.Range(First(p),Parts[p].Count)).ToArray();
        return this with {Parts=order.Select(p=>Parts[p]).ToList(),Nodes=places.Select(i=>Nodes[i]).ToList(),Index=Array.IndexOf(places,Index),
            Only=Only is int only?order.IndexOf(only):null,Ping=Ping==null?null:Ping with {Ms=places.Select(i=>Ping.Ms[i]).ToArray()}};
    }
    internal Subscription? Drop(int part)
    {
        var lists=Lists();
        lists.RemoveAt(part);
        return lists.Count==0?null:Join(lists,Selected,Only==part?null:Only>part?Only-1:Only).Loosen();
    }
    // The chosen country may have gone together with its subscription.
    Subscription Loosen()=>Area!="" && !Enumerable.Range(0,Nodes.Count).Any(Within)?this with {Area=""}:this;

    // The provider may give the same server another address on every request. Without this the
    // manual choice and the rules pinned to a server would be lost with each update.
    static void Follow(List<VpnNode> before,List<VpnNode> now)
    {
        static Dictionary<string,VpnNode> Unique(List<VpnNode> list,Func<VpnNode,string> key)=>
            list.GroupBy(key).Where(g=>g.Count()==1).ToDictionary(g=>g.Key,g=>g.Single());
        var exact=Unique(before,n=>n.Address);
        var alike=Unique(before,n=>n.Likeness);
        var single=Unique(now,n=>n.Likeness);
        foreach(var node in now)
            if((exact.TryGetValue(node.Address,out var same) || single.ContainsKey(node.Likeness) && alike.TryGetValue(node.Likeness,out same))
                && same.SelectionKey!=node.Address)node.Anchor=same.SelectionKey;
    }

    internal Subscription PreserveSelection(Subscription old)
    {
        Follow(old.Nodes,Nodes);
        int position=Nodes.FindIndex(n=>n.Identity==old.Selected.Identity);
        if(position<0)
        {
            var key=old.Selected.SelectionKey;
            var same=Enumerable.Range(0,Nodes.Count).Where(i=>Nodes[i].SelectionKey==key).Take(2).ToArray();
            if(same.Length==1)position=same[0];
        }
        if(position<0 && !old.Automatic)
            throw new InvalidDataException("Выбранный сервер исчез из списка. Оставил предыдущий профиль. Для замены импортируй список заново.");
        PingReport? prior=null;
        if(old.Ping is {Best:not null} measured)
        {
            var known=old.Nodes.Select((node,i)=>(node.SelectionKey,ms:measured.Ms[i]))
                .GroupBy(x=>x.SelectionKey).Where(g=>g.Count()==1).ToDictionary(g=>g.Key,g=>g.Single().ms);
            var values=Nodes.Select(n=>known.GetValueOrDefault(n.SelectionKey)).ToArray();
            if(values.Any(v=>v>0))prior=measured with {Recheck=true,Ms=values};
        }
        return this with {Source=old.Source,Index=Math.Max(0,position),Automatic=old.Automatic,Area=old.Area,Active=old.Active,Ping=prior,
            Refresh=old.Refresh,SendDeviceId=old.SendDeviceId,Title=old.OwnTitle?old.Title:Title,OwnTitle=old.OwnTitle};
    }

    internal static int Fastest(int?[] ms)
    {
        int best=-1;
        for(int i=0;i<ms.Length;i++)
            if(ms[i]>0 && (best<0 || ms[i]<ms[best]))best=i;
        if(best<0)throw new InvalidDataException(PingTest.NoAnswer);
        return best;
    }
    void Refuse(Origin over)=>throw new InvalidDataException(Parts==null?"Срок подписки истёк. Обнови список серверов.":$"Срок подписки «{over.Title}» истёк. Обнови её или выбери сервер другой подписки.");
    internal void EnsureCurrent()
    {
        if(Parts==null || !Automatic){if(OriginOf(Index).Expired)Refuse(OriginOf(Index));}
        else if(Origins.All(x=>x.Expired) || Only is int only && Parts[only].Expired)Refuse(Parts[Only??0]);
    }
    // The servers that rules point to must not belong to an expired subscription either.
    internal void EnsureCurrent(Profile plan)
    {
        foreach(var (key,_,from) in Named())
            if(from.Expired && plan.Rules.Any(r=>r.Mode==Route.Vpn && r.ServerId==key))Refuse(from);
    }
    internal Subscription WithPing(PingReport report)=>this with {Ping=report,
        Index=Automatic && Ranked(report).Select(i=>(int?)i).FirstOrDefault() is int best?best:Index};
    internal bool NeedsPing(bool viaHapp)=>Automatic && (Best==null || Ping?.Fresh(viaHapp,DateTimeOffset.UtcNow)!=true);
    internal VpnNode Choose()
    {
        EnsureCurrent();
        if(!Automatic)return Selected;
        return Nodes[Best??throw new InvalidDataException(PingTest.NoAnswer)];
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
        Uri first=SubscriptionParser.Link(url),uri=first;
        using var client=new HttpClient(testHandler??Transport()){Timeout=TimeSpan.FromSeconds(18),
            MaxResponseContentBufferSize=SubscriptionParser.MaxBytes};
        try
        {
            for(int hop=0;;hop++)
            {
                using var request=new HttpRequestMessage(HttpMethod.Get,uri);
                request.Headers.UserAgent.ParseAdd($"Moonlithe/{Edition.Version} (Windows; sing-box/1.14.12)");
                request.Headers.Accept.ParseAdd("application/json, text/plain, */*;q=0.1");
                // New installation identifier, scoped to this origin. Never read or imitate Happ's HWID.
                if(sendDevice && uri.Authority==first.Authority)request.Headers.Add("x-hwid",SubscriptionStore.DeviceFor(uri));
                using var response=await client.SendAsync(request,ct);
                if((int)response.StatusCode is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is {} location && hop<5)
                {
                    var target=SubscriptionParser.Link(new Uri(uri,location).AbsoluteUri);
                    // A redirect may not take the request out of HTTPS.
                    if(uri.Scheme=="http" || target.Scheme=="https"){uri=target;continue;}
                }
                var headers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                foreach(string k in Fields)
                    if(response.Headers.TryGetValues(k,out var v))headers[k]=string.Join(";",v);
                SubscriptionParser.CheckResponse((int)response.StatusCode,headers);
                var data=await response.Content.ReadAsByteArrayAsync(ct);
                var result=SubscriptionParser.Parse(new UTF8Encoding(false,true).GetString(data),headers);
                string title=result.Title!=new Subscription().Title?result.Title:
                    VpnNode.Display(Uri.UnescapeDataString(first.Fragment.TrimStart('#')),first.IdnHost);
                return result with {Title=title,Source=url,SendDeviceId=sendDevice,Refresh=true};
            }
        }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested)
        {throw new InvalidDataException("Провайдер не ответил за 18 секунд. Повтори попытку позже.");}
        // The address check runs inside the connection, so its message arrives wrapped.
        catch(HttpRequestException e) when(e.InnerException is InvalidDataException inner){throw new InvalidDataException(inner.Message);}
        catch(HttpRequestException e){throw new InvalidDataException(e.HttpRequestError switch {
            HttpRequestError.NameResolutionError=>"Адрес подписки не найден. Проверь ссылку и доступ к сети.",
            HttpRequestError.SecureConnectionError=>"Сайт подписки не прошёл проверку сертификата HTTPS.",
            HttpRequestError.ConfigurationLimitExceeded=>"Ответ провайдера больше 2 МБ.",
            _=>"Не удалось связаться с сайтом подписки. Проверь ссылку и доступ к сети."});}
        catch(DecoderFallbackException){throw new InvalidDataException("Нужны данные в UTF-8.");}
    }

    // Parse-only calls; no listeners, DNS lookups, or external traffic. One server that an engine
    // refuses must not cost the whole subscription, so the list is halved until it is found.
    internal static async Task<Subscription> CheckEngine(Subscription data)
    {
        data.Validate();
        var relay=Relay.Create();
        int left=48;
        async Task<List<VpnNode>> Keep(List<VpnNode> nodes)
        {
            if(left--<=0)return [];
            try
            {
                var (outbounds,endpoints)=VpnNode.Build(nodes,i=>"node-"+i,relay);
                string json=JsonSerializer.Serialize(new{
                    dns=new {servers=new[]{new {type="local",tag="plain-doh"}}},
                    outbounds,endpoints
                });
                var relayed=Relay.Needed(nodes);
                await Task.WhenAll(Task.Run(()=>Engines.Check(json)),
                    relayed.Length==0?Task.CompletedTask:Task.Run(()=>Engines.CheckRelay(relay.Configuration(relayed))));
                return nodes;
            }
            catch(InvalidDataException) when(nodes.Count>1)
            {
                int half=nodes.Count/2;
                return [..await Keep(nodes[..half]),..await Keep(nodes[half..])];
            }
            catch(InvalidDataException){return [];}
        }
        var good=await Keep(data.Nodes);
        if(good.Count==data.Nodes.Count)return data;
        if(good.Count==0)throw new InvalidDataException("Движки отклонили параметры всех серверов. Предыдущий профиль сохранён.");
        return data with {Nodes=good,Index=Math.Max(0,good.IndexOf(data.Selected)),Ping=null,Skipped=data.Skipped+data.Nodes.Count-good.Count};
    }

    internal static async Task<Subscription> Update(Subscription old,CancellationToken cancel)
    {
        var next=await CheckEngine(await Fetch(old.Source??throw new InvalidDataException("Это локальный файл."),old.SendDeviceId,cancel));
        var merged=next.PreserveSelection(old);
        merged.Validate();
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
    // The stable version knows neither the new protocols nor their fields: it would take such a server
    // for plain VLESS and drop the rest of the fields when it saves the list. Ice Beta keeps copies of its own.
    internal string StableFile=>Path.Combine(folder,"subscription.dpapi");
    internal string StablePending=>Path.Combine(folder,"pending-vless.dpapi");
    internal string FileName=>Path.Combine(folder,"subscription-ice-beta.dpapi");
    internal string Pending=>Path.Combine(folder,"pending-ice-beta.dpapi");
    const string Purpose="Moonlithe:vless:v1",PendingPurpose="Moonlithe:import:v1";

    static byte[] Read(string path,string tag)
    {
        if(new FileInfo(path).Length>16*1024*1024)throw new InvalidDataException("Профиль слишком большой.");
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

    // Once, at the first start. An empty file means that there is no subscription here and nothing to copy again.
    internal void Adopt()
    {
        if(File.Exists(FileName))return;
        if(File.Exists(StablePending) && !File.Exists(Pending))File.Copy(StablePending,Pending);
        if(File.Exists(StableFile))File.Copy(StableFile,FileName);
        else Clear();
    }
    internal void Clear()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(FileName,[]);
    }
    internal Subscription? Load()
    {
        if(!File.Exists(FileName) || new FileInfo(FileName).Length==0)return null;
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
