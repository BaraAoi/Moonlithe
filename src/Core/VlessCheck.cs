using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Authentication;

namespace Moonlithe;

// Never display URLs, credentials, the raw provider response or the core log in the UI.
internal sealed record VlessCheck(bool Success,string Detail)
{
    internal static string Describe(Exception error)
    {
        if(error is OperationCanceledException)return "время ожидания истекло";
        if(error is HttpRequestException{HttpRequestError:HttpRequestError.NameResolutionError})return "ошибка DNS";
        if(error is HttpRequestException{HttpRequestError:HttpRequestError.ProxyTunnelError})return "прокси отклонил запрос";
        for(Exception? e=error;e!=null;e=e.InnerException)
        {
            if(e is SocketException socket)
                return socket.SocketErrorCode switch {
                    SocketError.ConnectionRefused=>"сервер отклонил соединение",
                    SocketError.ConnectionReset or SocketError.ConnectionAborted=>"соединение сброшено",
                    SocketError.HostNotFound or SocketError.NoData=>"ошибка DNS",
                    SocketError.TimedOut=>"время ожидания истекло",
                    _=>"ошибка сетевого соединения"};
            if(e is EndOfStreamException || e.Message.Contains("EOF",StringComparison.OrdinalIgnoreCase))
                return "соединение закрыто до ответа";
            if(e is AuthenticationException)return "ошибка проверки TLS";
        }
        return error is HttpRequestException{HttpRequestError:HttpRequestError.SecureConnectionError}
            ?"не удалось установить TLS":"нет ответа HTTPS";
    }

    internal static async Task<VlessCheck> Through(HttpClient client,CancellationToken cancel)
    {
        (string Name,string Url,HttpStatusCode Status)[] sites=[
            ("Google","https://www.gstatic.com/generate_204",HttpStatusCode.NoContent),
            ("Example","https://example.com/",HttpStatusCode.OK)
        ];
        List<string> failures=[];
        foreach(var site in sites)
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(9));
            try
            {
                using var response=await client.GetAsync(site.Url,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
                if(response.StatusCode==site.Status)
                    return new(true,$"HTTPS через VLESS работает ({site.Name})."+
                        (failures.Count>0?" Первый сайт не прошёл проверку.":""));
                failures.Add($"{site.Name} — HTTP {(int)response.StatusCode}");
            }
            catch(Exception e) when(e is IOException or HttpRequestException or OperationCanceledException or SocketException)
            {
                cancel.ThrowIfCancellationRequested();
                failures.Add(site.Name+" — "+Describe(e));
            }
        }
        return new(false,string.Join(". ",failures)+".");
    }

    internal static async Task<VlessCheck> Run(VlessNode node,CancellationToken cancel)
    {
        int port=Engines.FreePort();
        string config=Routing.Build(new Profile{Default=Route.Vpn,Vless=node},0,port);
        try
        {
            using var core=await Engines.StartCore(config);
            cancel.ThrowIfCancellationRequested();
            using var http=new HttpClient(new SocketsHttpHandler{
                Proxy=new WebProxy($"socks5://127.0.0.1:{port}"), UseProxy=true,AllowAutoRedirect=false,UseCookies=false
            }){Timeout=Timeout.InfiniteTimeSpan};
            return await Through(http,cancel);
        }
        catch(OperationCanceledException) when(cancel.IsCancellationRequested){throw;}
        catch(Exception){return new(false,"Не удалось запустить локальную проверку. Проверь файлы движка в папке engine.");}
    }
}
