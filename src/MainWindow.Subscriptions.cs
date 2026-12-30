using System.Windows;
using System.Windows.Threading;

namespace Moonlithe;

public partial class MainWindow
{
    readonly SubscriptionStore subscriptions=new();
    readonly DispatcherTimer subscriptionTimer=new(){Interval=TimeSpan.FromMinutes(1)};
    readonly CancellationTokenSource lifetime=new();
    Subscription? subscription;
    DateTimeOffset retryAfter;
    bool brokenSubscription,editingSubscription,updating;
    string? videoNode;
    string? videoWarning;
    bool HasVpn=>!brokenSubscription && (subscription?.Active==true||settings.Server!=null);

    void InitSubscriptions()
    {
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
    void ShowSubscription()
    {
        var s=subscription;
        bool pending=!preview && File.Exists(subscriptions.Pending);
        SubscriptionButton.Content=s!=null?"Управлять":pending?"Проверить ссылку":"Добавить подписку";
        SubscriptionTitle.Text=s==null?"Подписка VLESS":s.Title+"   ·   "+s.Choice;
        SubscriptionInfo.Text=brokenSubscription?"Ошибка чтения подписки. Замени или удали её перед запуском VPN.":
            s==null?pending?"Ссылка сохранена на этом компьютере. Проверь её, чтобы загрузить список серверов.":
            "Добавь HTTPS-ссылку от провайдера или файл VLESS. Выбери сервер вручную или включи автовыбор по пингу.":
            (s.Active?"Выбрано для VPN":"Подписка выключена")+"   ·   "+s.Usage;
        SubscriptionInfo.Foreground=Brush(brokenSubscription||s?.Expired==true?"Warn":"Muted");
        UseWireGuard.Visibility=ShowIf(settings.Server!=null && s?.Active==true);
        if(s?.Active==true)
        {
            ServerLink.Content="VLESS   ·   "+(s.Automatic?s.Ping?.Best is int best?$"Авто  {s.Ping.Ms[best]} мс":"Автовыбор":"Серверы");
            if(settings.Server==null)ServerInfo.Text="Для VPN выбрана подписка VLESS. При желании можно добавить свой сервер WireGuard.";
            else ServerInfo.Text="Сохранён как запасной профиль. Для VPN выбрана подписка VLESS.";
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
            if(DateTimeOffset.UtcNow<retryAfter || subscription is not {Source:not null,Refresh:true} old
                || old.Updated.AddHours(old.Interval)>DateTimeOffset.UtcNow)return;
            updating=true;
            var updated=await SubscriptionClient.Update(old,lifetime.Token);
            if(lifetime.IsCancellationRequested)return;
            subscriptions.Save(updated);
            LoadSubscription();
            RefreshStatus.Text="";
            Refresh();
        }
        catch(Exception ex) when(!lifetime.IsCancellationRequested)
        {
            retryAfter=DateTimeOffset.UtcNow.AddMinutes(30);
            RefreshStatus.Text="Обновление не удалось. Сохранён прежний список. "+
                (ex is InvalidDataException?ex.Message:"Следующая попытка через 30 минут.");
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
        plan.ResolvePins(subscription is {Active:true} available?available.Nodes:[]);
        if(subscription is {Active:true} s)
        {
            foreach(var group in s.Nodes.GroupBy(Profile.NodeKey).Where(g=>g.Count()==1))
                plan.Pins[group.Key]=group.First();
            if(plan.Default!=Route.Vpn && plan.Rules.All(r=>r.Mode!=Route.Vpn || r.ServerId!=""))
            {
                s.EnsureCurrent();
                plan.Vless=s.Selected;return true;
            }
            if(!connect){plan.Vless=s.Selected;return true;}
            Busy(true);
            // During an explicit upgrade keep the last working automatic server
            // on the same connection. Normal starts still check ping freshness.
            bool viaHapp=TunnelGuard.HappActive();
            bool keep=(resume || session.Active) && s.Ping?.Best is int previous && previous==s.Index && s.Ping.ViaHapp==viaHapp && !s.Ping.Recheck;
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
            plan.Vless=s.Choose();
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
                if(videoNode!=null)video.ServerId=videoNode;
            }
            else videoNode=null;
        }
        else if(settings.Server!=null)plan.Vpn=Vault.Open(settings.Server);
        else if(connect && !Confirm("Сервер VPN не добавлен. Пока правила включены, выбранные для VPN подключения будут заблокированы. Продолжить?"))return false;
        return true;
    }
}
