using System.Text.Json.Nodes;
using System.Windows;
using Button=System.Windows.Controls.Button;
using TextBlock=System.Windows.Controls.TextBlock;
using StackPanel=System.Windows.Controls.StackPanel;

namespace Moonlithe;

// An optional isolated browser window. No changes to the default profile,
// registry proxy, DNS or system routes. Only the two built-in templates use
// this loopback port. The proxy also enforces that allowlist independently.
internal static class EdgeSites
{
    internal static readonly string[] Domains=MainWindow.BrowserRules().SelectMany(r=>r.Domains).ToArray();

    internal static string ProxyArgument(int port)
    {
        if(port is <1 or >65535)throw new ArgumentOutOfRangeException(nameof(port));
        string pac="function FindProxyForURL(url,host){var d="+JsonSerializer.Serialize(Domains)+
            ";host=host.toLowerCase();for(var i=0;i<d.length;i++){if(host===d[i]||dnsDomainIs(host,'.'+d[i]))return 'PROXY 127.0.0.1:"+port+"';}return 'DIRECT';}";
        return "--proxy-pac-url=data:application/x-ns-proxy-autoconfig;base64,"+Convert.ToBase64String(Encoding.UTF8.GetBytes(pac));
    }

    internal static string Config(VpnNode node,int port,Relay? relay=null)
    {
        if(port is <1 or >65535)throw new ArgumentOutOfRangeException(nameof(port));
        var profile=new Profile{Default=Route.Vpn,Node=node};
        var json=JsonNode.Parse(Routing.Build(profile,0,port,relay:relay))!;
        json["inbounds"]![0]!["type"]="http";
        json["route"]!["rules"]=JsonSerializer.SerializeToNode(new object[]{
            new {domain_suffix=Domains,port=new[]{80,443},network="tcp",action="route",outbound="vpn"},
            new {action="reject"}
        });
        return json.ToJsonString();
    }

    internal static int Run()
    {
        using var mutex=new Mutex(true,@"Local\Moonlithe.EdgeSites",out bool primary);
        using var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Moonlithe.ShowSites");
        if(!primary){show.Set();return 0;}
        var app=new App();app.InitializeComponent();
        var panel=new StackPanel{Margin=new Thickness(22)};
        panel.Children.Add(new TextBlock{Text="Яндекс и ANANTA",Style=(Style)app.FindResource("H2")});
        var info=new TextBlock{Style=(Style)app.FindResource("Note"),Margin=new Thickness(0,12,0,16),Text="Подключаю выбранный сервер подписки…"};
        panel.Children.Add(info);
        var stop=new Button{Content="Остановить модуль",HorizontalAlignment=HorizontalAlignment.Right};
        panel.Children.Add(stop);
        var window=new Window{Title="Moonlithe · Edge",Width=440,SizeToContent=SizeToContent.Height,
            WindowStartupLocation=WindowStartupLocation.CenterScreen,ResizeMode=ResizeMode.CanMinimize,
            Background=(System.Windows.Media.Brush)app.FindResource("Panel"),
            Foreground=(System.Windows.Media.Brush)app.FindResource("Ink"),Content=panel};
        ManagedChild? proxy=null;
        stop.Click+=(_,_)=>window.Close();
        var waiter=ThreadPool.RegisterWaitForSingleObject(show,(_,_)=>window.Dispatcher.InvokeAsync(()=>{
            window.WindowState=WindowState.Normal;window.Activate();
        }),null,-1,false);
        window.Loaded+=async (_,_)=>{
            try
            {
                proxy=await Open();
                info.Text="Для этих двух сайтов в отдельном окне InPrivate работает VPN. Остальные подключения идут по текущим правилам Windows. Можно свернуть это окно. Когда закончишь, закрой отдельное окно Edge и останови модуль.";
                await proxy.Process.WaitForExitAsync();
                info.Text="Подключение прервалось. Закрой отдельное окно Edge и запусти модуль заново.";
                stop.Content="Закрыть";
            }
            catch(Exception e)
            {
                info.Text=e is InvalidOperationException?Engines.Brief(e.Message):"Не удалось открыть отдельное окно. Проверь подписку.";
                stop.Content="Закрыть";
            }
        };
        try{return app.Run(window);}
        finally{waiter.Unregister(null);proxy?.Dispose();}
    }

    static async Task<ManagedChild> Open()
    {
        var path=new[]{Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.ProgramFiles}
            .Select(root=>Path.Combine(Environment.GetFolderPath(root),"Microsoft","Edge","Application","msedge.exe"))
            .FirstOrDefault(File.Exists)??throw new InvalidOperationException("Не найден установленный Microsoft Edge.");
        var sub=new SubscriptionStore().Load();
        if(sub?.Active!=true)throw new InvalidOperationException("Для отдельного окна Edge сначала выбери подписку.");
        var node=sub.Choose();
        int port=Engines.FreePort();
        string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Moonlithe","SitesEdge");
        var launch=new ProcessStartInfo(path){UseShellExecute=false};
        launch.ArgumentList.Add("--user-data-dir="+folder);
        launch.ArgumentList.Add("--no-first-run");
        launch.ArgumentList.Add("--inprivate");
        launch.ArgumentList.Add(ProxyArgument(port));
        launch.ArgumentList.Add("https://ya.ru/");
        launch.ArgumentList.Add("https://www.anantagame.com/landing/lp51/");
        var proxy=await Engines.StartCore([node],relay=>Config(node,port,relay));
        try
        {
            using var browser=Process.Start(launch)??throw new InvalidOperationException("Не удалось открыть Edge.");
            return proxy;
        }
        catch{proxy.Dispose();throw;}
    }
}
