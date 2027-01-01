using Grid=System.Windows.Controls.Grid;
using Appearance=Moonlithe.Appearance;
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
            if(args.Contains("--youtube"))VoiceLive(false,false,args.Contains("--vpn"),true);
            else if(args.Contains("--voice") || args.Contains("--voice-direct")) VoiceLive(args.Contains("--voice-direct"),args.Contains("--original"),args.Contains("--vpn"));
            else if(args.Contains("--services")) CheckServices().GetAwaiter().GetResult();
            else if(args.Contains("--alt7-live")) Live().GetAwaiter().GetResult();
            else if(args.Contains("--alt7-parse")) Alt7Parse().GetAwaiter().GetResult();
            else if(args.Contains("--render"))Render("main","countries","marks");
            else if(args.Contains("--many"))ManyServers().GetAwaiter().GetResult();
            else if(args.Contains("--watch")){FailoverRules();LiveQueries();}
            else if(args.Contains("--worker"))WorkerRecovery().GetAwaiter().GetResult();
            else if(args.Contains("--faults"))WorkerFaults().GetAwaiter().GetResult();
            else if(args.Contains("--crashes"))WorkerCrashes().GetAwaiter().GetResult();
            else if(args.Contains("--lost"))WindowLost();
            else if(args.Contains("--render-watch"))RenderWatch();
            else if(args.Contains("--failover"))WindowFailover();
            else if(args.Contains("--update"))Updating().GetAwaiter().GetResult();
            else if(args.Contains("--codes"))Codes();
            else if(args.Contains("--render-order"))OrderRender();
            // The same in parts that can run side by side.
            else if(args.Contains("--render-main"))Render("main");
            else if(args.Contains("--render-countries"))Render("countries");
            else if(args.Contains("--render-marks"))Render("marks");
            else if(args.Contains("--window"))ShowWindow();
            else if(args.Contains("--film"))FilmPresses();
            else if(args.Contains("--film-countries"))FilmCountries();
            else if(args.Contains("--subscription-window"))SubscriptionLive();
            else if(args.Contains("--subscription"))LiveSubscription().GetAwaiter().GetResult();
            else if(args.Contains("--engines-window"))EnginesWindow();
            else if(args.Contains("--protocols"))Protocols().GetAwaiter().GetResult();
            else if(args.Contains("--engines-live"))EnginesLive().GetAwaiter().GetResult();
            else
            {
                if(!args.Contains("--network-only"))Policy();
                if(args.Contains("--network")||args.Contains("--network-only")){Network().GetAwaiter().GetResult();ManyServers().GetAwaiter().GetResult();Protocols().GetAwaiter().GetResult();}
            }
            Console.WriteLine($"Passed {checks} checks");
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
    static void VoiceLive(bool direct,bool original,bool vpn,bool youtube=false)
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

    static void Render(params string[] parts)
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
        void Press(FrameworkElement? tile)=>((Button)tile!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(parts.Contains("main"))
        {
            Snap("main");
            w.OpenAppearance(w,new RoutedEventArgs(Button.ClickEvent));
            Snap("theme");
            Press((Button)w.editor!.ColorsBar.Children[3]);
            Check(((SolidColorBrush)w.FindResource("Solid")).Color==Ui.Color("#357358").Color,"accent preview");
            Press((Button)w.editor!.Presets.Children[2]);
            w.editor.Side.IsChecked=true;
            w.editor.Side.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Snap("theme-small",896,586);
            Check(Grid.GetColumn(w.Sidebar)==1 && w.Hero.Height==144,"live layout changes");
            w.editor.Cancel();
            Check(Grid.GetColumn(w.Sidebar)==0 && w.Hero.Height==164,"cancel restores appearance");
            var file=Path.Combine(engines,"theme.json");
            var custom=new Appearance{Scene=2,Picture=File.ReadAllBytes("src/Forest.png"),Right=true,X=27};
            custom.Save(file);
            var loaded=Appearance.Read(file);
            Check(loaded.Media!=null && loaded.Right && loaded.X==27,"image and layout round trip");
            loaded.Media?.Dispose();
            Directory.Delete(engines,true);
            var gif=Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAAKAAAALAAAAAABAAEAAAICRAEAIfkEABQAAAAsAAAAAAEAAQAAAgJMAQA7");
            using(var media=new BannerMedia(gif)){
                Check(media.Animated && media.Delay==100,"GIF starts at frame zero");
                media.Next();Check(media.Delay==200,"GIF advances with original timing");
                media.Next();Check(media.Delay==100,"GIF loops");
            }
            Check(state.Rules.First(r=>r.Name=="Discord").Summary.StartsWith("Discord.exe  ·  discord.com"),"classic rule summary keeps applications visible");
            w.Landscape.Active=true;
            Snap("moon-on");
            Check(!w.Landscape.HasAnimatedProperties && System.Windows.Media.VisualTreeHelper.GetChildrenCount(w.Landscape)==0,"static landscape without moving layers");
            w.Landscape.Active=false;
            Check(w.Rows.Children.Count==state.Rules.Count,"all rules displayed");
            w.FindBox.Text="Discord.exe";Check(w.Rows.Children.Count==1,"search by application");
            w.FindBox.Text="";
            w.OpenEdit(null);
            Snap("add");
            Snap("add-compact",896,586);
            for(int i=1;i<5;i++){w.PresetScroll.ScrollToVerticalOffset(i*430);Snap("add-"+i);}
            w.PresetSearch.Text="note";
            Check(w.PresetItems.Children.OfType<System.Windows.Controls.Primitives.UniformGrid>().Sum(g=>g.Children.Count) is >0 and <4 && FindButton(w.PresetItems,"Gemini")!=null,"search in the catalog by address");
            w.PresetSearch.Text="example.org";
            Check(FindButton(w.PresetItems,"example.org")!=null,"an unknown address is offered as it is");
            w.PresetSearch.Text="нет такого";
            Check(FindButton(w.PresetItems,"нет такого")==null,"words are not an address");
            w.ManualButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            w.EditName.Text="My server";w.EditTargets.Text="example.org\nZen.exe";
            Snap("add-form");
            Snap("add-form-compact",896,586);
            var save=FindButton(w.Overlay,"Сохранить")!;
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(state.Rules.First().Name=="My server" && state.Rules.Count==7,"save in rule editor");
            var picker=PickerOf(w.Rows.Children[0]);
            var shownRow=w.Rows.Children[0];
            foreach(var mode in new[]{Route.Vpn,Route.Direct,Route.Dpi}){
                FindButton(picker,Ui.Label(mode))!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(state.Rules[0].Mode==mode,"mode button "+mode);
                picker=PickerOf(w.Rows.Children[0]);
            }
            Check(w.Rows.Children[0]==shownRow && picker.Value==Route.Dpi,"a new mode keeps the row and moves its highlight");
            FindButton(w.GlobalMode,Ui.Label(Route.Vpn))!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            double Top(){root.Measure(new(1086,792));root.Arrange(new Rect(0,0,1086,792));root.UpdateLayout();return w.GlobalMode.TranslatePoint(new System.Windows.Point(),root).Y;}
            double Side()=>w.Rows.ActualWidth;
            double told=Top(),wide=Side();Check(w.Notice.Visibility==Visibility.Visible && w.NoticeText.Text.Contains("Сервер не добавлен") && w.NoticeText.Text.Contains("заблокированы"),"warning without a server");
            Check(Side()==wide,"a scrollbar does not change the width");
            Snap("notice");
            FindButton(w.GlobalMode,Ui.Label(Route.Direct))!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(w.Notice.Visibility==Visibility.Collapsed && Top()==told,"a message does not move the page");
            var way=Enumerable.Range(0,101).Select(i=>Motion.Glide.Ease(i/100d)).ToArray();
            Check(way[0]==0 && Math.Abs(way[100]-1)<1e-9 && way.Max()<1.004 && way[33]>.55,"highlight starts at once and does not overshoot");
            Snap("compact",896,586);
            w.ShowPage(1);Snap("server");w.ShowPage(2);Snap("check");
            w.ShowPage(3);Snap("settings");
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
            Check(w.HeroLine.Text=="2 из 24   ·   GENERAL","inline DPI selection progress without keyboard hint");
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
            FindButton(w.PresetItems,"Roblox")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(state.Rules.First().Apps.Contains("RobloxPlayerBeta.exe") && state.Rules.First().GentleDpi &&
                state.Rules.First().Strategy=="ALT7","application with individual zapret and ByeDPI settings");
            root=(FrameworkElement)w.Content;
            w.ShowPage(0);w.subscription=DemoWorld() with {Area="NL"};w.ShowSubscription();
            Snap("main-server");Snap("main-wide",1920,1040);
            Check(w.Rows.Orientation==System.Windows.Controls.Orientation.Vertical && w.Rows.Children.OfType<System.Windows.Controls.Border>().All(row=>row.Height==58 && ((System.Windows.Controls.DockPanel)row.Child).Children[0] is Button),"single column and rightmost edit button even at full width");
            w.ShowPage(1);Snap("server-page");Snap("server-page-small",896,586);
            w.subscription=Two();w.ShowSubscription();Snap("server-several");
            Check(w.SubscriptionTitle.Text=="Рабочая и ещё 1" && w.ServerPlace.Text=="Нидерланды" && w.ServerNode.Text.Contains("Office 1") && w.SubscriptionInfo.Text.StartsWith("Использовано 1 ГБ"),"the page of the server with several subscriptions");
            w.subscription=null;w.ShowSubscription();
            var empty=new SubscriptionWindow(null,null,true);
            root=(FrameworkElement)empty.Content;
            Snap("import",978,788);
            empty.Input.Password="https://subscriptions.example.org/fake-sub";
            Check(!empty.PendingCheck.IsEnabled,"pasted link disables retry of the previous address");
            empty.Input.Clear();
            Check(empty.PendingCheck.IsEnabled,"clearing field restores pending retry");
            empty.Close();
        }
        if(parts.Contains("countries"))
        {
            var editor=new SubscriptionWindow(null,(Demo() with {Automatic=true}).WithPing(DemoPings()),true);
            root=(FrameworkElement)editor.Content;
            PlaceTile Of(GlideList list,string key)=>(PlaceTile)list.Item(key)!;
            Snap("subscriptions",978,788);
            Check(editor.PlaceText.Text=="Польша" && editor.BigTime.Text=="42 мс" && editor.Selection.Text.Contains("Самый быстрый") && editor.BigFlag.Code=="PL","fastest server in the header");
            Check(editor.CountryList.Keys.SequenceEqual(new[]{"","PL","DE","NL","SE","FR","FI","BG"}) && editor.CountryList.Selected=="" &&
                Of(editor.CountryList,"DE").Time=="68 мс" && Of(editor.CountryList,"BG").Time=="нет ответа","countries by ping, silent ones last");
            Check(editor.ServerList.Keys.Count==9 && editor.ServerList.Keys[1]=="5" && editor.ServerList.Selected=="","all servers by ping");
            Press(editor.CountryList.Item("DE"));
            Snap("subscription-country",978,788);
            Check(editor.PlaceText.Text=="Германия" && editor.Selection.Text.Contains("Германия 1") && editor.BigTime.Text=="68 мс" &&
                editor.CountryList.Selected=="DE" && editor.ServerList.Keys.SequenceEqual(new[]{"","1","2"}),"one click selects a country and its fastest server");
            Press(editor.ServerList.Item("2"));
            Check(editor.Selection.Text.Contains("Германия 2") && editor.Selection.Text.Contains("вручную") && editor.ServerList.Selected=="2" && editor.CountryList.Selected=="DE","manual server selection");
            editor.Filter.Text="grpc";
            Check(editor.ServerList.Keys.SequenceEqual(new[]{"6"}) && editor.CountryList.Keys.SequenceEqual(new[]{"FI"}),"gRPC filter");
            editor.Filter.Text="германия";
            Check(editor.ServerList.Keys.Count==2 && editor.CountryList.Keys.SequenceEqual(new[]{"DE"}) && editor.Lists.Visibility==Visibility.Visible && editor.Nothing.Visibility!=Visibility.Visible,"country search");
            editor.Filter.Text="нет такого";
            Check(editor.Nothing.Visibility==Visibility.Visible && editor.Lists.Visibility!=Visibility.Visible && editor.ServerList.Keys.Count==0,"nothing found");
            editor.Filter.Clear();
            Press(editor.CountryList.Item("BG"));
            Check(editor.PlaceText.Text=="Болгария" && editor.BigTime.Text=="Нет ответа","a country without answers");
            Press(editor.CountryList.Item(""));
            Check(editor.PlaceText.Text=="Польша" && editor.ServerList.Keys.Count==9,"automatic selection returns to the whole list");
            editor.Replace.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Snap("subscription-compact",818,618);
            var atlas=new SubscriptionWindow(null,DemoWorld(),true);
            root=(FrameworkElement)atlas.Content;
            Snap("countries",978,788);
            Press(atlas.CountryList.Item("NL"));
            Snap("country",978,788);
            foreach(string code in new[]{"US","RU","JP","HK"}){Press(atlas.CountryList.Item(code));Snap("country-"+code,978,788);}
            Press(atlas.CountryList.Item("DE"));
            Press(atlas.MapButton);
            Check(atlas.Map.IsOpen && !atlas.Below.IsVisible && atlas.Below.Visibility==Visibility.Hidden && atlas.MapBar.Visibility==Visibility.Visible,"the map takes the whole window");
            Snap("map",978,788);
            atlas.Map.Click(atlas.Map.Where("SE"));
            Check(atlas.PlaceText.Text=="Швеция" && atlas.CountryList.Selected=="SE" && atlas.Map.IsOpen,"a click on the map chooses the country");
            for(int i=0;i<3;i++)Press(atlas.ZoomIn);
            Snap("map-near",978,788);
            for(int i=0;i<9;i++)Press(atlas.ZoomOut);
            Press(atlas.MapAuto);
            Snap("map-far",978,788);
            Check(atlas.PlaceText.Text=="Россия" && atlas.CountryList.Selected=="","automatic choice from the map");
            Press(atlas.MapDone);
            Snap("map-closed",978,788);
            Check(!atlas.Map.IsOpen && atlas.Below.Visibility==Visibility.Visible && atlas.MapBar.Visibility==Visibility.Hidden,"back to the lists");
            atlas.Map.Click(atlas.Map.Where("FI"));
            Check(atlas.PlaceText.Text=="Финляндия" && !atlas.Map.IsOpen,"a click on the small globe chooses a country too");
            atlas.Map.Click(atlas.Map.Where("FI")+new Vector(-190,40));
            Check(atlas.Map.IsOpen,"a click on the sea opens the map");
            atlas.Close();editor.Close();
            SeveralRender((name,x,y)=>Snap(name,x,y),x=>root=x,Press);
        }
        if(parts.Contains("marks"))
        {
            foreach(var site in Catalog.Services)Check(Brands.Find(site.Name,[])==site.Name,"mark for "+site.Name);
            foreach(var site in Catalog.Services)foreach(string target in site.All.Split(','))Check(Brands.Find("Другое имя",[target])==site.Name,"mark by address "+target);
            Check(Brands.Find("Видео",["www.youtube.com"])=="YouTube" && Brands.Find("Свой",["example.com","notyoutube.com","game.exe"])==null,"marks only for known addresses");
            foreach(var name in BrandData.Glyphs.Keys)Check(((System.Windows.Shapes.Path)Brands.Tile(name,[]).Child).Data.Bounds is {Width:>4 and <26,Height:>4 and <26},"shape "+name);
            foreach(var (name,shape) in IconData.Shapes)Check(Geometry.Parse(shape).Bounds is {Left:>=-.1,Top:>=-.1,Right:<=24.1,Bottom:<=24.1},"icon "+name);
            // Every moving icon at several moments: from left to right, then held.
            var sheet=new System.Windows.Controls.Primitives.UniformGrid{Columns=16,Background=Ui.Color("#15131E")};
            foreach(var name in IconData.Moving.Keys)
                foreach(var (clock,hold) in new[]{(-1d,0d),(.1,0),(.25,0),(.4,0),(.6,0),(.85,0),(-1,.5),(-1,1)})
                {
                    var icon=new Glyph{Kind=name,Width=34,Height=34};
                    icon.SetValue(Glyph.ClockProperty,clock);icon.SetValue(Glyph.HoldProperty,hold);
                    sheet.Children.Add(icon);
                }
            root=sheet;Snap("icons",16*56,(IconData.Moving.Count+1)/2*50);
        }
        w.Close();app.Shutdown();
    }
    static ModePicker PickerOf(UIElement row)=>((System.Windows.Controls.DockPanel)((System.Windows.Controls.Decorator)row).Child).Children.OfType<ModePicker>().Single();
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
