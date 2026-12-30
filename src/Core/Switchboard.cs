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

    internal async Task Apply(string before,string after)
    {
        if(before==after)return;
        if(!JsonNode.DeepEquals(Shape(before,out var old),Shape(after,out var next)))
            throw new InvalidOperationException("Изменился состав модулей.");
        using var client=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false,UseCookies=false}){
            BaseAddress=new Uri("http://127.0.0.1:"+port.Value+"/"),Timeout=TimeSpan.FromSeconds(3)};
        client.DefaultRequestHeaders.Authorization=new("Bearer",secret);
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
