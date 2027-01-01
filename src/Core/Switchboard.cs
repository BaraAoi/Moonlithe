using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Moonlithe;

internal sealed class Switchboard
{
    readonly string secret=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    readonly Lazy<int> port=new(Engines.FreePort);
    internal string Attach(string config)
    {
        var root=JsonNode.Parse(config)!.AsObject();
        root["experimental"]=JsonSerializer.SerializeToNode(new {clash_api=new {external_controller="127.0.0.1:"+port.Value,secret}});
        return root.ToJsonString();
    }

    static JsonNode Shape(string json,out Dictionary<string,string> choices)
    {
        choices=[];
        var root=JsonNode.Parse(json)!;
        foreach(var item in root["outbounds"]!.AsArray())
        {
            if(item!["type"]!.GetValue<string>()!="selector")continue;
            choices[item["tag"]!.GetValue<string>()]=item["default"]!.GetValue<string>();
            item.AsObject().Remove("default");
        }
        return root;
    }

    internal static bool Compatible(string a,string b)=>a==b || JsonNode.DeepEquals(Shape(a,out _),Shape(b,out _));

    HttpClient Client(double seconds)
    {
        var client=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false,UseCookies=false}){
            BaseAddress=new Uri("http://127.0.0.1:"+port.Value+"/"),Timeout=TimeSpan.FromSeconds(seconds)};
        client.DefaultRequestHeaders.Authorization=new("Bearer",secret);
        return client;
    }

    // A request through each server of the running core, all at once.
    internal async Task<int?[]> Delays(IReadOnlyList<string> tags,string target=PingTest.Target,int timeout=5000)
    {
        using var client=Client(timeout/1000.0+1.5);
        async Task<int?> One(string tag)
        {
            try
            {
                using var response=await client.GetAsync($"proxies/{tag}/delay?timeout={timeout}&url={Uri.EscapeDataString(target)}");
                if(!response.IsSuccessStatusCode)return null;
                using var doc=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
                return doc.RootElement.TryGetProperty("delay",out var ms) && ms.TryGetInt32(out int value)?Math.Clamp(value,1,60000):null;
            }
            catch(Exception e) when(e is HttpRequestException or OperationCanceledException or JsonException or IOException){return null;}
        }
        return await Task.WhenAll(tags.Select(One));
    }

    internal async Task<Connection[]> Connections()
    {
        using var client=Client(3);
        try
        {
            using var doc=JsonDocument.Parse(await client.GetByteArrayAsync("connections"));
            return doc.RootElement.TryGetProperty("connections",out var list) && list.ValueKind==JsonValueKind.Array
                ?list.EnumerateArray().Select(Connection.Read).OrderByDescending(c=>c.Started).Take(Connection.Limit).ToArray():[];
        }
        catch(Exception e) when(e is HttpRequestException or OperationCanceledException or JsonException or IOException or KeyNotFoundException or InvalidOperationException){return [];}
    }

    internal async Task Apply(string before,string after)
    {
        if(before==after)return;
        if(!JsonNode.DeepEquals(Shape(before,out var old),Shape(after,out var next)))
            throw new InvalidOperationException("Изменился состав модулей.");
        using var client=Client(3);
        using var timeout=new CancellationTokenSource(10000);
        async Task Select(string tag,string target,CancellationToken cancel)
        {
            using var response=await client.PutAsJsonAsync("proxies/"+tag,new {name=target},cancel);
            response.EnsureSuccessStatusCode();
        }
        Stack<string> touched=new();
        try
        {
            foreach(var (tag,target) in next.Where(x=>old[x.Key]!=x.Value))
            {
                touched.Push(tag);
                await Select(tag,target,timeout.Token);
            }
        }
        catch(Exception ex)
        {
            using var undo=new CancellationTokenSource(10000);
            foreach(var key in touched)await Select(key,old[key],undo.Token);
            throw new Unchanged("Не удалось переключить маршрут. Восстановлены прежние правила.",ex);
        }
    }

    internal sealed class Unchanged(string message,Exception? inner=null):InvalidOperationException(message,inner);
}
