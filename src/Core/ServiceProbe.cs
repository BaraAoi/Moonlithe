using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace Moonlithe;

internal sealed record ProbeResult(string Name,bool Success,string Detail,int Milliseconds=0)
{
    public override string ToString()=>(Success?"✓  ":"×  ")+Name+"  ·  "+Detail+(Success?$"  ·  {Milliseconds} мс":"");
}

internal sealed record ServiceTest(string Name,string Address,string Format,bool Extra=false)
{
    internal Uri Uri {get;}=new(Address);
    internal bool Discord=>Format=="stun" || Name.StartsWith("Discord",StringComparison.Ordinal);
}

// Only fixed services and a strictly validated recent Discord voice endpoint.
// No account credentials, browser cookies or user-supplied probe URLs.
internal static class ServiceProbe
{
    static readonly ServiceTest[] All=[
        new("Discord · обновление","https://updates.discord.com/distributions/app/manifests/latest?channel=stable&platform=win&arch=x64","updates",true),
        new("Discord · API","https://discord.com/api/v10/gateway","gateway"),
        new("Discord · подключение","wss://gateway.discord.gg/?v=10&encoding=json","socket",true),
        new("UDP · STUN Google","udp://stun.l.google.com:19302","stun"),
        new("YouTube · главная","https://www.youtube.com/","page"),
        new("YouTube · сеть","https://www.youtube.com/generate_204","204",true),
        new("YouTube · превью","https://i.ytimg.com/vi/aqz-KE-bpKQ/hqdefault.jpg","image"),
        new("YouTube · Google Video","https://redirector.googlevideo.com/","redirector")
    ];

    internal static ServiceTest[] WithVoice(ServiceTest[] tests,DiscordRtc? rtc)
        =>rtc?.Endpoint is Uri uri && DiscordRtc.Allowed(uri)
            ? [..tests,new("Discord · голосовой шлюз",uri.AbsoluteUri,"rtc")]:tests;

    internal static ServiceTest[] ForProfile(Profile p,DiscordRtc? rtc=null)
    {
        if(p.AlternateDpi || p.DpiStrategy!=Strategies.Auto)return [];
        // HTTP probes follow explicit domain rules. The UDP check exercises
        // the optional STUN filter, only on the ordinary direct route.
        var domains=p.Domains().ToArray();
        bool voice=p.Rules.Any(r=>r.Mode==Route.Dpi && (p.OriginalZapret || r.Strategy==Strategies.Auto) && r.Domains.Contains("discord.com")
            && r.Apps.Contains("Discord.exe",StringComparer.OrdinalIgnoreCase));
        return WithVoice(All,voice?rtc:null).Where(t=>{
            if(t.Format=="stun")return voice && (p.OriginalZapret || p.VoiceStun) && p.Preview(t.Uri.Host,"Moonlithe.exe").Mode==Route.Direct;
            var rule=domains.FirstOrDefault(x=>t.Uri.Host==x.Domain ||
                t.Uri.Host.EndsWith("."+x.Domain,StringComparison.Ordinal)).Rule;
            return rule?.Mode==Route.Dpi && (p.OriginalZapret || rule.Strategy==Strategies.Auto);
        }).ToArray();
    }

    internal static Task<ProbeResult[]> Run()=>Run(All,TimeSpan.FromSeconds(10),CancellationToken.None);

    internal static async Task<ProbeResult[]> Diagnostics(DiscordRtc rtc,CancellationToken cancel)
    {
        var tests=WithVoice(All,rtc);
        using var browser=await VoiceCheck.TryCreate(tests,cancel);
        var network=Run(tests,TimeSpan.FromSeconds(10),cancel,browser);
        var page=await YouTubeCheck.Diagnose(cancel);
        return [..await network,page];
    }

    internal static async Task<ProbeResult[]> Run(ServiceTest[] tests,TimeSpan budget,CancellationToken cancel,VoiceCheck? browser=null)
    {
        using var client=new HttpClient(new HttpClientHandler {UseCookies=false,AllowAutoRedirect=false,UseProxy=false});
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(budget);
        async Task<ProbeResult> Probe(ServiceTest test)
        {
            var timer=Stopwatch.StartNew();
            try
            {
                string detail=test.Format switch
                {
                    "rtc"=>browser!=null?await browser.Probe(test.Uri,timeout.Token):
                        throw new IOException("Нет WebView2 для проверки голосового шлюза"),
                    "socket"=>await SocketHello(test.Uri,timeout.Token),
                    "stun"=>await Stun(test.Uri,timeout.Token),
                    _=>await Http(client,test,timeout.Token)
                };
                if(test.Format=="204")
                {
                    await Task.Delay(250,timeout.Token);
                    await Http(client,test,timeout.Token);
                    detail="HTTP 204 × 2";
                }
                return new(test.Name,true,detail,(int)timer.ElapsedMilliseconds);
            }
            catch(OperationCanceledException) when(!cancel.IsCancellationRequested)
            {return new(test.Name,false,$"нет ответа за {budget.TotalSeconds:0.#} с");}
            catch(Exception e) when(!cancel.IsCancellationRequested)
            {return new(test.Name,false,Engines.Brief(e.GetBaseException().Message));}
        }
        var result=await Task.WhenAll(tests.Select(Probe));
        cancel.ThrowIfCancellationRequested();
        return result;
    }

    // RFC 8489 Binding Request. Check the transaction ID. Never read or log
    // the mapped address. This is a UDP path check, not a Discord call.
    static async Task<string> Stun(Uri uri,CancellationToken token)
    {
        var addresses=await Dns.GetHostAddressesAsync(uri.Host,AddressFamily.InterNetwork,token);
        var server=addresses.FirstOrDefault(PublicTarget.Allowed)??throw new IOException("Нет публичного адреса STUN");
        using var udp=new UdpClient(AddressFamily.InterNetwork);
        udp.Connect(server,uri.Port);
        byte[] request=new byte[20];
        request[1]=1;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(request.AsSpan(4),0x2112A442);
        RandomNumberGenerator.Fill(request.AsSpan(8));
        await udp.SendAsync(request,token);
        var receiving=udp.ReceiveAsync(token).AsTask();
        // One retransmission with the same ID in case the first UDP packet was lost.
        if(await Task.WhenAny(receiving,Task.Delay(500,token))!=receiving && !token.IsCancellationRequested)
            await udp.SendAsync(request,token);
        var reply=await receiving;
        if(!StunReply(request,reply.Buffer))throw new IOException("Нет подтверждения STUN");
        return "UDP 19302";
    }

    internal static bool StunReply(byte[] request,byte[] reply)=>request.Length==20 && reply.Length>=20
        && reply[0]==1 && reply[1]==1 && reply.Length%4==0 && (reply[2]*256+reply[3])==reply.Length-20
        && request.AsSpan(4).SequenceEqual(reply.AsSpan(4,16));

    static async Task<string> Http(HttpClient client,ServiceTest test,CancellationToken token)
    {
        using var response=await client.GetAsync(test.Uri,HttpCompletionOption.ResponseHeadersRead,token);
        int code=(int)response.StatusCode;
        var type=response.Content.Headers.ContentType?.MediaType;
        // The root of the video redirector is not a video URL. An authenticated
        // HTTPS 404 there proves reachability only. Never follow it to a CDN.
        if(test.Format=="redirector" && code is 200 or 204 or 301 or 302 or 404)
            return "HTTPS доступен";
        if(code!=(test.Format=="204"?204:200))throw new IOException("HTTP "+code);
        if(test.Format=="image" && type!="image/jpeg")throw new IOException("Вместо картинки получен другой ответ");
        if(test.Format=="page")
        {
            if(type!="text/html")throw new IOException("Нет страницы YouTube");
            using var stream=await response.Content.ReadAsStreamAsync(token);
            byte[] buf=new byte[16384];
            int count=await stream.ReadAtLeastAsync(buf,buf.Length,throwOnEndOfStream:false,cancellationToken:token);
            if(!Encoding.UTF8.GetString(buf,0,count).Contains("youtube",StringComparison.OrdinalIgnoreCase))
                throw new IOException("Не удалось распознать главную страницу");
        }
        if(test.Format is "gateway" or "updates")
        {
            await response.Content.LoadIntoBufferAsync(256*1024,token);
            using var data=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
            if(data.RootElement.ValueKind!=JsonValueKind.Object || test.Format=="gateway" &&
                data.RootElement.GetProperty("url").GetString()?.StartsWith("wss://gateway.discord.gg")!=true)
                throw new IOException("Неожиданный ответ Discord");
        }
        return "HTTP "+code;
    }

    static async Task<string> SocketHello(Uri uri,CancellationToken token)
    {
        using var socket=new ClientWebSocket();
        socket.Options.Proxy=null;
        await socket.ConnectAsync(uri,token);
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
    }
}
