using Microsoft.Web.WebView2.Core;
using System.Windows.Interop;

namespace Moonlithe;

// Private WebView2. Check the actual Chromium navigation, also count scripts
// and styles so an empty placeholder with HTTP 200 isn't marked as loaded.
internal static class SiteCheck
{
    internal static readonly (string Name,string Address)[] Pages=[
        ("Яндекс","https://yandex.ru/search/?text=test"),
        ("ANANTA","https://www.anantagame.com/landing/lp51/")
    ];

    internal static async Task<ProbeResult[]> Run(int port,CancellationToken cancel,bool isolate=false)
    {
        if(port is <0 or >65535)throw new ArgumentOutOfRangeException(nameof(port));
        var options=port==0?null:new CoreWebView2EnvironmentOptions(isolate?EdgeSites.ProxyArgument(port):"--proxy-server=http://127.0.0.1:"+port);
        string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Moonlithe",port==0?"BrowserTest":"BrowserProxyTest");
        var env=await CoreWebView2Environment.CreateAsync(null,folder,options).WaitAsync(TimeSpan.FromSeconds(18),cancel);
        async Task<ProbeResult> Open((string Name,string Address) site)
        {
            using var host=new HwndSource(new HwndSourceParameters("Moonlithe HTTPS"){WindowStyle=0,Width=1,Height=1});
            var config=env.CreateCoreWebView2ControllerOptions();
            config.IsInPrivateModeEnabled=true;
            var controller=await env.CreateCoreWebView2ControllerAsync(host.Handle,config);
            int scripts=0,styles=0;
            try
            {
                controller.IsVisible=false;
                controller.Bounds=new System.Drawing.Rectangle(0,0,1200,820);
                var web=controller.CoreWebView2;
                web.IsMuted=true;
                web.Settings.AreHostObjectsAllowed=false;
                web.Settings.IsWebMessageEnabled=false;
                web.Settings.AreDefaultScriptDialogsEnabled=false;
                web.Settings.IsGeneralAutofillEnabled=false;
                web.Settings.IsPasswordAutosaveEnabled=false;
                web.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
                web.NewWindowRequested+=(_,e)=>e.Handled=true;
                web.DownloadStarting+=(_,e)=>e.Cancel=true;
                web.NavigationStarting+=(_,e)=>e.Cancel=!Uri.TryCreate(e.Uri,UriKind.Absolute,out var uri) || uri.Scheme!="https";
                var complete=new TaskCompletionSource<(bool Ok,int Http,string Error)>(TaskCreationOptions.RunContinuationsAsynchronously);
                bool ownScript=false;
                string mainHost=new Uri(site.Address).Host;
                web.WebResourceResponseReceived+=(_,e)=>{
                    if(e.Response.StatusCode is <200 or >=400 || !Uri.TryCreate(e.Request.Uri,UriKind.Absolute,out var url) || url.Scheme!="https")return;
                    if(url.AbsolutePath.EndsWith(".js",StringComparison.OrdinalIgnoreCase))scripts++;
                    else if(url.AbsolutePath.EndsWith(".css",StringComparison.OrdinalIgnoreCase))styles++;
                    else return;
                    if(url.Host==mainHost && url.AbsolutePath.EndsWith(".js",StringComparison.OrdinalIgnoreCase))ownScript=true;
                };
                int http=0;
                bool dom=false;
                web.DOMContentLoaded+=(_,_)=>dom=true;
                web.WebResourceResponseReceived+=(_,e)=>{
                    if(e.Response.StatusCode==200 && Uri.TryCreate(e.Request.Uri,UriKind.Absolute,out var uri) && uri.Host==mainHost &&
                        e.Response.Headers.Contains("Content-Type") && e.Response.Headers.GetHeader("Content-Type").StartsWith("text/html",StringComparison.OrdinalIgnoreCase))http=200;
                };
                web.NavigationCompleted+=(_,e)=>{
                    if(!e.IsSuccess && e.WebErrorStatus==CoreWebView2WebErrorStatus.ConnectionAborted)return;
                    complete.TrySetResult((e.IsSuccess,e.HttpStatusCode,e.WebErrorStatus.ToString()));
                };
                var timer=Stopwatch.StartNew();
                web.Navigate(site.Address);
                while(!complete.Task.IsCompleted && timer.ElapsedMilliseconds<18000 && !(dom && ownScript && http==200 && styles>0))
                    await Task.Delay(150,cancel);
                (bool Ok,int Http,string Error) status=complete.Task.IsCompleted?await complete.Task:(dom && http==200,http,"тайм-аут");
                if(status.Ok)await Task.Delay(1200,cancel);
                bool captcha=IsChallenge(web.DocumentTitle,web.Source);
                bool ok=!captcha && status.Ok && status.Http==200 && ownScript && dom && styles>0;
                var info=status.Ok?$"HTTP {status.Http} · JS {scripts} · CSS {styles}":status.Error;
                if(captcha)info="сайт ответил, нужна проверка «Я не робот» в браузере";
                else if(status.Error=="ConnectionReset")info="соединение сброшено";
                else if(status.Ok && !ok)info+=" · страница загружена не полностью";
                return new ProbeResult(site.Name,ok,info,(int)timer.ElapsedMilliseconds);
            }
            catch(TimeoutException){return new ProbeResult(site.Name,false,$"тайм-аут · JS {scripts} · CSS {styles}");}
            finally{controller.Close();}
        }
        return await Task.WhenAll(Pages.Select(Open));
    }

    internal static bool IsChallenge(string title,string url)=>
        title.Contains("не робот",StringComparison.OrdinalIgnoreCase) ||
        title.Contains("not a robot",StringComparison.OrdinalIgnoreCase) ||
        title.Contains("captcha",StringComparison.OrdinalIgnoreCase) ||
        Uri.TryCreate(url,UriKind.Absolute,out var address) &&
        address.AbsolutePath.Contains("captcha",StringComparison.OrdinalIgnoreCase);
}
