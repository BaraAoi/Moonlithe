using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Moonlithe;

// A link the user pastes: a repository, a release page or one file of a release.
// Only GitHub is accepted, because the checksum comes from GitHub as well.
internal sealed record ReleaseLink(string Owner,string Repo,string? Tag=null,string? Asset=null)
{
    static readonly Regex Name=new(@"\A[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})\z"),
        Part=new(@"\A(?!\.{1,2}\z)[A-Za-z0-9._+-]{1,120}\z");
    const string Help="Нужна ссылка GitHub на репозиторий или релиз, например https://github.com/Flowseal/tg-ws-proxy.";

    internal static ReleaseLink Parse(string text)
    {
        text=text.Trim();
        if(!text.Contains("://"))text="https://"+text;
        if(text.Length>512 || !Uri.TryCreate(text,UriKind.Absolute,out var uri) || uri.Scheme!="https" || uri.UserInfo!=""
            || !uri.IsDefaultPort || uri.IdnHost.ToLowerInvariant() is not ("github.com" or "www.github.com"))
            throw new InvalidDataException(Help);
        var path=uri.AbsolutePath.Split('/',StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();
        if(path.Length<2)throw new InvalidDataException(Help);
        string repo=path[1].EndsWith(".git",StringComparison.OrdinalIgnoreCase)?path[1][..^4]:path[1];
        if(!Name.IsMatch(path[0]) || path.Skip(2).Append(repo).Any(p=>!Part.IsMatch(p)))throw new InvalidDataException(Help);
        var link=new ReleaseLink(path[0],repo);
        return path[2..] switch
        {
            [] or ["releases"] or ["releases","latest"]=>link,
            ["releases","tag",var tag]=>link with {Tag=tag},
            ["releases","download",var tag,var asset]=>link with {Tag=tag,Asset=asset},
            _=>throw new InvalidDataException(Help)
        };
    }
    internal bool SameRepository(ReleaseLink other)=>Owner.Equals(other.Owner,StringComparison.OrdinalIgnoreCase)
        && Repo.Equals(other.Repo,StringComparison.OrdinalIgnoreCase);
    internal Uri Api=>new($"https://api.github.com/repos/{Owner}/{Repo}/releases/"+(Tag==null?"latest":"tags/"+Uri.EscapeDataString(Tag)));
    public override string ToString()=>$"https://github.com/{Owner}/{Repo}"+(Tag==null?"":Asset==null?"/releases/tag/"+Tag:$"/releases/download/{Tag}/{Asset}");
}

internal sealed record ReleaseAsset(string Name,long Size,string Sha,Uri Url);

internal sealed record Release(ReleaseLink Link,string Tag,DateTimeOffset Published,ReleaseAsset[] Assets,bool Early=false);

internal static class Releases
{
    const int MaxAnswer=4*1024*1024;

    static HttpClient Client(HttpMessageHandler? test)
    {
        // The system proxy is kept on purpose: GitHub is not reachable directly on every network.
        var client=new HttpClient(test??new SocketsHttpHandler{UseCookies=false,AllowAutoRedirect=false,
            AutomaticDecompression=DecompressionMethods.All,ConnectTimeout=TimeSpan.FromSeconds(12)})
            {Timeout=Timeout.InfiniteTimeSpan};
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Moonlithe");
        return client;
    }

    internal static bool Allowed(Uri uri)
    {
        string host=uri.IdnHost.ToLowerInvariant();
        return uri.Scheme=="https" && uri.IsDefaultPort && uri.UserInfo=="" &&
            (host is "github.com" or "api.github.com" || host.EndsWith(".githubusercontent.com",StringComparison.Ordinal));
    }

    // Redirects are followed by hand, so a release cannot lead to another site.
    static async Task<HttpResponseMessage> Get(HttpClient client,Uri uri,string accept,CancellationToken cancel)
    {
        for(int i=0;i<6;i++)
        {
            if(!Allowed(uri))throw new InvalidDataException("Ссылка ведёт за пределы GitHub. Загрузка остановлена.");
            using var request=new HttpRequestMessage(HttpMethod.Get,uri);
            request.Headers.Accept.ParseAdd(accept);
            var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,cancel);
            if((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308) || response.Headers.Location is not Uri next)return response;
            response.Dispose();
            uri=next.IsAbsoluteUri?next:new Uri(uri,next);
        }
        throw new InvalidDataException("Слишком много переадресаций.");
    }

    static async Task<T> Friendly<T>(Func<CancellationToken,Task<T>> work,TimeSpan limit,CancellationToken cancel)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(limit);
        try{return await work(deadline.Token);}
        catch(OperationCanceledException) when(!cancel.IsCancellationRequested)
        {throw new InvalidDataException("GitHub не ответил вовремя. Повтори попытку позже.");}
        catch(HttpRequestException){throw new InvalidDataException("Нет связи с GitHub. Проверь сеть или включи VPN.");}
    }

    internal static Task<Release> Find(ReleaseLink link,CancellationToken cancel,HttpMessageHandler? test=null)
        =>Ask(link,link.Api,data=>Parse(link,data),cancel,test);
    // The last ones together with early versions, which "latest" does not name.
    internal static Task<Release[]> Recent(ReleaseLink link,CancellationToken cancel,HttpMessageHandler? test=null)
        =>Ask(link,new Uri($"https://api.github.com/repos/{link.Owner}/{link.Repo}/releases?per_page=20"),data=>ParseAll(link,data),cancel,test);

    static Task<T> Ask<T>(ReleaseLink link,Uri address,Func<byte[],T> parse,CancellationToken cancel,HttpMessageHandler? test)
        =>Friendly(async token=>{
            using var client=Client(test);
            using var response=await Get(client,address,"application/vnd.github+json",token);
            if(response.StatusCode==HttpStatusCode.NotFound)
                throw new InvalidDataException(link.Tag==null?"В этом репозитории нет готовых релизов.":$"Релиз {link.Tag} не найден.");
            if(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                throw new InvalidDataException("GitHub временно ограничил запросы. Повтори через час.");
            if(!response.IsSuccessStatusCode)throw new InvalidDataException($"GitHub ответил кодом {(int)response.StatusCode}.");
            await response.Content.LoadIntoBufferAsync(MaxAnswer,token);
            return parse(await response.Content.ReadAsByteArrayAsync(token));
        },TimeSpan.FromSeconds(25),cancel);

    internal static Release Parse(ReleaseLink link,byte[] json)=>Read(json,root=>One(link,root));
    internal static Release[] ParseAll(ReleaseLink link,byte[] json)=>Read(json,root=>root.EnumerateArray()
        .Where(r=>!(r.TryGetProperty("draft",out var d) && d.ValueKind==JsonValueKind.True)).Select(r=>One(link,r)).ToArray());
    static T Read<T>(byte[] json,Func<JsonElement,T> read)
    {
        try{using var doc=JsonDocument.Parse(json);return read(doc.RootElement);}
        catch(Exception e) when(e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {throw new InvalidDataException("GitHub вернул непонятный ответ.");}
    }
    static Release One(ReleaseLink link,JsonElement root)
    {
        string tag=root.GetProperty("tag_name").GetString()!;
        if(tag.Length is 0 or >120 || tag.Any(char.IsControl))throw new InvalidDataException("Некорректный номер релиза.");
        var assets=new List<ReleaseAsset>();
        foreach(var item in root.GetProperty("assets").EnumerateArray())
        {
            // Files without a checksum from GitHub are never offered.
            if(!item.TryGetProperty("digest",out var d) || d.ValueKind!=JsonValueKind.String
                || Regex.Match(d.GetString()!,@"\Asha256:([0-9a-fA-F]{64})\z") is not {Success:true} hash)continue;
            var url=new Uri(item.GetProperty("browser_download_url").GetString()!);
            if(!Allowed(url))continue;
            assets.Add(new(item.GetProperty("name").GetString()!,item.GetProperty("size").GetInt64(),hash.Groups[1].Value.ToUpperInvariant(),url));
        }
        var published=root.TryGetProperty("published_at",out var at) && at.TryGetDateTimeOffset(out var time)?time:default;
        return new(link,tag,published,assets.ToArray(),root.TryGetProperty("prerelease",out var early) && early.ValueKind==JsonValueKind.True);
    }

    // The file reaches its path only after size and SHA-256 have matched.
    internal static async Task Download(ReleaseAsset asset,string path,long limit,Action<double>? progress,
        CancellationToken cancel,HttpMessageHandler? test=null)
    {
        if(asset.Size<=0 || asset.Size>limit)throw new InvalidDataException($"Неожиданный размер файла {asset.Name}.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".part";
        try
        {
            await Friendly<bool>(async token=>{
                using var client=Client(test);
                using var response=await Get(client,asset.Url,"application/octet-stream",token);
                if(!response.IsSuccessStatusCode)throw new InvalidDataException($"GitHub ответил кодом {(int)response.StatusCode}.");
                using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long done=0;
                await using(var input=await response.Content.ReadAsStreamAsync(token))
                await using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    var buffer=new byte[131072];
                    while(true)
                    {
                        int count;
                        try{count=await input.ReadAsync(buffer,token).AsTask().WaitAsync(TimeSpan.FromSeconds(30),token);}
                        catch(TimeoutException){throw new InvalidDataException("Загрузка остановилась. Повтори попытку.");}
                        catch(IOException){throw new InvalidDataException("Соединение прервалось. Повтори попытку.");}
                        if(count==0)break;
                        done+=count;
                        if(done>asset.Size)throw new InvalidDataException("Размер файла не совпал с релизом.");
                        sha.AppendData(buffer,0,count);
                        await output.WriteAsync(buffer.AsMemory(0,count),token);
                        progress?.Invoke((double)done/asset.Size);
                    }
                }
                if(done!=asset.Size || Convert.ToHexString(sha.GetHashAndReset())!=asset.Sha)
                    throw new InvalidDataException($"SHA-256 файла {asset.Name} не совпал с релизом. Файл удалён.");
                return true;
            },TimeSpan.FromMinutes(15),cancel);
            File.Move(temp,path,true);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
