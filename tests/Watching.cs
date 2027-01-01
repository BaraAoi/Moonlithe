using Moonlithe;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Application=System.Windows.Application;
using Button=System.Windows.Controls.Button;
using Size=System.Windows.Size;

internal static partial class Tests
{
    static void Shoot(FrameworkElement root,string file,int x=1086,int y=792)
    {
        Directory.CreateDirectory(".cache/render");
        var size=new Size(x,y);
        root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
        var target=new RenderTargetBitmap(x,y,96,96,PixelFormats.Pbgra32);target.Render(root);
        using var stream=File.Create(".cache/render/"+file+".png");
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(target));encoder.Save(stream);
    }
    static Settings Nine()=>new(){PresetVersion=2,Rules=[
        Rule.Create("YouTube",Settings.YouTube,Route.Dpi),Rule.Create("Discord",Settings.Discord,Route.Dpi),
        Rule.Create("Telegram","Telegram.exe,telegram.org,t.me,telegram.me",Route.Vpn),
        Rule.Create("ChatGPT","chatgpt.com,openai.com,oaistatic.com,oaiusercontent.com",Route.Vpn),
        Rule.Create("Spotify","Spotify.exe,spotify.com,scdn.co,spotifycdn.com",Route.Vpn),
        Rule.Create("Steam","steam.exe,steamwebhelper.exe,steampowered.com,steamcommunity.com,steamstatic.com",Route.Direct),
        Rule.Create("Roblox","roblox.com,rbxcdn.com",Route.Dpi),Rule.Create("Сбербанк","sberbank.ru,sber.ru,sbrf.ru",Route.Direct),
        Rule.Create("Кинопоиск","kinopoisk.ru,kinopoisk.net",Route.Direct)]};

    static void RenderWatch()
    {
        var app=Application.Current??new App();if(app is App own)own.InitializeComponent();
        var state=Nine();
        var w=new MainWindow(state,true,new EngineStore(Path.Combine(".cache/tests",Guid.NewGuid().ToString("N"))));
        var root=(FrameworkElement)w.Content;
        w.subscription=DemoWorld() with {Active=true,Area="NL"};w.ShowSubscription();w.SetNotice(null);
        Check(w.Notice.Visibility==Visibility.Collapsed,"a subscription is enough for the rules with VPN");
        Shoot(root,"now-off");
        w.Landscape.Active=true;w.HeroTitle.Text="Правила включены";w.HeroLine.Text="Активные правила     Анти-DPI  3     ·     VPN  3";
        w.ConnectText.Text="Выключить";w.Connect.Background=Ui.Color("#2BFFFFFF");w.StatusDot.Fill=Ui.Color("#5BD08D");w.MiniStatus.Text="Включено";
        Shoot(root,"now-on");

        // Live connections.
        var plan=state.Profile(false);
        var nl=Profile.NodeKey(w.subscription.Nodes[0]);
        int made=0;
        Connection Link(string host,string address,string program,string way,long down,int port=443,bool udp=false)=>
            new("c"+made++,host,address,port,program,udp,down/9,down,DateTimeOffset.UtcNow.AddSeconds(-made),way);
        Connection[] list=[
            Link("rr3---sn-4g5e6nsk.googlevideo.com","142.250.1.1","chrome.exe","direct",48_300_000),Link("www.youtube.com","142.250.1.2","chrome.exe","direct",1_900_000),
            Link("gateway.discord.gg","162.159.1.1","Discord.exe","direct",640_000),Link("chatgpt.com","104.18.1.1","chrome.exe","v"+nl,2_400_000),
            Link("ab.chatgpt.com","104.18.1.2","chrome.exe","v"+nl,90_000),Link("","149.154.167.50","Telegram.exe","v"+nl,5_200_000),
            Link("steamcommunity.com","23.1.1.1","steam.exe","direct",310_000),Link("api.github.com","140.82.1.1","Code.exe","direct",22_000),
            Link("scontent.cdninstagram.com","157.240.1.1","chrome.exe","direct",7_800_000),Link("","203.0.113.9","","direct",4_000,8443),
            Link("nas.lan","192.168.1.5","explorer.exe","direct",99_000_000,445)];
        w.ShowPage(5);
        Check(w.LinksPage.Visibility==Visibility.Visible && w.PageTitle.Text=="Подключения" && w.NoLinks.Visibility==Visibility.Collapsed,"nothing is said before the first answer");
        w.ShowLinks([],true);Check(w.NoLinks.Visibility==Visibility.Visible,"an empty list says so");
        w.ShowLinks(list,true);
        RuleRow[] Rows()=>w.Links.Children.OfType<RuleRow>().ToArray();
        RuleRow Row(string title)=>Rows().Single(r=>r.Title.Text==title);
        Shoot(root,"links");Shoot(root,"links-small",896,586);
        bool Lined(){var seen=Rows().Where(r=>r.Visibility==Visibility.Visible).ToArray();return seen[0].BorderThickness.Top==0 && seen.Skip(1).All(r=>r.BorderThickness.Top==1);}
        w.LinkFind.Text="chrome";Check(Rows()[1].Visibility==Visibility.Visible && Lined(),"lines only between the rows that are found");
        w.LinkFind.Text="steam";Check(Rows().Count(r=>r.Visibility==Visibility.Visible)==1 && Lined(),"a single row has no line above it");w.LinkFind.Text="";
        w.ApplyLook(new(){Base="#0E1120",Accent="#5367AC",Row=50});
        w.ShowLinks([..list,Link("late.example.net","198.51.100.9","zen.exe","direct",1)],true);
        Check(Rows().Length==10 && Rows().All(r=>r.Height==50) && Lined(),"the chosen look reaches this page, later rows too");Shoot(root,"links-look");
        w.ApplyLook(new());Check(Rows().All(r=>r.Height==58),"and the usual one comes back");
        w.ShowPage(5);w.ShowLinks(list,true);
        Check(Rows().Length==9 && Rows()[0].Title.Text=="googlevideo.com" && Rows().All(r=>!r.Title.Text.Contains("lan")),"one line for a program and a site, the busiest first, nothing local");
        Check(Row("chatgpt.com").Note.Text.StartsWith("chrome.exe, 2 соединения, 2,6 МБ, ") && Row("chatgpt.com").Picker.Value==Route.Vpn && Row("chatgpt.com").Note.Text.EndsWith(w.subscription.Nodes[0].Caption),
            "program, count, traffic and server: "+Row("chatgpt.com").Note.Text);
        Check(Row("googlevideo.com").Picker.Value==Route.Dpi && Row("cdninstagram.com").Picker.Value==Route.Direct && Row("Telegram.exe").Picker.Value==Route.Vpn,"the mode is the one of the rule");
        void Press(RuleRow row,Route mode)=>FindButton(row.Picker,Ui.Label(mode))!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        int before=state.Rules.Count;
        Press(Row("cdninstagram.com"),Route.Vpn);
        Check(state.Rules.Count==before+1 && state.Rules[0] is {Name:"Instagram",Mode:Route.Vpn} && state.Rules[0].Domains.Contains("instagram.com"),"one click makes a rule for the whole service");
        Check(Row("cdninstagram.com").Picker.Value==Route.Vpn && w.Notice.Visibility==Visibility.Visible,"and the line shows it");
        Press(Row("googlevideo.com"),Route.Vpn);
        Check(state.Rules.Count==before+1 && state.Rules.Single(r=>r.Name=="YouTube").Mode==Route.Vpn && Row("youtube.com").Picker.Value==Route.Vpn,"a click on a known service changes its rule");
        Press(Row("github.com"),Route.Vpn);Press(Row("203.0.113.9"),Route.Dpi);
        Check(state.Rules[1].Domains.Contains("github.com") && state.Rules[0].Addresses.SequenceEqual(["203.0.113.9"]),"a program without a name gives a rule for the address");
        state.Rules.RemoveAll(r=>r.Name=="Telegram");
        w.ShowLinks([Link("","149.154.167.50","Telegram.exe","direct",5_200_000)],true);
        Press(Row("Telegram.exe"),Route.Direct);Press(Row("Telegram.exe"),Route.Vpn);
        Check(state.Rules[0].Name=="Telegram" && state.Rules[0].Apps.Contains("Telegram.exe"),"a program without names gives a rule for the program");
        w.ShowLinks([list[7]],true);
        Check(Rows().Length>1 && Row("github.com").Opacity==1 && Row("steamcommunity.com").Opacity<1 && Row("steamcommunity.com").Note.Text.Contains("закрыто"),"a closed connection fades, it does not jump out of the list");
        w.LinkFind.Text="code";Check(Rows().Count(r=>r.Visibility==Visibility.Visible)==1,"search by program");w.LinkFind.Text="";
        Row("github.com").Edit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(w.Overlay.Visibility==Visibility.Visible && w.EditTargets.Text.Contains("github.com") && w.RemoveRule.Visibility==Visibility.Visible,"the pencil opens the rule");
        w.Overlay.Visibility=Visibility.Collapsed;
        w.ShowPage(5);w.ShowLinks([Link("a.example.org","198.51.100.7","zen.exe","direct",0)],false);
        Row("example.org").Edit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(w.EditTitle.Text=="Новое правило" && w.EditTargets.Text=="example.org" && w.EditName.Text=="example.org","or a new one, already filled in");
        w.Overlay.Visibility=Visibility.Collapsed;

        // Protection and its switches.
        w.ShowPage(3);Shoot(root,"settings-vpn");
        Check(w.FailoverOption.IsChecked==true && w.GuardOption.IsChecked==false,"failover is on from the start, closing everything is a choice");
        w.GuardOption.IsChecked=true;w.GuardOption.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(state.LeakGuard && state.Profile(false).LeakGuard && state.Profile(false).Copy().LeakGuard,"the switch gets into the rules");
        Check(w.Notice.Visibility==Visibility.Collapsed||w.NoticeText.Text!="","settings keep their message");

        // The program itself among the updates.
        w.ShowPage(4);w.EnginesPage.ScrollToEnd();
        Check(w.AppVersion.Text==Edition.Version && w.AppPanel.Link.Parent is System.Windows.Controls.Grid {Parent:DockPanel {Parent:null}},"one source, so no link to edit");
        w.ShowApp(new Updater("unused","unused","0.5.3-beta.1"),[]);Check(w.AppPanel.Found==null && w.AppPanel.Status.Text.Contains("пока нет"),"no releases yet");
        Shoot(root,"update-none");
        w.ShowApp(new Updater("unused","unused","0.5.3-beta.1"),[new(Updater.Source,"v0.5.4",new DateTimeOffset(2027,1,15,12,0,0,TimeSpan.Zero),[new("Moonlithe-0.5.4-win-x64.zip",81_000_000,new string('A',64),Updater.Source.Api)])]);
        Check(w.AppPanel.Found?.Release.Tag=="v0.5.4" && (string)w.AppPanel.Action.Content=="Обновить до 0.5.4","a newer version is offered");
        Shoot(root,"update-found");
        w.AppPanel.Begin("Загружаю Moonlithe-0.5.4-win-x64.zip…",true,default);w.AppPanel.Progress(.4);Shoot(root,"update-load");w.AppPanel.End();

        // The menu of the tray.
        var place=new System.Windows.Forms.ToolStripMenuItem("Страна VPN");
        w.FillCountries(place);
        var names=place.DropDownItems.OfType<System.Windows.Forms.ToolStripMenuItem>().ToArray();
        Check(names[0].Text=="Самый быстрый" && !names[0].Checked && names.Single(i=>i.Checked).Text=="Нидерланды" && names.Skip(1).All(i=>i.Image!=null),"countries with flags, the chosen one is marked");
        var times=names.Skip(1).Select(i=>i.ShortcutKeyDisplayString??"").Where(t=>t!="").Select(t=>int.Parse(t.Split(' ')[0])).ToArray();
        Check(times.Length>0 && times.SequenceEqual(times.Order()),"the nearest first");
        using(var menu=NightMenu.Create())
        {
            foreach(var i in place.DropDownItems.Cast<System.Windows.Forms.ToolStripItem>().Take(12).ToArray())menu.Items.Add(i);
            menu.CreateControl();menu.PerformLayout();var fit=menu.GetPreferredSize(default);menu.Size=fit;
            using var picture=new System.Drawing.Bitmap(fit.Width,fit.Height);
            menu.DrawToBitmap(picture,new(0,0,fit.Width,fit.Height));picture.Save(".cache/render/tray.png");
        }
        w.PickCountry("DE").GetAwaiter().GetResult();
        Check(w.subscription is {Automatic:true,Area:"DE"} && w.NoticeText.Text.Contains("Германия"),"a country from the tray is kept while the rules are off");
        w.Close();
    }

    // The window, the session, the worker and two servers together. Only the elevation and the TUN are missing.
    static void WindowFailover()
    {
        var app=Application.Current??new App();if(app is App own)own.InitializeComponent();
        var frame=new System.Windows.Threading.DispatcherFrame();
        Exception? failed=null;
        app.Dispatcher.InvokeAsync(async ()=>{
            try{await Run();}catch(Exception e){failed=e;}finally{frame.Continue=false;}
        });
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        if(failed!=null)throw failed;

        async Task Run()
        {
            using var rig=await Task.Run(()=>Rig.Start("Амстердам","Токио","Осака"));
            if(!rig.Online)return;
            var state=new Settings{PresetVersion=2,LeakGuard=true,Rules=[Rule.Create("Site","192.0.2.90",Route.Vpn)]};
            var w=new MainWindow(state,true,new EngineStore(Path.Combine(".cache/tests",Guid.NewGuid().ToString("N")))){session=new Session{Local=(rig.FromWorker,rig.ToWorker)}};
            var root=(FrameworkElement)w.Content;
            w.subscription=new Subscription{Title="Тест",Nodes=[..rig.Nodes],Active=true,Automatic=true,Ping=new PingReport(DateTimeOffset.UtcNow,false,[40,90,70])};
            Subscription Sub()=>w.subscription!;
            var plan=rig.Plan(state.Rules[0].CheckedCopy());plan.LeakGuard=true;
            await w.session.Apply(plan);
            async Task Beat(bool now=true){if(now)w.nextProbe=default;await w.Pulse();}
            await Beat();
            Check(w.session.Healthy && w.silent=="" && w.session.Current!.Node==rig.Nodes[0] && w.HeroTitle.Text!="","a living server is left alone");
            int core=rig.Worker.EnginePid;
            rig.Servers[0].Dispose();
            var clock=System.Diagnostics.Stopwatch.StartNew();
            await Beat();
            Check(Profile.NodeKey(w.session.Current!.Node!)==Profile.NodeKey(rig.Nodes[0]),"one lost answer changes nothing");
            await Beat();
            string now=w.session.Current!.Node!.Caption;
            Check(now is "Осака" or "Токио" && Sub().Nodes[Sub().Index].Caption==now && Sub().Ping!.Ms[0]==null && w.NoticeText.Text.Contains("«Амстердам» не отвечает") && w.NoticeText.Text.Contains(now),"the window moves to a living server: "+w.NoticeText.Text);
            Check(rig.Worker.EnginePid==core && await rig.Reaches(),$"traffic goes on without a restart, {clock.ElapsedMilliseconds} ms after the first silence");
            Check(!w.session.Current.Rules.Any(r=>r.ServerId!=""),"the rules stay as they were");

            // Picked by hand: only a message.
            int used=Sub().Index;
            w.subscription=Sub() with {Automatic=false};
            rig.Servers[used].Dispose();
            await Beat();await Beat();
            Check(w.session.Current!.Node!.Caption==now && w.silent.Contains(now) && w.NoticeText.Text.Contains("вручную"),"a server picked by hand is not replaced: "+w.NoticeText.Text);
            Shoot(root,"silent");
            // Automatic again: the last one that lives.
            w.subscription=Sub() with {Automatic=true};
            await Beat();
            Check(w.session.Current!.Node!.Caption!=now && w.silent=="" && await rig.Reaches(),"automatic again: "+w.session.Current.Node.Caption);
            // Nobody answers: nothing is switched and nothing breaks.
            string last=w.session.Current.Node.Caption;
            foreach(var server in rig.Servers)server.Dispose();
            await Beat();await Beat();
            Check(w.session.Current!.Node!.Caption==last && w.silent.Contains("не отвечают") && w.session.Active,"no network: "+w.silent);
            await rig.Again(Sub().Index);
            await Beat();
            Check(w.silent=="" && await rig.Reaches(),"the server is back and so is the line about it");

            // The core dies: closed, said, opened again.
            rig.KillCore();await Task.Delay(150);rig.KillCoreWhenBack();
            for(int i=0;i<40 && !w.HeroTitle.Text.Contains("недоступен");i++){await Beat(false);await Task.Delay(40);}
            Check(w.HeroTitle.Text=="VPN недоступен" && w.HeroLine.Text.Contains("закрыты") && rig.Block.Active,"closed connections are told about");
            Shoot(root,"closed");
            for(int i=0;i<60 && rig.Block.Active;i++)await Task.Delay(100);
            await Beat(false);
            Check(w.HeroTitle.Text=="Правила включены" && !rig.Block.Active,"and the return as well");

            // Another country from the tray while the rules work.
            await rig.Again(1);await rig.Again(2);await rig.Again(0);
            await w.PickCountry("");
            Check(w.session.Active && await rig.Reaches() && w.NoticeText.Text.StartsWith("VPN: Самый быстрый"),"the tray moves a running tunnel: "+w.NoticeText.Text);
            await w.session.Stop();
            Check(!w.session.Active && !rig.Block.Active,"everything is off again");
        }
    }
}
