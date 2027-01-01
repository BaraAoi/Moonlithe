using System.Windows;

namespace Moonlithe;

// While the rules are on: does the worker live, does the server answer, and what to do when not.
public partial class MainWindow
{
    static readonly TimeSpan Usual=TimeSpan.FromSeconds(20),Soon=TimeSpan.FromSeconds(3),Later=TimeSpan.FromSeconds(10);
    WorkerState? health;
    // What does not answer now. Empty while all is well.
    internal string silent="";
    int misses,closedFor;
    bool pulsing;
    DateTimeOffset repaired;
    internal DateTimeOffset nextProbe;
    // A switch made while the window of the subscription was open. It is written down when that closes.
    (VpnNode Dead,VpnNode Alive,int Ms)? owed;

    void Calm(){health=null;silent="";misses=closedFor=0;nextProbe=DateTimeOffset.UtcNow+Usual;}
    void Tell(string message,bool warning=false)
    {
        SetNotice(message);
        tray?.ShowBalloonTip(5000,"Moonlithe",message,warning?System.Windows.Forms.ToolTipIcon.Warning:System.Windows.Forms.ToolTipIcon.Info);
    }

    internal async Task Pulse()
    {
        if(pulsing||busy||!session.Active)return;
        pulsing=true;
        try
        {
            if(!session.Connected){await GiveUp();return;}
            if(!session.Healthy){await Repair();return;}
            var state=await session.State();
            if(busy||!session.Active)return;
            ShowState(state);
            if(!state.Blocked && session.Tunnel && DateTimeOffset.UtcNow>=nextProbe)await Probe();
        }
        // The rules were turned off meanwhile, or the worker is gone. The next tick sees which.
        catch(Exception e) when(e is InvalidOperationException or IOException or TimeoutException or JsonException or InvalidDataException){}
        finally{pulsing=false;}
    }

    async Task GiveUp()
    {
        Busy(true);
        await session.Stop();dirty=false;
        Tell("Сетевой процесс остановился, правила выключены. Проверь компоненты и включи их заново.",true);
        Busy(false);
    }

    // One of the local modules has stopped: ByeDPI or Xray. The tunnel is still there.
    async Task Repair()
    {
        bool guard=session.Current?.LeakGuard==true;
        if(DateTimeOffset.UtcNow-repaired<TimeSpan.FromSeconds(30)){if(!guard)await GiveUp();return;}
        repaired=DateTimeOffset.UtcNow;
        busy=true;
        try{await session.Apply(session.Current!.Copy());notice="Локальный модуль остановился и был запущен заново.";}
        catch(Exception e) when(guard && session.Active){notice="Локальный модуль не запускается. "+Engines.Brief(e.Message);}
        catch{await GiveUp();}
        finally{busy=false;}
        UpdateStatus();
    }

    internal void ShowState(WorkerState state)
    {
        var before=health;
        health=state;
        bool long_=closedFor>=2;
        closedFor=state.Blocked?closedFor+1:0;
        if(closedFor==2)Tell("VPN остановился. Соединения закрыты, пока он не вернётся. Чтобы открыть их сразу, выключи правила.",true);
        else if(long_ && !state.Blocked)Tell("VPN вернулся, соединения снова открыты.");
        else if(before!=null && state.Restarts>before.Restarts && !state.Blocked)SetNotice("Сетевой движок остановился и был запущен заново.");
        else if(state.Problem!=null && state.Problem!=before?.Problem)SetNotice(state.Problem);
        else if(before?.Blocked!=state.Blocked)UpdateStatus();
    }

    // Asks the servers in use for an answer through the running tunnel, the way the traffic goes.
    async Task Probe()
    {
        nextProbe=DateTimeOffset.UtcNow+Usual;
        if(session.Current is not {Node:{} node} plan)return;
        bool shared=plan.Default==Route.Vpn||plan.Rules.Any(r=>r.Mode==Route.Vpn && r.ServerId=="");
        var own=plan.Rules.Where(r=>r.Mode==Route.Vpn && r.ServerId!="").Select(r=>r.ServerId).Distinct().Take(8).ToArray();
        if(!shared && own.Length==0)return;
        var ms=await session.Delays(["vpn",..own.Select(k=>"v"+k)]);
        if(busy||session.Current!=plan)return;
        bool lost=shared && ms[0]==null;
        var dead=own.Where((_,i)=>ms[i+1]==null).ToArray();
        if(!lost && dead.Length==0){misses=0;Silence("");return;}
        // One lost answer is not a dead server.
        if(++misses<2){nextProbe=DateTimeOffset.UtcNow+Soon;return;}
        nextProbe=DateTimeOffset.UtcNow+Later;

        var moved=plan.Copy();
        Subscription? next=null;
        if(lost)
        {
            if(subscription is not {Active:true,Automatic:true} s || !settings.Failover)
            {
                Silence("Сервер «"+node.Caption+"» не отвечает",settings.Failover?"Он выбран вручную, поэтому Moonlithe его не меняет. Выбери другой или включи автовыбор.":"Автоматический переход выключен в настройках.");
                return;
            }
            var found=await Failover.Find(s,plan,session.Delays);
            if(busy||session.Current!=plan||subscription!=s)return;
            if(found.Back){misses=0;Silence("");return;}
            if(found.Next==null){Silence(s.Area==""?"Серверы не отвечают. Возможно, пропал интернет":"Серверы страны «"+Countries.Get(s.Area).Name+"» не отвечают");return;}
            next=found.Next;moved.Node=next.Selected;
        }
        // YouTube had a server of its own, chosen by Moonlithe. Without it the rule goes with the others.
        bool video=!lost && videoNode!=null && dead.Contains(videoNode) || lost && videoNode!=null && dead.Contains(videoNode) && next!=null;
        if(video)
            foreach(var rule in moved.Rules.Where(r=>r.ServerId==videoNode && settings.Rules.FirstOrDefault(x=>x.Name==r.Name)?.ServerId==""))rule.ServerId="";
        if(next!=null||video)
        {
            Exception? failed=null;
            busy=true;
            try{await session.Apply(moved);}catch(Exception e){failed=e;}finally{busy=false;}
            if(failed!=null)
            {
                // The rules that worked are still there, or closed by the protection: the next tick goes on.
                if(session.Active)return;
                dirty=false;Calm();
                Tell("Не удалось перейти на другой сервер, правила выключены. "+Engines.Brief(failed.Message),true);
                return;
            }
            misses=0;silent="";nextProbe=DateTimeOffset.UtcNow+Usual;
            if(video){videoNode=null;notice="Сервер для YouTube не отвечает. YouTube переведён на общий VPN.";}
            if(next!=null){Remember(next,node);Tell("Сервер «"+node.Caption+"» не отвечает. VPN перешёл на «"+next.Selected.Caption+"».");}
            Refresh();
            return;
        }
        var fixedRule=plan.Rules.First(r=>r.ServerId==dead[0]);
        Silence("Сервер правила «"+fixedRule.Name+"» не отвечает","Он закреплён за правилом, поэтому Moonlithe его не меняет.");
    }
    void Silence(string text,string advice="")
    {
        if(silent==text)return;
        silent=text;
        if(advice!="")Tell(text+". "+advice,true);else UpdateStatus();
    }

    void Remember(Subscription next,VpnNode dead)
    {
        subscription=next;
        if(preview)return;
        using var editor=new Mutex(true,SubscriptionStore.EditorLock,out bool first);
        if(!first){owed=(dead,next.Selected,next.Ping!.Ms[next.Index]??1);return;}
        try{subscriptions.Save(next);}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
        finally{editor.ReleaseMutex();}
    }
    // The window of the subscription has just closed and still holds the lock of this process.
    void Settle()
    {
        if(owed is not {} change)return;
        owed=null;
        try
        {
            if(subscriptions.Load() is not {Automatic:true} s)return;
            int now=s.Nodes.ToList().FindIndex(n=>Profile.NodeKey(n)==Profile.NodeKey(change.Alive));
            if(now<0||!s.Allowed(now))return;
            subscriptions.Save(Failover.Settle(Failover.Settle(s,change.Dead,null),change.Alive,change.Ms) with {Index=now});
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or System.Security.Cryptography.CryptographicException){}
    }

    // Another country from the tray. A working tunnel moves there at once.
    internal async Task PickCountry(string code)
    {
        if(busy||editingSubscription||updating)return;
        if(!preview)LoadSubscription();
        if(subscription is not {Active:true} s)return;
        string name=code==""?"Самый быстрый":Countries.Get(code).Name;
        var next=s with {Automatic=true,Area=code};
        if(next.Ping is {} ping)next=next.WithPing(ping);
        if(session.Current is not {Node:{} node} plan || !session.Active)
        {
            Remember(next,s.Selected);Refresh();
            Tell("VPN: "+name+(session.Active?".":". Заработает, когда включишь правила."));
            return;
        }
        Busy(true);
        try
        {
            var found=await Failover.Fastest(next,plan,Failover.Candidates(next,plan,true),session.Delays);
            if(found==null){Tell("Серверы «"+name+"» не отвечают. Осталось прежнее подключение.",true);return;}
            var moved=plan.Copy();moved.Node=found.Selected;
            foreach(var rule in moved.Rules.Where(r=>videoNode!=null && r.ServerId==videoNode && settings.Rules.FirstOrDefault(x=>x.Name==r.Name)?.ServerId==""))rule.ServerId="";
            await session.Apply(moved);
            videoNode=null;Calm();
            Remember(found,node);Refresh();
            Tell("VPN: "+name+", «"+found.Selected.Caption+"».");
        }
        catch(Exception e)
        {
            bool off=!session.Active;
            if(off){dirty=false;Calm();}
            Tell("Не удалось сменить страну"+(off?", правила выключены. ":". ")+Engines.Brief(e.Message),true);
        }
        finally{Busy(false);}
    }
}
