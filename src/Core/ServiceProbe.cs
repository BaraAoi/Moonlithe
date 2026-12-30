using System.Net;
using System.Net.Http;
using System.Net.WebSockets;

namespace Moonlithe;

internal sealed record ProbeResult(string Name,bool Success,string Detail)
{
    public override string ToString()=>(Success?"✓  ":"×  ")+Name+"  ·  "+Detail;
}

// Run only at the user's request. No Discord credentials, browser cookies, or stored results.
internal static class ServiceProbe
{
    internal static async Task<ProbeResult[]> Run()
    {
        using var client=new HttpClient(new HttpClientHandler {UseCookies=false,AllowAutoRedirect=false,UseProxy=false});
        client.MaxResponseContentBufferSize=1024*256;
        async Task<ProbeResult> Probe(string name,Func<CancellationToken,Task<string>> test)
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try {return new(name,true,await test(timeout.Token));}
            catch(OperationCanceledException){return new(name,false,"нет ответа за 10 с");}
            catch(Exception e){return new(name,false,Engines.Brief(e.GetBaseException().Message));}
        }
        Task<ProbeResult> Http(string name,string url,HttpStatusCode code,string? format=null)=>Probe(name,async token=>
        {
            using var response=await client.GetAsync(url,token);
            if(response.StatusCode!=code)throw new IOException("HTTP "+(int)response.StatusCode);
            if(format=="image" && response.Content.Headers.ContentType?.MediaType!="image/jpeg")
                throw new IOException("Вместо картинки получен другой ответ");
            if(format=="gateway" || format=="updates")
            {
                using var data=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
                if(data.RootElement.ValueKind!=JsonValueKind.Object || format=="gateway" &&
                    data.RootElement.GetProperty("url").GetString()?.StartsWith("wss://gateway.discord.gg")!=true)
                    throw new IOException("Неожиданный ответ Discord");
            }
            return "HTTP "+(int)response.StatusCode;
        });
        return await Task.WhenAll(
            Http("Discord · обновление","https://updates.discord.com/distributions/app/manifests/latest?channel=stable&platform=win&arch=x64",HttpStatusCode.OK,"updates"),
            Http("Discord · API","https://discord.com/api/v10/gateway",HttpStatusCode.OK,"gateway"),
            Probe("Discord · подключение",async token=>{
                using var socket=new ClientWebSocket();
                socket.Options.Proxy=null;
                await socket.ConnectAsync(new Uri("wss://gateway.discord.gg/?v=10&encoding=json"),token);
                var buffer=new byte[8192];
                int offset=0;
                while(offset<buffer.Length)
                {
                    var r=await socket.ReceiveAsync(buffer.AsMemory(offset),token);
                    if(r.MessageType!=WebSocketMessageType.Text)break;
                    offset+=r.Count;
                    if(!r.EndOfMessage)continue;
                    using var data=JsonDocument.Parse(buffer.AsMemory(0,offset));
                    if(data.RootElement.GetProperty("op").GetInt32()!=10)break;
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,null,token);
                    return "WebSocket HELLO";
                }
                throw new IOException("Нет приветствия шлюза");
            }),
            Http("YouTube · сеть","https://www.youtube.com/generate_204",HttpStatusCode.NoContent),
            Http("YouTube · превью","https://i.ytimg.com/vi/aqz-KE-bpKQ/hqdefault.jpg",HttpStatusCode.OK,"image"));
    }
}
