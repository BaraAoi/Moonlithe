using Microsoft.Web.WebView2.Core;
using System.Windows.Interop;

namespace Moonlithe;

internal static class YouTubeCheck
{
    internal static async Task<ProbeResult> Diagnose(CancellationToken cancel)
    {
        const string name="YouTube · браузер";
        var timer=Stopwatch.StartNew();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        bool started=false;
        try
        {
            string detail=await Home(timeout.Token,onReady:()=>{
                timeout.CancelAfter(TimeSpan.FromSeconds(16));
                started=true;
            });
            return new(name,true,detail,(int)timer.ElapsedMilliseconds);
        }
        catch(OperationCanceledException) when(!cancel.IsCancellationRequested)
        {return new(name,false,started?"страница не загрузилась за 16 с":"WebView2 не запустился за 12 с");}
        catch(IOException e){return new(name,false,Engines.Brief(e.Message));}
        catch(Exception) when(!cancel.IsCancellationRequested){return new(name,false,"проверь установку Microsoft Edge WebView2");}
    }
    // Do not use the installed Edge profile or inspect cookies or user data.
    // Only the fixed public home page, no playback and no account access.
    internal static async Task<string> Home(CancellationToken token,bool tcpOnly=false,Action? onReady=null)
    {
        var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Moonlithe",
            tcpOnly?"YouTubeTcpCheck":"YouTubeCheck");
        var options=new CoreWebView2EnvironmentOptions(tcpOnly?"--disable-quic":"");
        var env=await CoreWebView2Environment.CreateAsync(null,folder,options).WaitAsync(token);
        using var host=new HwndSource(new HwndSourceParameters("Moonlithe YouTube"){WindowStyle=0,Width=1,Height=1});
        var config=env.CreateCoreWebView2ControllerOptions();
        config.IsInPrivateModeEnabled=true;
        var creation=env.CreateCoreWebView2ControllerAsync(host.Handle,config);
        CoreWebView2Controller controller;
        try{controller=await creation.WaitAsync(token);}
        catch(OperationCanceledException)
        {
            _=CloseAfterTimeout(creation);
            throw;
        }
        try
        {
            token.ThrowIfCancellationRequested();
            controller.Bounds=new System.Drawing.Rectangle(0,0,1200,820);
            controller.IsVisible=false;
            var web=controller.CoreWebView2;
            web.IsMuted=true;
            web.Settings.AreHostObjectsAllowed=false;
            web.Settings.IsWebMessageEnabled=false;
            web.Settings.IsGeneralAutofillEnabled=false;
            web.Settings.IsPasswordAutosaveEnabled=false;
            web.Settings.AreDefaultScriptDialogsEnabled=false;
            web.NewWindowRequested+=(_,e)=>e.Handled=true;
            web.DownloadStarting+=(_,e)=>e.Cancel=true;
            web.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
            string? error=null;
            bool dom=false;
            web.NavigationStarting+=(_,e)=>{
                dom=false;
                if(!Uri.TryCreate(e.Uri,UriKind.Absolute,out var uri) || uri.Scheme!="https" || uri.Host!="www.youtube.com")
                {
                    error="YouTube перенаправил запрос. Проверь страницу в браузере.";
                    e.Cancel=true;
                }
            };
            web.DOMContentLoaded+=(_,_)=>dom=true;
            web.NavigationCompleted+=(_,e)=>{
                if(!e.IsSuccess || e.HttpStatusCode!=200)
                    error??=e.IsSuccess?"YouTube HTTP "+e.HttpStatusCode:"Chromium · "+e.WebErrorStatus;
            };
            onReady?.Invoke();
            web.Navigate("https://www.youtube.com/");
            bool confirming=false;
            while(true)
            {
                await Task.Delay(confirming?550:180,token);
                if(error!=null)throw new IOException(error);
                if(!dom){confirming=false;continue;}
                // Return only an abstract state, no text, titles or links.
                var state=await web.ExecuteScriptAsync("""
                  (()=>{
                    if (document.querySelector('ytd-error-page-renderer, yt-error-page-renderer, #error-page, .yt-offline-message') ||
                        /нет подключения к интернету|you.re offline|check your (internet )?connection/i.test(document.body?.innerText || '')) return 'offline';
                    if (document.querySelector('ytd-consent-bump-v2-lightbox, form[action*="consent.youtube.com"]')) return 'consent';
                    if (document.querySelector('ytd-app ytd-browse ytd-rich-grid-renderer, ytd-app ytd-browse ytd-rich-item-renderer, ytd-app ytd-browse ytd-two-column-browse-results-renderer') &&
                        document.querySelector('ytd-masthead input, yt-searchbox input, input[name="search_query"]')) return 'ready';
                    return 'pending';
                  })()
                  """).WaitAsync(token);
                if(state=="\"offline\"")throw new IOException("YouTube показал «Нет подключения к Интернету»");
                if(state=="\"consent\"")throw new IOException("YouTube запросил согласие в браузере");
                if(error!=null)throw new IOException(error);
                if(confirming && dom && state=="\"ready\"")return "Chromium · главная загрузилась";
                confirming=dom && state=="\"ready\"";
            }
        }
        finally{controller.Close();}
    }

    static async Task CloseAfterTimeout(Task<CoreWebView2Controller> pending)
    {
        try{(await pending).Close();}
        catch(Exception){} // The host window may already be gone.
    }
}
