using Moonlithe;
using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using System.Windows;
using Application=System.Windows.Application;
using Size=System.Windows.Size;
using Button=System.Windows.Controls.Button;

internal static partial class Tests
{
    static int checks;
    static void Check(bool value,string label)
    {
        if(!value)throw new Exception("FAILED: "+label);
        Console.WriteLine("OK  "+label);checks++;
    }
    static void Throws(Action action,string label)
    {
        try{action();}catch(InvalidDataException){Check(true,label);return;}
        throw new Exception("Expected rejection: "+label);
    }
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            if(args is ["--network",var token,var id] && int.TryParse(id,out int pid))
                return Session.Serve(token,pid).GetAwaiter().GetResult();
            if(args is ["--bound-filter",var iface,var port,var remote])
                return BoundFilter(int.Parse(iface),int.Parse(port),int.Parse(remote)).GetAwaiter().GetResult();
            if(args.Contains("--youtube"))VoiceLive(false,false,false,args.Contains("--vpn"),true);
            else if(args.Contains("--voice") || args.Contains("--voice-direct") || args.Contains("--web")) VoiceLive(args.Contains("--voice-direct"),args.Contains("--original"),args.Contains("--web"),args.Contains("--vpn"));
            else if(args.Contains("--services")) CheckServices().GetAwaiter().GetResult();
            else if(args.Contains("--alt7-live")) Live().GetAwaiter().GetResult();
            else if(args.Contains("--alt7-parse")) Alt7Parse().GetAwaiter().GetResult();
            else if(args.Contains("--render"))Render();
            else if(args.Contains("--window"))ShowWindow();
            else if(args.Contains("--film"))FilmPresses();
            else if(args.Contains("--engines-window"))EnginesWindow();
            else if(args.Contains("--engines-live"))EnginesLive().GetAwaiter().GetResult();
            else
            {
                if(!args.Contains("--network-only"))Policy();
                if(args.Contains("--network")||args.Contains("--network-only"))Network().GetAwaiter().GetResult();
            }
            Console.WriteLine($"Passed {checks} checks");
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
    static void VoiceLive(bool direct,bool original,bool web,bool vpn,bool youtube=false)
    {
        var app=new App();app.InitializeComponent();
        Exception? error=null;
        app.Startup+=async (_,_)=>{
            try
            {
                if(youtube)
                {
                    if(vpn)
                    {
                        var stored=new SubscriptionStore().Load()??throw new InvalidOperationException("No subscription");
                        var single=stored with {Nodes=[stored.Selected],Index=0,Automatic=true,Ping=new PingReport(DateTimeOffset.UtcNow,TunnelGuard.HappActive(),[1])};
                        using var timeout=new CancellationTokenSource(20000);
                        Check(await PingTest.VideoServer(single,timeout.Token)==Profile.NodeKey(stored.Selected),"selected server passed YouTube checks");
                        return;
                    }
                    int passed=0;
                    foreach(var tcp in new[]{false,true,false,true})
                    {
                        using var timeout=new CancellationTokenSource(12000);
                        var clock=System.Diagnostics.Stopwatch.StartNew();
                        void Ready(){Console.WriteLine($"WebView2 ready {clock.ElapsedMilliseconds} ms");timeout.CancelAfter(16000);}
                        try{Console.WriteLine($"TCP-only={tcp} {await YouTubeCheck.Home(timeout.Token,tcp,Ready)} {clock.ElapsedMilliseconds} ms");passed++;}
                        catch(Exception ex){Console.WriteLine($"TCP-only={tcp} {ex.GetType().Name} {(ex is IOException?ex.Message:"")}");}
                    }
                    Check(passed==4,"YouTube Chromium 4/4");
                    return;
                }
                if(web){await WebTest(vpn,original);return;}
                if(direct){await DirectVoice(original);return;}
                var recent=DiscordRtc.Read();
                Console.WriteLine(recent.Description);
                var address=recent.Endpoint??throw new InvalidOperationException("No recent voice endpoint");
                using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(45));
                using var voice=await VoiceCheck.Create(deadline.Token);
                foreach(var target in new[]{VoiceCheck.Gateway,address,address})
                {
                    using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(6));
                    var timer=System.Diagnostics.Stopwatch.StartNew();
                    try{Console.WriteLine(await voice.Probe(target,timeout.Token));}
                    catch(Exception ex){Console.WriteLine("RTC "+target.Port+" "+ex.GetType().Name);}
                    Console.WriteLine("elapsed "+timer.ElapsedMilliseconds);
                    await Task.Delay(750);
                }
                Console.WriteLine(DiscordRtc.Read().Description);
            }
            catch(Exception e){error=e;}
            finally{app.Shutdown();}
        };
        app.Run();
        if(error!=null)throw error;
    }

    static void Render()
    {
        // Resources are resolved relative to the Moonlithe XAML assembly.
        var app=new App();app.InitializeComponent();
        var state=Settings.Factory();
        // Never the files of an installed copy.
        string engines=Path.Combine(".cache/tests",Guid.NewGuid().ToString("N"));
        var store=new EngineStore(engines);
        var w=new MainWindow(state,true,store);
        var root=(FrameworkElement)w.Content;
        Directory.CreateDirectory(".cache/render");
        void Snap(string file,int x=1086,int y=792)
        {
            var size=new Size(x,y);
            root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
            var target=new RenderTargetBitmap(x,y,96,96,PixelFormats.Pbgra32);
            target.Render(root);
            using var stream=File.Create(".cache/render/"+file+".png");
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(target));encoder.Save(stream);
        }
        Snap("main");
        w.Landscape.Active=true;w.Landscape.InvalidateVisual();
        Snap("moon-on");
        w.Landscape.Active=false;w.Landscape.InvalidateVisual();
        Check(w.Rows.Children.Count==state.Rules.Count,"all rules displayed");
        w.FindBox.Text="Discord.exe";Check(w.Rows.Children.Count==1,"search by application");
        w.FindBox.Text="";
        w.OpenEdit(null);w.EditName.Text="My server";w.EditTargets.Text="example.org\nZen.exe";
        Snap("add");
        Snap("add-compact",896,586);
        var save=FindButton(w.Overlay,"Сохранить")!;
        save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(state.Rules.First().Name=="My server" && state.Rules.Count==7,"save in rule editor");
        var picker=(ModePicker)((System.Windows.Controls.DockPanel)((System.Windows.Controls.Border)w.Rows.Children[0]).Child).Children[1];
        var shownRow=w.Rows.Children[0];
        foreach(var mode in new[]{Route.Vpn,Route.Direct,Route.Dpi}){
            FindButton(picker,Ui.Label(mode))!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(state.Rules[0].Mode==mode,"mode button "+mode);
            picker=(ModePicker)((System.Windows.Controls.DockPanel)((System.Windows.Controls.Border)w.Rows.Children[0]).Child).Children[1];
        }
        Check(w.Rows.Children[0]==shownRow && picker.Value==Route.Dpi,"a new mode keeps the row and moves its highlight");
        FindButton(w.GlobalMode,Ui.Label(Route.Vpn))!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        double Top(){root.Measure(new(1086,792));root.Arrange(new Rect(0,0,1086,792));root.UpdateLayout();return w.GlobalMode.TranslatePoint(new System.Windows.Point(),root).Y;}
        double Side()=>w.Rows.ActualWidth;
        double told=Top(),wide=Side();Check(w.Notice.IsVisible || w.Notice.Visibility==Visibility.Visible,"warning without a server");
        Check(Side()==wide,"a scrollbar does not change the width");
        Snap("notice");
        FindButton(w.GlobalMode,Ui.Label(Route.Direct))!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(w.Notice.Visibility==Visibility.Collapsed && Top()==told,"a message does not move the page");
        var way=Enumerable.Range(0,101).Select(i=>Motion.Glide.Ease(i/100d)).ToArray();
        Check(way[0]==0 && Math.Abs(way[100]-1)<1e-9 && way.Max()<1.004 && way[33]>.55,"highlight starts at once and does not overshoot");
        Snap("compact",896,586);
        w.ShowPage(1);Snap("server");w.ShowPage(2);Snap("check");w.ShowPage(3);Snap("settings");
        w.ShowPage(4);
        Check(w.EnginesPage.Visibility==Visibility.Visible && w.TelegramSwitch.Visibility==Visibility.Collapsed &&
            w.ZapretPanel.Link.Text==EngineStore.ZapretSource.ToString() && w.ZapretReset.Visibility==Visibility.Collapsed,"engines page before any download");
        Snap("engines");
        var next=new Release(EngineStore.ZapretSource,"2.1.0",new DateTimeOffset(2026,12,20,12,0,0,TimeSpan.Zero),[]);
        w.ZapretPanel.Offer(next,new ReleaseAsset("zapret-discord-youtube-2.1.0.zip",3_500_000,new string('A',64),next.Link.Api),"Установить 2.1.0","Flowseal/zapret-discord-youtube   ·   3,3 МБ   ·   20.12.2026");
        w.UpdateDot.Visibility=Visibility.Visible;
        w.TelegramPanel.Begin("Загружаю TgWsProxy_windows.exe…",true,default);w.TelegramPanel.Progress(.62);
        Snap("engines-update",896,586);
        Check(w.ZapretPanel.Found?.Release.Tag=="2.1.0" && !w.TelegramPanel.Link.IsEnabled,"update offered while another file is loading");
        w.ZapretPanel.Link.Text="https://github.com/other/project";
        Check(w.ZapretPanel.Found==null && w.ZapretPanel.Action.Visibility==Visibility.Collapsed,"another link needs another check");
        w.TelegramPanel.End();w.UpdateDot.Visibility=Visibility.Collapsed;
        w.ShowPage(3);
        w.StrategyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Snap("strategies",896,586);
        Check(w.StrategyList.Children.Count==24 && w.StrategyOverlay.Visibility==Visibility.Visible,"all manual strategies");
        FindButton(w.StrategyList,"ALT12")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(state.DpiStrategy=="ALT12" && w.StrategyOverlay.Visibility==Visibility.Collapsed,"manual strategy persists in model");
        w.StrategyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        w.AutomaticDpi.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(state.DpiStrategy==Strategies.Auto && w.ShellContent.IsEnabled,"back to automatic strategy mode");
        w.ShowPage(0);
        var probes=ServiceProbe.ForProfile(state.Profile());
        var sample=new DpiSample("ALT7",probes,probes.Select(t=>new ProbeResult(t.Name,true,"OK",154)).ToArray());
        w.SelectionProgress("GENERAL",1,24,false,sample);
        Snap("dpi",896,586);
        Check(w.HeroLine.Text.Contains("GENERAL"),"inline DPI selection progress");
        w.ShowPage(2);
        w.ShowSelection(new DpiSelection(sample,[sample],[sample]),false);
        Snap("result");
        w.ShowPage(0);
        w.OpenEdit(null);
        FindButton(w.PresetItems,"Ями Аниме")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(state.Rules.First().Domains.Contains("yummyani.me") && !w.Overlay.IsVisible,"one-click template");
        w.OpenEdit(null);
        w.AppsTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(w.EditMode.Value==Route.Vpn && w.ServerChoice.Visibility==Visibility.Visible,"application picker defaults to VPN");
        FindButton(w.EditMode,Ui.Label(Route.Dpi))!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        w.EditStrategy.SelectedValue="ALT7";w.EditAppStrategy.SelectedValue="gentle";
        FindButton(w.PresetItems,"Roblox · с сайтами")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(state.Rules.First().Apps.Contains("RobloxPlayerBeta.exe") && state.Rules.First().GentleDpi &&
            state.Rules.First().Strategy=="ALT7","application with individual zapret and ByeDPI settings");
        var editor=new SubscriptionWindow(null,(Demo() with {Automatic=true}).WithPing(DemoPings()),true);
        root=(FrameworkElement)editor.Content;
        Snap("subscriptions",896,768);
        Check(editor.PingSummary.Text.Contains("42 мс") && editor.Selection.Text.Contains("Польша") &&
            FindButton(editor.Rows.Children[0],"✓  Авто")!=null,"fastest server highlighted at top");
        editor.PingSort.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(FindButton(editor.Rows.Children[0],"✓  Авто")==null && editor.Selection.Text.Contains("42 мс"),"sorting does not change automatic selection");
        Check(editor.Rows.Children.Count==8,"subscription list rendered");
        editor.Filter.Text="grpc";
        Check(editor.Rows.Children.Count==1 && FindButton(editor.Rows,"Выбрать")!=null,"gRPC filter");
        editor.Filter.Text="германия";
        Check(editor.Rows.Children.Count==2,"country search");
        FindButton(editor.Rows,"Выбрать")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(editor.Selection.Text.Contains("Германия 1"),"manual server selection");
        editor.Automatic.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(editor.Selection.Text.Contains("Автовыбор") && editor.Selection.Text.Contains("Польша") &&
            editor.Filter.Text=="","automatic selection includes fastest server outside filter");
        editor.Replace.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Snap("subscription-compact",746,588);
        var empty=new SubscriptionWindow(null,null,true);
        root=(FrameworkElement)empty.Content;
        Snap("import",868,738);
        empty.Input.Password="https://subscriptions.example.org/fake-sub";
        Check(!empty.PendingCheck.IsEnabled,"pasted link disables retry of the previous address");
        empty.Input.Clear();
        Check(empty.PendingCheck.IsEnabled,"clearing field restores pending retry");
        foreach(var site in MainWindow.Sites)Check(Brands.Find(site.Name,[])==site.Name,"mark for "+site.Name);
        foreach(var bundle in MainWindow.Bundles)Check(Brands.Find("Другое имя",bundle.Targets.Split(','))==bundle.Name,"mark by address "+bundle.Name);
        Check(Brands.Find("Видео",["www.youtube.com"])=="YouTube" && Brands.Find("Свой",["example.com","notyoutube.com","game.exe"])==null,"marks only for known addresses");
        foreach(var name in BrandData.Glyphs.Keys)Check(((System.Windows.Shapes.Path)Brands.Tile(name,[]).Child).Data.Bounds is {Width:>4 and <26,Height:>4 and <26},"shape "+name);
        foreach(var (name,shape) in IconData.Shapes)Check(Geometry.Parse(shape).Bounds is {Left:>=-.1,Top:>=-.1,Right:<=24.1,Bottom:<=24.1},"icon "+name);
        empty.Close();editor.Close();w.Close();app.Shutdown();
    }
    static Button? FindButton(DependencyObject parent,string name)
    {
        if(parent is Button b && b.Content as string==name)return b;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
            if(FindButton(VisualTreeHelper.GetChild(parent,i),name) is Button match)return match;
        return null;
    }
    static partial void Policy();
    private static partial Task Network();
}
