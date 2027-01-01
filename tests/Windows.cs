using Moonlithe;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Button=System.Windows.Controls.Button;

// What the windows do with the user's choices. Nothing is shown on the screen and nothing leaves the test folder.
internal static partial class Tests
{
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Hold<T>(object owner,string field)=>(T)owner.GetType().GetField(field,Hidden)!.GetValue(owner)!;
    static void Click(Button? b)=>b!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static void Lay(FrameworkElement root){root.Measure(new(1086,792));root.Arrange(new Rect(0,0,1086,792));root.UpdateLayout();}
    // Runs a hidden asynchronous method of a window to its end, together with everything it puts on the queue of the window.
    static T Finished<T>(object owner,string method,params object?[] args)
    {
        var task=(Task)owner.GetType().GetMethod(method,Hidden)!.Invoke(owner,args)!;
        var frame=new DispatcherFrame();
        task.ContinueWith(_=>frame.Continue=false,TaskScheduler.Default);
        if(!task.IsCompleted)Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
        return task is Task<T> result?result.Result:default!;
    }

    static void Windows()
    {
        var before=SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var app=new App();app.InitializeComponent();
        // The windows here are closed one after another, the resources have to stay.
        app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        try{RuleDialog();RuleCatalog();ServerOfRules();MainPage();VoiceButton();CountryWindow();ImportWindow();FailedRefresh();}
        finally{app.Shutdown();SynchronizationContext.SetSynchronizationContext(before);}
    }
    static MainWindow Opened(Settings state,Subscription? sub=null)
    {
        var w=new MainWindow(state,true,new EngineStore(Path.Combine(".cache/tests",Guid.NewGuid().ToString("N")))){subscription=sub};
        w.ShowSubscription();Lay((FrameworkElement)w.Content);
        return w;
    }
    static void Pick(ModePicker picker,Route mode)=>Click(FindButton(picker,Ui.Label(mode)));

    static void RuleDialog()
    {
        var state=Settings.Factory();var sub=DemoWorld();var w=Opened(state,sub);
        string key=Profile.NodeKey(sub.Nodes[4]);
        void Save(){Lay((FrameworkElement)w.Content);Click(FindButton(w.Overlay,"Сохранить"));}
        w.OpenEdit(null);Click(w.ManualButton);
        w.EditName.Text="Работа";w.EditTargets.Text="example.org\nzen.exe";Pick(w.EditMode,Route.Vpn);
        w.EditServer.SelectedValue=key;w.EditStrategy.SelectedValue="ALT5";w.EditAppStrategy.SelectedValue="gentle";
        Save();
        Check(state.Rules.Count==7 && state.Rules[0] is {Name:"Работа",Mode:Route.Vpn,Strategy:"ALT5",GentleDpi:true} made && made.ServerId==key &&
            made.Domains.SequenceEqual(["example.org"]) && made.Apps.SequenceEqual(["zen.exe"]),"a new rule keeps the server, the strategy and the ByeDPI mode that were chosen");
        w.OpenEdit(state.Rules[0]);
        Check(w.EditServer.SelectedValue as string==key && w.EditStrategy.SelectedValue as string=="ALT5" && w.EditAppStrategy.SelectedValue as string=="gentle" && w.EditMode.Value==Route.Vpn,"the dialog opens with what was saved");
        Cancel(w);
        var names=state.Rules.Select(r=>r.Name).ToArray();
        w.OpenEdit(state.Rules[3]);w.EditName.Text="Мессенджер";Save();
        names[3]="Мессенджер";
        Check(state.Rules.Select(r=>r.Name).SequenceEqual(names) && !w.Overlay.IsVisible,"editing changes the rule in its place");
        // A refused rule leaves everything as it was and says which rule already has the address.
        w.OpenEdit(state.Rules[3]);w.EditTargets.Text="t.me\nwww.new.example\nyoutube.com";Save();
        Check(w.Overlay.Visibility==Visibility.Visible && w.EditHint.Text.Contains("YouTube") && w.EditHint.Text.Contains("youtube.com") && !state.Rules[3].Domains.Contains("www.new.example"),"an address of another rule is refused and that rule is named");
        Cancel(w);
        // The server of the rule has left the subscription. Saving the rule must not turn it into the common choice.
        state.Rules[0].ServerId=new string('A',64);
        w.OpenEdit(state.Rules[0]);w.EditName.Text="Работа 2";Save();
        Check(state.Rules[0].Name=="Работа 2" && state.Rules[0].ServerId==new string('A',64),"a missing pinned server is not replaced by saving the rule");
        w.Close();
    }
    static void Cancel(MainWindow w){Lay((FrameworkElement)w.Content);Click(FindButton(w.FormPanel,"Отмена"));Check(!w.Overlay.IsVisible,"the dialog closes without saving");}

    static void RuleCatalog()
    {
        var state=Settings.Factory();var w=Opened(state);
        Button Offered(string name){Lay((FrameworkElement)w.Content);return FindButton(w.PresetItems,name)??throw new Exception("Not in the catalog: "+name);}
        foreach(var (name,preset,wanted) in new[]{("Сбер",Route.Vpn,Route.Direct),("Miro",Route.Vpn,Route.Vpn),("Udemy",Route.Dpi,Route.Dpi)})
        {
            w.OpenEdit(null);Pick(w.PresetMode,preset);Click(Offered(name));
            Check(state.Rules[0].Name==name && state.Rules[0].Mode==wanted && !w.Overlay.IsVisible,$"{name} from the catalog in the mode {preset} becomes {wanted}");
        }
        state.Rules.Add(Rule.Create("Заметки","notion.so",Route.Direct));
        w.OpenEdit(null);Click(Offered("Notion"));
        Check(state.Rules[0].Name=="Notion" && state.Rules[0].Domains.Contains("notion.site") && !state.Rules[0].Domains.Contains("notion.so"),"an address of another rule is not taken from the catalog");
        w.OpenEdit(null);
        Check(!Offered("Notion").IsEnabled && !Offered("YouTube").IsEnabled && Offered("GitLab").IsEnabled,"a service that is already in the rules cannot be added twice");
        Cancel(w);
        // Adding to an existing rule only fills the form. It is saved by its own button.
        var steam=state.Rules.Single(r=>r.Name=="Steam");int at=state.Rules.IndexOf(steam),count=state.Rules.Count;
        w.OpenEdit(steam);
        Lay((FrameworkElement)w.Content);Click(FindButton(w.FormPanel,"Из каталога"));
        Click(Offered("GOG"));
        Check(w.Overlay.Visibility==Visibility.Visible && w.EditTargets.Text.Contains("gog.com") && w.EditTargets.Text.Contains("steam.exe") && state.Rules.Count==count && !state.Rules[at].Domains.Contains("gog.com"),"a service for an existing rule waits for saving");
        Lay((FrameworkElement)w.Content);Click(FindButton(w.Overlay,"Сохранить"));
        Check(state.Rules.Count==count && state.Rules[at] is {Name:"Steam"} both && both.Domains.Contains("gog.com") && both.Domains.Contains("steampowered.com"),"then the rule holds both services");
        w.Close();
    }
    // Which VPN the rules get when they are switched on or checked.
    static void ServerOfRules()
    {
        var sub=DemoWorld() with {Automatic=false,Index=5};var state=Settings.Factory();
        var w=Opened(state,sub);
        Profile Plan(params string[] pins)
        {
            var p=new Profile{Rules=[Rule.Create("общий","one.example.org",Route.Vpn),..pins.Select((key,i)=>{var r=Rule.Create("свой "+i,$"pin{i}.example.org",Route.Vpn);r.ServerId=key;return r;})]};
            Finished<bool>(w,"SelectVpn",p,false,false);
            return p;
        }
        Exception? Refused(Func<Profile> work){try{work();return null;}catch(InvalidDataException e){return e;}}
        string key=Profile.NodeKey(sub.Nodes[7]);
        var plan=Plan(key);
        Check(plan.Node==sub.Nodes[5] && plan.Vpn==null && plan.Pins[key]==sub.Nodes[7],"rules get the chosen server of the subscription and their own servers");
        Check(Refused(()=>Plan(new string('A',64)))!=null,"a pinned server that is not in the subscription stops the start");
        var guard=VpnConfig.Parse(Config(Key(),Key()));state.Server=Vault.Seal(guard);
        Check(Plan() is {Node:not null,Vpn:null},"an active subscription is used instead of WireGuard");
        w.subscription=sub with {Active=false};
        plan=Plan();Check(plan.Node==null && plan.Vpn?.PrivateKey==guard.PrivateKey,"without an active subscription WireGuard is used");
        Check(Refused(()=>Plan(key))!=null,"a switched off subscription does not serve pinned rules");
        // A running tunnel holds 255 servers. A switch among them needs no restart, any other server does.
        static Subscription Half(string title)=>Sub(title,$"https://{title}.example/x",[..Enumerable.Range(0,150).Select(i=>title+" "+i)]);
        var many=Half("a").Add(Half("b"));var board=new Switchboard();
        string Built(int index){w.subscription=many with {Active=true,Automatic=false,Index=index};var p=Plan();Check(p.Node==many.Nodes[index] && p.Pins.Count<Profile.MaxPins,"300 servers: number "+index+" is chosen");return Routing.Build(p.Validated(),1111,0,board,2222);}
        string ten=Built(10);
        Check(Switchboard.Compatible(ten,Built(20)) && Switchboard.Compatible(ten,Built(200)) && !Switchboard.Compatible(ten,Built(290)),"a switch to a server that the tunnel does not hold restarts it");
        // An unreadable file must not look like «no subscription»: the traffic would silently go another way.
        w.subscription=null;w.GetType().GetField("brokenSubscription",Hidden)!.SetValue(w,true);
        Check(Refused(()=>Plan())?.Message.Contains("подписку")==true,"an unreadable subscription stops the start instead of falling back to WireGuard");
        w.Close();
    }

    static void MainPage()
    {
        var state=Settings.Factory();var w=Opened(state);
        bool Told()=>w.Notice.Visibility==Visibility.Visible && w.NoticeText.Text.Contains("Сервер не добавлен") && w.NoticeText.Text.Contains("заблокированы");
        Check(!Told(),"no warning while no rule needs VPN");
        Pick(PickerOf(w.Rows.Children[3]),Route.Vpn);
        Check(state.Rules[3].Mode==Route.Vpn && Told(),"a VPN rule without a server warns that its traffic will be blocked");
        Pick(PickerOf(w.Rows.Children[3]),Route.Direct);Pick(w.GlobalMode,Route.Vpn);
        Check(Told(),"the common VPN mode without a server warns as well");
        w.subscription=DemoWorld();w.SetNotice(null);Check(!Told(),"an active subscription removes the warning");
        w.subscription=DemoWorld() with {Active=false};w.SetNotice(null);Check(Told(),"a switched off subscription is no server");
        // Rules that work are not changed behind the user's back: a new choice waits for «Применить».
        var session=(object)w.session;var active=session.GetType().GetProperty("Active")!;
        Check(w.ApplyButton.Visibility!=Visibility.Visible,"nothing to apply while the rules are off");
        active.SetValue(session,true);
        Pick(PickerOf(w.Rows.Children[3]),Route.Dpi);
        Check(w.ApplyButton.Visibility==Visibility.Visible && w.NoticeText.Text.Contains("Перезапусти правила"),"a change of working rules is announced");
        active.SetValue(session,false);
        string Tint(System.Windows.Controls.TextBlock text)=>((SolidColorBrush)text.Foreground).Color.ToString();
        string warn=((SolidColorBrush)w.FindResource("Warn")).Color.ToString();
        w.subscription=DemoWorld() with {Automatic=true};w.ShowSubscription();
        Check(w.ServerNode.Text.StartsWith("Самый быстрый: ") && Tint(w.SubscriptionInfo)!=warn && w.SubscriptionInfo.Text.Contains("До "),"the page names the fastest server and the end of the term");
        w.subscription=DemoWorld() with {Automatic=false,Index=2,Expires=DateTimeOffset.UtcNow.AddMinutes(-1)};w.ShowSubscription();
        Check(w.ServerNode.Text=="Выбран вручную: "+w.subscription.Nodes[2].Caption && Tint(w.SubscriptionInfo)==warn && w.SubscriptionInfo.Text.Contains("Истекла "),"the page names a manual choice and marks an expired subscription");
        w.Close();
    }

    static void VoiceButton()
    {
        Profile Plan(params Rule[] rules)=>new Profile{Rules=[..rules]}.Validated();
        var p=Plan(Rule.Create("Discord","discord.com\nDiscord.exe",Route.Vpn),Rule.Create("Прочее","discord.media\nexample.org",Route.Vpn));
        Throws(()=>MainWindow.AssignMedia(p),"the voice button does not move other sites of a common rule");
        Check(p.Rules.All(r=>r.Mode==Route.Vpn && r.Strategy==Strategies.Auto),"a refused voice button changes nothing");
        Throws(()=>MainWindow.AssignMedia(Plan(Rule.Create("Discord","discord.com",Route.Dpi))),"the voice button needs Discord.exe in the rule");
        p=Plan(Rule.Create("Discord","discord.com\nDiscord.exe",Route.Vpn));MainWindow.AssignMedia(p);
        Check(p.Rules.Single() is {Mode:Route.Dpi,Strategy:"ALT7"} one && one.Domains.SequenceEqual(["discord.com","discord.media"]),"without a rule for discord.media it joins Discord");
    }

    static void CountryWindow()
    {
        Subscription Now(SubscriptionWindow w)=>Hold<Subscription>(w,"current");
        void Press(FrameworkElement? tile)=>Click((Button)tile!);
        var w=new SubscriptionWindow(null,Two(),true);
        Press(w.Tabs.Item("0"));Press(w.CountryList.Item("NL"));
        Check(Now(w) is {Only:0,Area:"NL",Automatic:true,Index:3},"a country inside one subscription takes only its servers");
        Press(w.Tabs.Item("-1"));Press(w.CountryList.Item("NL"));
        Check(Now(w) is {Only:null,Area:"NL",Automatic:true,Index:24},"the same country in all subscriptions takes the fastest of all");
        Press(w.ServerList.Item("4"));
        Check(Now(w) is {Automatic:false,Index:4} && Now(w).Choose()==Now(w).Nodes[4],"a click on a server is a manual choice");
        // The switch belongs to the subscription that is shown.
        void Refresh(bool on){w.AutoUpdate.IsChecked=on;w.AutoUpdate.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));}
        bool[] Kept()=>Now(w).Parts!.Select(p=>p.Refresh).ToArray();
        var was=Kept();
        Press(w.Tabs.Item("1"));Refresh(false);
        Check(was.SequenceEqual([true,true]) && Kept().SequenceEqual([true,false]),"the refresh is switched off for one subscription only");
        Press(w.Tabs.Item("-1"));Refresh(true);Check(Kept().SequenceEqual([true,true]),"with all subscriptions shown the switch changes all");
        Press(w.Tabs.Item("1"));Press(w.Remove);
        Check(Now(w) is {Parts:null,Title:"Моя подписка",Nodes.Count:24,Automatic:false,Index:4},"the shown subscription is removed, the choice in the other one stays");
        w.Close();
        // An expired subscription and a server without encryption never look like the fastest choice.
        var over=Two(work:DemoWork() with {Expires=DateTimeOffset.UtcNow.AddDays(-1)}) with {Automatic=true};
        w=new SubscriptionWindow(null,over.WithPing(over.Ping! with {Ms=[..over.Ping.Ms[..24],1,2,3,4,5]}),true);
        Check(w.Selection.Text.EndsWith("Москва") && w.BigTime.Text=="38 мс","servers of an expired subscription are not shown as the fastest");
        PlaceTile Of(GlideList list,string key)=>(PlaceTile)list.Item(key)!;
        Press(w.Tabs.Item("-1"));
        Check(Of(w.Tabs,"-1").Time=="38 мс" && Of(w.CountryList,"").Note.Contains("Россия") && Of(w.ServerList,"") is {Time:"38 мс"} first && first.Note.Contains("Москва") && Of(w.CountryList,"NL").Time!="1 мс","nor as the fastest of a country or of the list");
        string Tint(System.Windows.Controls.TextBlock text)=>((SolidColorBrush)text.Foreground).Color.ToString();
        string warn=((SolidColorBrush)w.FindResource("Warn")).Color.ToString();
        Press(w.Tabs.Item("1"));Check(w.Term.Text.StartsWith("Истекла") && Tint(w.Term)==warn,"the end of the term is marked");
        Press(w.Tabs.Item("0"));Check(w.Term.Text.StartsWith("До ") && Tint(w.Term)!=warn,"a paid subscription is not marked");
        w.Close();
        var weak=SubscriptionParser.Parse($"vless://{Guid.NewGuid():D}@open.example.org:80?security=none&type=tcp#Открытый\n"+SampleUri("Надёжный","two.example.org"));
        Check(weak.Nodes.Count==2 && weak.Nodes[0].Weak && !weak.Nodes[1].Weak,"the sample has one server without encryption");
        w=new SubscriptionWindow(null,(weak with {Active=true,Automatic=true}).WithPing(new(DateTimeOffset.UtcNow,false,[10,200])),true);
        Check(w.Selection.Text.EndsWith("Надёжный") && Now(w).Choose().Caption=="Надёжный","the shown choice is the used one: a protected server goes first");
        w.Close();
    }

    // The import of the window up to the file on disk.
    static void ImportWindow()
    {
        string folder=Path.Combine(Directory.CreateDirectory(".cache/tests").FullName,Guid.NewGuid().ToString("N"));
        var store=new SubscriptionStore(folder);
        try
        {
            var w=new SubscriptionWindow(store);
            void Add(string text)=>Finished<object>(w,"Add",text,CancellationToken.None,false);
            Add(SampleUri("Первый")+"\n"+SampleUri("Второй","two.example.org"));
            Check(store.Load() is {Active:true,Automatic:true,Parts:null,Nodes.Count:2},"the first subscription is used at once with the automatic choice");
            Click((Button)w.ServerList.Item("1")!);
            Check(store.Load() is {Automatic:false,Index:1},"the choice of a server is saved");
            var saved=File.ReadAllBytes(store.FileName);
            foreach(var bad in new[]{"","<html></html>","ничего похожего","vless://broken"})
                try{Add(bad);throw new Exception("Expected rejection: "+bad);}catch(InvalidDataException){}
            Check(File.ReadAllBytes(store.FileName).SequenceEqual(saved),"a failed import leaves the saved subscription alone");
            Add(SampleUri("Третий","three.example.net"));
            Check(store.Load() is {Parts.Count:2,Nodes.Count:3,Automatic:false,Index:1} both && both.Selected.Caption=="Второй","one more subscription does not change the choice");
            w.Close();
            // The file belongs to another account or is damaged: the window offers to replace it and does not touch it.
            File.WriteAllBytes(store.FileName,[1,2,3]);
            w=new SubscriptionWindow(store);
            Check(w.IntroTitle.Text=="Подписка не добавлена" && w.Remove.Visibility==Visibility.Visible && File.ReadAllBytes(store.FileName).Length==3,"an unreadable subscription can only be replaced or removed");
            w.Close();
        }
        finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}
    }

    // Both providers fail. The addresses are of the home network, so Moonlithe refuses them before any request.
    static void FailedRefresh()
    {
        Folder(folder=>
        {
            var store=new SubscriptionStore(folder);
            store.Save(Two() with {Automatic=false,Index=26});
            var saved=File.ReadAllBytes(store.FileName);
            var w=new SubscriptionWindow(store);
            var field=typeof(SubscriptionWindow).GetField("current",Hidden)!;var now=(Subscription)field.GetValue(w)!;
            field.SetValue(w,now=now with {Parts=[..now.Parts!.Select((p,i)=>p with {Source=$"https://192.168.0.{i+1}/list/TOKEN77"})]});
            Click(w.Update);
            var limit=System.Diagnostics.Stopwatch.StartNew();
            while(Hold<bool>(w,"working"))
            {
                if(limit.Elapsed.TotalSeconds>30)throw new Exception("The refresh does not end");
                var frame=new DispatcherFrame();_=Task.Delay(20).ContinueWith(_=>frame.Continue=false,TaskScheduler.Default);Dispatcher.PushFrame(frame);
            }
            Check(now.Parts!.All(p=>w.Result.Text.Contains("«"+p.Title+"»: ")) && !w.Result.Text.Contains("TOKEN77") && !w.Result.Text.Contains("Обновлено"),"a failed refresh names every subscription and shows no link");
            Check(ReferenceEquals(Hold<Subscription>(w,"current"),now) && now is {Automatic:false,Index:26} && File.ReadAllBytes(store.FileName).SequenceEqual(saved) && !File.Exists(store.Pending) && w.Update.IsEnabled,
                "a failed refresh keeps the servers, the choice and the file");
            w.Close();
        });
    }
}
