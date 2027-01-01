using System.Windows;
using System.Windows.Threading;

namespace Moonlithe;

public partial class MainWindow
{
    readonly SubscriptionStore subscriptions=new();
    readonly DispatcherTimer subscriptionTimer=new(){Interval=TimeSpan.FromMinutes(1)};
    readonly CancellationTokenSource lifetime=new();
    internal Subscription? subscription;
    readonly Dictionary<string,DateTimeOffset> retryAfter=[];
    bool brokenSubscription,editingSubscription,updating;
    string? videoNode;
    string? videoWarning;
    bool HasVpn=>!brokenSubscription && (subscription?.Active==true||settings.Server!=null);

    void InitSubscriptions()
    {
        Earth.Chosen+=_=>ManageSubscription(this,new());Earth.Opening+=()=>ManageSubscription(this,new());
        if(preview)return;
        LoadSubscription();
        subscriptionTimer.Tick+=async (_,_)=>await UpdateSubscription();
        subscriptionTimer.Start();
        Loaded+=async (_,_)=>await UpdateSubscription();
    }
    void LoadSubscription()
    {
        var old=subscription;
        try {subscription=subscriptions.Load();brokenSubscription=false;}
        catch{subscription=null;brokenSubscription=true;}
        if(session.Active && settings.Profile(false).Uses(Route.Vpn) && (old?.Active==true||subscription?.Active==true)
            && (old?.Active!=subscription?.Active || old?.Automatic!=subscription?.Automatic ||
                JsonSerializer.Serialize(old?.Selected)!=JsonSerializer.Serialize(subscription?.Selected)))dirty=true;
    }
    internal void ShowSubscription()
    {
        var s=subscription;
        bool pending=!preview && File.Exists(subscriptions.Pending);
        Ui.Icon(ServerLink,"globe");ServerLink.ClearValue(System.Windows.Automation.AutomationProperties.NameProperty);
        SubscriptionButton.Content=s!=null?"Выбрать страну":pending?"Проверить ссылку":"Добавить подписку";
        // The server that is in use, or the chosen country while its ping is unknown.
        int? node=s==null?null:!s.Automatic?s.Index:s.Best;
        string place=s==null?"":node is int n?Countries.Of(s.Nodes[n]).Code:s.Area;
        int? ms=node is int m?s!.Ping?.Ms[m]:null;
        SubscriptionTitle.Visibility=ShowIf(s!=null);
        // With several subscriptions the card tells about the one whose server is in use.
        var about=s==null?null:s.Parts==null?s:node is int own?s.OriginOf(own):null;
        SubscriptionTitle.Text=s==null?"":(s.Parts==null || about==null?s.Title:$"{about.Title} и ещё {s.Parts.Count-1}")+(s.Active?"":", выключена");
        ServerFlag.Visibility=ShowIf(place!="");ServerFlag.Code=place;
        ServerPlace.Text=brokenSubscription?"Подписка не читается":s==null?"Подключи VPN":place==""?"Самый быстрый":Countries.Get(place).Name;
        ServerSpeed.Visibility=ShowIf(s!=null);
        ServerSignal.Show(ms,ms==null);ServerTime.Text=ms!=null?ms+" мс":"Пинг не измерен";ServerTime.Foreground=Brush(Signal.Tone(ms));
        ServerNode.Text=node is int x?(s!.Automatic?"Самый быстрый: ":"Выбран вручную: ")+s.Nodes[x].Caption:"";
        SubscriptionInfo.Text=brokenSubscription?"Замени или удали подписку перед запуском VPN.":
            s==null?pending?"Ссылка сохранена на этом компьютере. Проверь её, чтобы загрузить список серверов.":
            "Вставь ссылку от провайдера: подойдёт почти любая. Затем выбери страну или оставь самый быстрый сервер.":string.Join("\n",new[]{about?.Traffic,about?.Term}.Where(x=>!string.IsNullOrEmpty(x)));
        SubscriptionInfo.Foreground=Brush(brokenSubscription||about?.Expired==true?"Warn":"Muted");
        Earth.Show(s==null?[]:SubscriptionWindow.Places(s,i=>s.Ping?.Ms[i],_=>s.Ping==null),place,place!="",IsLoaded && page==1);
        UseWireGuard.Visibility=ShowIf(settings.Server!=null && s?.Active==true);
        if(s?.Active==true)
        {
            // The flag of the server in use, or of the chosen country while its ping is unknown.
            string code=!s.Automatic?Countries.Of(s.Selected).Code:s.Best is int best?Countries.Of(s.Nodes[best]).Code:s.Area;
            var face=new System.Windows.Controls.DockPanel();
            if(code!="")face.Children.Add(new Flag{Code=code,Width=20,Height=20,Margin=new Thickness(-3,0,9,0)});
            face.Children.Add(new System.Windows.Controls.TextBlock{Text=s.Choice,FontSize=13,MaxWidth=330,TextTrimming=TextTrimming.CharacterEllipsis});
            ServerLink.Content=face;
            System.Windows.Automation.AutomationProperties.SetName(ServerLink,s.Choice);
            Ui.Icon(ServerLink,code!=""?null:"globe");
            if(settings.Server==null)ServerInfo.Text="Для VPN выбрана подписка. При желании можно добавить свой сервер.";
            else ServerInfo.Text="Сохранён как запасной профиль. Для VPN выбрана подписка.";
        }
        else if(brokenSubscription)ServerLink.Content="Проверить подписку";
        else if(s!=null||pending)ServerLink.Content="Серверы VPN";
    }

    void ManageSubscription(object sender,RoutedEventArgs e)
    {
        if(preview||busy||editingSubscription)return;
        using var editor=new Mutex(true,SubscriptionStore.EditorLock,out bool first);
        if(!first){SetNotice(updating?"Подписка обновляется. Повтори через несколько секунд.":"Окно подписки уже открыто.");return;}
        editingSubscription=true;
        try
        {
            var dialog=new SubscriptionWindow(subscriptions){Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            dialog.ShowDialog();
            Settle();
            LoadSubscription();
            RefreshStatus.Text="";
            Refresh();
        }
        finally{editingSubscription=false;editor.ReleaseMutex();}
    }

    async Task UpdateSubscription()
    {
        if(preview||busy||editingSubscription||updating||lifetime.IsCancellationRequested)return;
        using var editor=new Mutex(true,SubscriptionStore.EditorLock,out bool first);
        if(!first)return;
        try
        {
            LoadSubscription();
            if(page==1)ShowSubscription();
            var due=subscription?.Origins.Select((x,i)=>(About:x,Part:i))
                .Where(x=>x.About.Due && !(retryAfter.TryGetValue(x.About.Source!,out var later) && DateTimeOffset.UtcNow<later)).ToArray()??[];
            if(due.Length==0)return;
            updating=true;
            string failed="";
            foreach(var (about,part) in due)
                try
                {
                    var fresh=await SubscriptionClient.Update(subscription!.Take(part),lifetime.Token);
                    if(lifetime.IsCancellationRequested)return;
                    subscriptions.Save(subscription.Put(part,fresh));
                    LoadSubscription();
                    if(subscription==null)break;
                }
                catch(Exception ex) when(!lifetime.IsCancellationRequested)
                {
                    retryAfter[about.Source!]=DateTimeOffset.UtcNow.AddMinutes(30);
                    failed=(subscription?.Parts!=null?$"«{about.Title}»: обновление":"Обновление")+" не удалось. Сохранён прежний список. "+
                        (ex is InvalidDataException?ex.Message:"Следующая попытка через 30 минут.");
                }
            RefreshStatus.Text=failed;
            Refresh();
        }
        catch(Exception) when(lifetime.IsCancellationRequested){}
        finally{updating=false;editor.ReleaseMutex();}
    }

    bool SelectWireGuard()
    {
        if(brokenSubscription){Error("Сначала замени или удали повреждённую подписку.");return false;}
        using var editor=new Mutex(true,SubscriptionStore.EditorLock,out bool first);
        if(!first){SetNotice("Подписка занята. Дождись обновления или закрой её окно.");return false;}
        try
        {
            LoadSubscription();
            if(subscription is {Active:true} current)subscriptions.Save(current with {Active=false});
            LoadSubscription();
            return !brokenSubscription;
        }
        catch{Error("Не удалось переключить профиль VPN.");return false;}
        finally{editor.ReleaseMutex();}
    }
    void WireGuardClick(object sender,RoutedEventArgs e)
    {
        if(SelectWireGuard())Refresh();
    }

    async Task<bool> SelectVpn(Profile plan,bool connect,bool resume=false)
    {
        if(connect)
        {
            videoWarning=null;
            if(!session.Active || PingTest.YouTubeRule(plan)==null)videoNode=null;
        }
        if(!plan.Uses(Route.Vpn))return true;
        if(!preview)LoadSubscription();
        if(brokenSubscription)throw new InvalidDataException("Проверь сохранённую подписку в разделе «Сервер VPN».");
        if(connect)TunnelGuard.EnsureAvailable();
        plan.ResolvePins(subscription is {Active:true} available?available.Named().Select(x=>x.Node):[]);
        if(subscription is {Active:true} s)
        {
            // The tunnel holds up to this many servers at once. A switch to another one restarts it.
            foreach(var (key,named,_) in s.Named())
                if(plan.Pins.Count<Profile.MaxPins-1)plan.Pins.TryAdd(key,named);
            if(plan.Default!=Route.Vpn && plan.Rules.All(r=>r.Mode!=Route.Vpn || r.ServerId!=""))
            {
                s.EnsureCurrent(plan);
                plan.Node=s.Selected;return true;
            }
            if(!connect){plan.Node=s.Selected;return true;}
            s.EnsureCurrent(plan);
            Busy(true);
            // During an explicit upgrade keep the last working automatic server
            // on the same connection. Normal starts still check ping freshness.
            bool viaHapp=TunnelGuard.HappActive();
            bool keep=(resume || session.Active) && s.Best is int previous && previous==s.Index && s.Ping!.ViaHapp==viaHapp && !s.Ping.Recheck;
            if(!keep && s.NeedsPing(viaHapp))
            {
                using var editor=new Mutex(true,SubscriptionStore.EditorLock,out bool first);
                try
                {
                    if(!first && updating)throw new InvalidDataException("Идёт обновление подписки. Дождись его завершения.");
                    int finished=0;
                    HeroTitle.Text="Выбираю сервер по пингу…";
                    int count=PingTest.Priority(s,viaHapp).Length;
                    HeroLine.Text=count>0 && count<s.Nodes.Count?$"Проверяю приоритетные серверы · {count}":$"Проверено 0 из {s.Nodes.Count}";
                    var progress=new Progress<PingResult>(_=>{
                        if(busy && HeroTitle.Text=="Выбираю сервер по пингу…")
                            HeroLine.Text=$"Проверено {++finished} из {s.Nodes.Count}";
                    });
                    var measured=await PingTest.Run(s,progress,lifetime.Token,true,()=>HeroLine.Text="Нет ответа. Проверяю весь список…");
                    s=s.WithPing(measured);
                    if(first)subscriptions.Save(s);
                    subscription=s;
                    ShowSubscription();
                }
                finally{if(first)editor.ReleaseMutex();}
            }
            plan.Node=s.Choose();
            if(s.Automatic && PingTest.YouTubeRule(plan) is {} video)
            {
                if(!keep || videoNode==null || !plan.Pins.ContainsKey(videoNode))
                {
                    HeroTitle.Text="Проверяю YouTube…";
                    HeroLine.Text="Соединение и загрузка превью";
                    try{videoNode=await PingTest.VideoServer(s,lifetime.Token);}
                    catch(Exception) when(!lifetime.IsCancellationRequested){videoNode=null;}
                    if(videoNode==null)videoWarning="Серверы не прошли проверку YouTube. Для него оставлен общий VPN.";
                }
                if(videoNode!=null)
                {
                    plan.Pins.TryAdd(videoNode,s.Named().First(x=>x.Key==videoNode).Node);
                    video.ServerId=videoNode;
                }
            }
            else videoNode=null;
        }
        else if(settings.Server!=null)plan.Vpn=Vault.Open(settings.Server);
        else if(connect && !Confirm("Сервер VPN не добавлен. Пока правила включены, выбранные для VPN подключения будут заблокированы. Продолжить?"))return false;
        return true;
    }
}
