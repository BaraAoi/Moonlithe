using Microsoft.Web.WebView2.Core;
using System.Windows.Interop;

namespace Moonlithe;

// Use the Chromium network stack common to Electron clients. This controller
// hosts only about:blank. No browser profile, login, channel join or audio.
internal sealed class VoiceCheck : IDisposable
{
    readonly HwndSource host=new(new HwndSourceParameters("Moonlithe RTC") {
        WindowStyle=0,Width=1,Height=1
    });
    CoreWebView2Controller? controller;
    CoreWebView2 web=>controller!.CoreWebView2;

    internal static async Task<VoiceCheck?> TryCreate(ServiceTest[] tests,CancellationToken cancel)
    {
        if(!tests.Any(t=>t.Format=="rtc"))return null;
        try{return await Create(cancel);}
        catch(Exception) when(!cancel.IsCancellationRequested){return null;}
    }

    internal static async Task<VoiceCheck> Create(CancellationToken cancel,int testPort=0)
    {
        var check=new VoiceCheck();
        try
        {
            string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Moonlithe","RTC");
            var parameters=testPort==0?null:new CoreWebView2EnvironmentOptions("--proxy-server=http://127.0.0.1:"+testPort);
            var env=await CoreWebView2Environment.CreateAsync(null,testPort==0?folder:folder+"-diagnostic",parameters).WaitAsync(TimeSpan.FromSeconds(20),cancel);
            var options=env.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled=true;
            check.controller=await env.CreateCoreWebView2ControllerAsync(check.host.Handle,options);
            check.controller.IsVisible=false;
            check.web.Settings.AreHostObjectsAllowed=false;
            check.web.Settings.AreDefaultScriptDialogsEnabled=false;
            check.web.NavigationStarting+=(_,e)=>e.Cancel=e.Uri!="about:blank";
            check.web.NewWindowRequested+=(_,e)=>e.Handled=true;
            var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            check.web.NavigationCompleted+=(_,e)=>ready.TrySetResult(e.IsSuccess);
            check.web.Navigate("about:blank");
            if(!await ready.Task.WaitAsync(TimeSpan.FromSeconds(6),cancel))throw new IOException("Не удалось запустить проверку Chromium.");
            return check;
        }
        catch{check.Dispose();throw;}
    }

    internal static readonly Uri Gateway=new("wss://gateway.discord.gg/?v=10&encoding=json");

    internal async Task<string> Probe(Uri uri,CancellationToken cancel)
    {
        bool gateway=uri.AbsoluteUri==Gateway.AbsoluteUri;
        if(!gateway && !DiscordRtc.Allowed(uri))throw new InvalidDataException("Проверь голосовой адрес Discord.");
        int op=gateway?10:8;
        string id=Guid.NewGuid().ToString("N");
        var result=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Message(object? sender,CoreWebView2WebMessageReceivedEventArgs e)
        {
            if(e.Source!="about:blank")return;
            string msg=e.TryGetWebMessageAsString();
            if(msg.StartsWith(id,StringComparison.Ordinal))result.TrySetResult(msg[id.Length..]);
        }
        web.WebMessageReceived+=Message;
        try
        {
            cancel.ThrowIfCancellationRequested();
            await web.ExecuteScriptAsync($$"""
                (() => {
                  const ws = new WebSocket({{JsonSerializer.Serialize(uri.AbsoluteUri)}});
                  window.rtc = ws;
                  let finished = false;
                  const finish = code => {
                    if (finished) return;
                    finished = true;
                    window.chrome.webview.postMessage("{{id}}" + code);
                    ws.close();
                  };
                  ws.onmessage = event => {
                    let hello;
                    try { hello = JSON.parse(event.data); } catch { }
                    finish(hello?.op === {{op}} && hello.d?.heartbeat_interval > 0 ? "hello" : "bad");
                  };
                  ws.onerror = () => finish("error");
                  ws.onclose = () => finish("closed");
                })();
                """).WaitAsync(cancel);
            string outcome=await result.Task.WaitAsync(cancel);
            return outcome=="hello" ? $"Chromium · HELLO {op} · {uri.Port}" :
                throw new IOException($"Chromium не получил HELLO {op} на порту {uri.Port}");
        }
        finally
        {
            web.WebMessageReceived-=Message;
            try{await web.ExecuteScriptAsync("window.rtc?.close();").WaitAsync(TimeSpan.FromSeconds(1));}catch{}
        }
    }

    public void Dispose()
    {
        controller?.Close();
        host.Dispose();
    }
}
